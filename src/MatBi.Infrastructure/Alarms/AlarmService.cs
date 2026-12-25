using System.Linq.Expressions;
using MatBi.Core;
using MatBi.Core.Accounts;
using MatBi.Core.Alarms;
using MatBi.Core.Data;
using MatBi.Core.Model;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Accounts;
using MatBi.Infrastructure.Data;
using MatBi.Infrastructure.Mail;
using MatBi.Infrastructure.Model;
using MatBi.Infrastructure.Notices;
using MatBi.Infrastructure.Reports;
using MatBi.Infrastructure.Workspaces;
using Microsoft.EntityFrameworkCore;

namespace MatBi.Infrastructure.Alarms;

/// <summary>What the form of an alarm sends.</summary>
/// <param name="Query">One measure with a period and filters, and for a change what it is compared with.</param>
/// <param name="Limit">For a share and for a change in percent.</param>
/// <param name="Who">Keys of <see cref="AccessChoice"/>.</param>
public sealed record AlarmForm(
    string? Name, DataQuery Query, AlarmRule Rule, decimal? Limit, bool AfterData, Plan Plan, TimeOnly? QuietFrom, TimeOnly? QuietTo, IReadOnlyList<string> Who, uint Version);

/// <param name="Measure">Null: the person may not see it, and then there are no numbers either.</param>
/// <param name="Due">It is about to look.</param>
/// <param name="Problem">Why it cannot be checked, as a sentence.</param>
/// <param name="Mine">How it stands for the person. Null: they are not on the list, or it has not looked yet.</param>
public sealed record AlarmView(
    long Id, long WorkspaceId, string Name, ResultMeasure? Measure, DataQuery Query, AlarmRule Rule, decimal Limit, bool AfterData, Plan Plan, TimeOnly? QuietFrom, TimeOnly? QuietTo, bool Paused, DateTime? NextRunAt, DateTime? CheckedAt,
    bool Due, string? Problem, string? Owner, uint Version, AlarmState? Mine)
{
    /// <summary>Only when a single alarm is opened by somebody who may change it.</summary>
    public IReadOnlyList<AccessChoice> Audience { get; init; } = [];

    /// <summary>Who is on the list but may not see the number, and so hears nothing.</summary>
    public IReadOnlyList<string> Without { get; init; } = [];
}

/// <summary>Alarms on measures. Setting one up takes the level to edit in the workspace; whoever is on the list sees the alarm with their own numbers.</summary>
public sealed class AlarmService(MatBiDbContext db, WorkspaceService workspaces, QueryService queries, AudienceService audience, MailSettings mail, NoticeQueue notices, INoticeTargets targets, TimeProvider clock)
{
    private const int MostEvents = 100;
    private static readonly Schedule[] Plans = [Schedule.ByHand, Schedule.Minutes, Schedule.Daily, Schedule.Weekly, Schedule.Monthly];

    /// <summary>Whether this installation can tell anybody who is not looking: by mail, or in the notification centre of MatOS.</summary>
    public async Task<bool> CanTellAsync(CancellationToken cancel = default) => mail.CanSend || await targets.FindAsync(cancel) is not null;

    /// <summary>All of them for those who edit, for the others those they are on the list of.</summary>
    public async Task<IReadOnlyList<AlarmView>> ListAsync(Person person, long workspace, CancellationToken cancel = default) =>
        await ViewAsync(person, await workspaces.OpenAsync(person, workspace, cancel: cancel), x => x.WorkspaceId == workspace, cancel);

    /// <summary>What has crossed its limit for the person, in every workspace they can open.</summary>
    public async Task<IReadOnlyList<AlarmView>> ActiveAsync(Person person, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(person);
        var places = await db.AlarmStates.Where(x => x.AccountId == person.Id && x.Active && !x.Alarm!.Paused).Select(x => x.Alarm!.WorkspaceId).Distinct().ToListAsync(cancel);
        var found = new List<AlarmView>();
        foreach (var place in places.Count == 0 ? [] : (await workspaces.ListAsync(person, cancel: cancel)).Where(x => places.Contains(x.Id)))
        {
            found.AddRange((await ViewAsync(person, place, x => x.WorkspaceId == place.Id && !x.Paused && x.States.Any(y => y.AccountId == person.Id && y.Active), cancel)).Where(x => x.Mine is not null));
        }

        return [.. found.OrderByDescending(x => x.Mine!.Since)];
    }

    public async Task<AlarmView> OpenAsync(Person person, long workspace, long id, CancellationToken cancel = default)
    {
        var place = await workspaces.OpenAsync(person, workspace, cancel: cancel);
        var view = (await ViewAsync(person, place, x => x.WorkspaceId == workspace && x.Id == id, cancel)).SingleOrDefault() ?? throw new NotFoundException();
        if (place.Level < WorkspaceLevel.Edit)
        {
            return view;
        }

        var list = await db.Alarms.Where(x => x.Id == id).Select(x => x.Audience).SingleAsync(cancel);
        return view with
        {
            Audience = await audience.NamesAsync(list, cancel),
            Without = await db.AlarmStates.Where(x => x.AlarmId == id && x.Problem != null).OrderBy(x => x.Account!.Name).Select(x => x.Account!.Name).ToListAsync(cancel),
        };
    }

    /// <summary>When it began and ended for the person, the newest first. Nobody sees how it went for somebody else.</summary>
    public async Task<IReadOnlyList<AlarmEvent>> EventsAsync(Person person, long workspace, long id, CancellationToken cancel = default) => (await OpenAsync(person, workspace, id, cancel)).Measure is null ? []
        : await db.AlarmEvents.AsNoTracking().Where(x => x.AlarmId == id && x.AccountId == person.Id).OrderByDescending(x => x.At).ThenByDescending(x => x.Id).Take(MostEvents).ToListAsync(cancel);

    /// <summary>Who can be told: the people and groups of the workspace. Whoever has only a dashboard sees no measures.</summary>
    public async Task<IReadOnlyList<AccessChoice>> ChoicesAsync(Person person, long workspace, CancellationToken cancel = default)
    {
        await workspaces.OpenAsync(person, workspace, WorkspaceLevel.Edit, cancel);
        return await audience.ChoicesAsync(person, workspace, null, cancel);
    }

    /// <summary>Makes an alarm (id 0) or changes one. It looks right away, and whoever knows of it hears only of a change.</summary>
    public async Task<long> SaveAsync(Person person, long workspace, long id, AlarmForm form, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(person);
        ArgumentNullException.ThrowIfNull(form);
        await workspaces.OpenAsync(person, workspace, WorkspaceLevel.Edit, cancel);
        var alarm = id == 0 ? new Alarm { WorkspaceId = workspace, OwnerId = person.Id } : await FindAsync(person, workspace, id, cancel);
        alarm.Name = AccountService.ReadName(form.Name, most: Limits.Name);
        var change = AlarmRules.IsChange(form.Rule);
        (alarm.Rule, alarm.Limit) = (Enum.IsDefined(form.Rule) ? form.Rule : throw new RuleException("Rule.Choose", "Rule"), form.Limit is { } limit ? limit : throw new RuleException("Alarm.NoLimit", "Limit"));
        if (change && alarm.Limit <= 0)
        {
            throw new RuleException("Alarm.NoChange", "Limit");
        }

        alarm.Query = await CheckAsync(person, workspace, form.Query, change, cancel);
        (alarm.AfterData, alarm.Plan) = (form.AfterData, ScheduleRules.Check(form.Plan, Plans));
        if (!alarm.AfterData && alarm.Plan.Kind == Schedule.ByHand)
        {
            throw new RuleException("Alarm.Never", "Schedule");
        }

        (alarm.QuietFrom, alarm.QuietTo) = (form.QuietFrom, form.QuietTo);
        if (form.QuietFrom is null != form.QuietTo is null || form.QuietFrom is not null && form.QuietFrom == form.QuietTo)
        {
            throw new RuleException("Alarm.QuietEnd", form.QuietFrom is null ? "QuietFrom" : "QuietTo");
        }

        alarm.Audience = await audience.CheckAsync(person, workspace, null, form.Who, alarm.Audience, cancel);
        if (alarm.Audience.IsEmpty)
        {
            throw new RuleException("Report.Nobody", "Who");
        }

        (alarm.Due, alarm.QuietEndsAt, alarm.NextRunAt) = (!alarm.Paused, null, alarm.Paused ? null : ScheduleRules.Next(alarm.Plan, clock.GetUtcNow().UtcDateTime));
        if (id == 0)
        {
            db.Alarms.Add(alarm);
        }
        else
        {
            db.Entry(alarm).Property(x => x.Version).OriginalValue = form.Version;
        }

        alarm.Version = form.Version + 1;
        await db.SaveAsync(cancel);
        return alarm.Id;
    }

    public async Task DeleteAsync(Person person, long workspace, long id, CancellationToken cancel = default)
    {
        var alarm = await FindAsync(person, workspace, id, cancel);
        foreach (var state in await db.AlarmStates.Where(x => x.AlarmId == id && x.Told && x.Active).ToListAsync(cancel))
        {
            await notices.EndAsync(AlarmRunner.Key(id, state.AccountId), cancel);
        }

        db.Alarms.Remove(alarm);
        await db.SaveAsync(cancel);
    }

    public async Task PauseAsync(Person person, long workspace, long id, bool paused, CancellationToken cancel = default)
    {
        var alarm = await FindAsync(person, workspace, id, cancel);
        var next = paused ? null : ScheduleRules.Next(alarm.Plan, clock.GetUtcNow().UtcDateTime);
        await db.Alarms.Where(x => x.Id == id).ExecuteUpdateAsync(x => x.SetProperty(y => y.Paused, paused).SetProperty(y => y.NextRunAt, next).SetProperty(y => y.Due, !paused), cancel);
    }

    /// <summary>Has it look within the next seconds.</summary>
    public async Task LookAsync(Person person, long workspace, long id, CancellationToken cancel = default)
    {
        await FindAsync(person, workspace, id, cancel);
        await db.Alarms.Where(x => x.Id == id && !x.Paused).ExecuteUpdateAsync(x => x.SetProperty(y => y.Due, true), cancel);
    }

    /// <summary>Has every alarm look that reads this table. Runs in the transaction that puts the new rows in place.</summary>
    internal static async Task AfterChangeAsync(MatBiDbContext db, ModelSnapshot model, long workspace, long table, CancellationToken cancel)
    {
        var rows = await db.Alarms.AsNoTracking().Where(x => x.WorkspaceId == workspace && x.AfterData && !x.Paused && !x.Due).Select(x => new { x.Id, x.Query }).ToListAsync(cancel);
        var due = rows.Where(x => model.TablesRead(x.Query).Contains(table)).Select(x => x.Id).ToList();
        if (due.Count > 0)
        {
            await db.Alarms.Where(x => due.Contains(x.Id)).ExecuteUpdateAsync(x => x.SetProperty(y => y.Due, true), cancel);
        }
    }

    /// <summary>The name of the first alarm that needs one of these columns or measures.</summary>
    internal static async Task<string?> UserOfAsync(MatBiDbContext db, long workspace, IReadOnlyCollection<long> columns, IReadOnlyCollection<long> measures, CancellationToken cancel)
    {
        var rows = await db.Alarms.AsNoTracking().Where(x => x.WorkspaceId == workspace).OrderBy(x => x.Name).Select(x => new { x.Name, x.Query }).ToListAsync(cancel);
        return rows.FirstOrDefault(x => x.Query.Measures.Any(measures.Contains) || x.Query.Filters.Any(y => columns.Contains(y.Column)) || x.Query.Period is { } period && columns.Contains(period.Column))?.Name;
    }

    /// <summary>Reads the number once, as whoever sets it up would see it, so that a mistake shows now and not in the night.</summary>
    private async Task<DataQuery> CheckAsync(Person person, long workspace, DataQuery query, bool change, CancellationToken cancel)
    {
        if (query.Measures is not [var measure])
        {
            throw new RuleException("Rule.Choose", "m");
        }

        if (change && query.Period is null)
        {
            throw new RuleException("Alarm.NeedsPeriod", "pk");
        }

        if (change && query.Compare is not (Compare.PreviousPeriod or Compare.PreviousYear))
        {
            throw new RuleException("Rule.Choose", "c");
        }

        var checkedQuery = new DataQuery { Measures = [measure], Filters = query.Filters, Period = query.Period, Compare = change ? query.Compare : Compare.None };
        return Value(await queries.RunAsync(person, workspace, checkedQuery, cancel)) is null or decimal ? checkedQuery : throw new RuleException("Alarm.NoNumber", "m");
    }

    internal static object? Value(QueryResult result) => result.Rows is [{ Values: [var value, ..] }, ..] ? value : null;

    private async Task<Alarm> FindAsync(Person person, long workspace, long id, CancellationToken cancel)
    {
        await workspaces.OpenAsync(person, workspace, WorkspaceLevel.Edit, cancel);
        return await db.Alarms.SingleOrDefaultAsync(x => x.WorkspaceId == workspace && x.Id == id, cancel) ?? throw new NotFoundException();
    }

    private async Task<IReadOnlyList<AlarmView>> ViewAsync(Person person, WorkspaceView place, Expression<Func<Alarm, bool>> which, CancellationToken cancel)
    {
        var rows = await db.Alarms.AsNoTracking().Where(which).OrderBy(x => x.Name).ThenBy(x => x.Id)
            .Select(x => new { Alarm = x, Owner = x.Owner!.Name, Mine = x.States.FirstOrDefault(y => y.AccountId == person.Id) }).ToListAsync(cancel);
        if (rows.Count > 0 && place.Level < WorkspaceLevel.Edit)
        {
            var groups = await db.GroupMembers.Where(x => x.AccountId == person.Id).Select(x => x.GroupId).ToListAsync(cancel);
            rows = [.. rows.Where(x => x.Alarm.Audience.People.Contains(person.Id) || x.Alarm.Audience.Groups.Any(groups.Contains))];
        }

        if (rows.Count == 0)
        {
            return [];
        }

        // a number that was stored for somebody goes with the right to ask for it
        var model = await ModelSnapshot.LoadAsync(db, place.Id, person, place.Level, cancel);
        return [.. rows.Select(x =>
        {
            var (alarm, measure) = (x.Alarm, Shown(model, x.Alarm.Query));
            return new AlarmView(alarm.Id, alarm.WorkspaceId, alarm.Name, measure, alarm.Query, alarm.Rule, alarm.Limit, alarm.AfterData, alarm.Plan, alarm.QuietFrom, alarm.QuietTo, alarm.Paused, alarm.NextRunAt, alarm.CheckedAt,
                alarm.Due && !alarm.Paused, alarm.Problem is null ? null : TextCatalog.Get(person.Language, alarm.Problem), x.Owner, alarm.Version, measure is null || x.Mine is { Problem: not null, Since: null } ? null : x.Mine);
        })];
    }

    private static ResultMeasure? Shown(ModelSnapshot model, DataQuery query)
    {
        try
        {
            QueryService.Check(model, query);
            var measure = model.Measures[query.Measures[0]];
            return new ResultMeasure(measure.Id, measure.Name, measure.Format, measure.Decimals, measure.Currency);
        }
        catch (RuleException)
        {
            return null;
        }
    }
}
