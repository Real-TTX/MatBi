using System.Globalization;
using MatBi.Core;
using MatBi.Core.Alarms;
using MatBi.Core.Model;
using MatBi.Infrastructure.Data;
using MatBi.Infrastructure.Instance;
using MatBi.Infrastructure.Mail;
using MatBi.Infrastructure.Model;
using MatBi.Infrastructure.Notices;
using MatBi.Infrastructure.Reports;
using Microsoft.EntityFrameworkCore;

namespace MatBi.Infrastructure.Alarms;

/// <summary>Looks once: calculates the number for everybody on the list with their own rights and tells those for whom something has changed.</summary>
public sealed class AlarmRunner(MatBiDbContext db, QueryService queries, AudienceService audience, InstanceService instance, MailQueue mails, NoticeQueue notices, TimeProvider clock)
{
    /// <summary>The state, the line in the history and the mail are saved together, so nobody hears of anything twice.</summary>
    internal async Task CheckAsync(long id, CancellationToken cancel)
    {
        var alarm = await db.Alarms.Include(x => x.States).Include(x => x.Owner).SingleOrDefaultAsync(x => x.Id == id && !x.Paused, cancel);
        if (alarm is null)
        {
            return;
        }

        var now = clock.GetUtcNow().UtcDateTime;
        var quiet = AlarmRules.QuietUntil(alarm.QuietFrom, alarm.QuietTo, alarm.Plan.TimeZone, now);
        var page = await instance.PublicUrlAsync(cancel) is { } address ? $"{address}/w/{alarm.WorkspaceId}/alarms/{alarm.Id}" : "";
        var (states, waits) = (new List<AlarmState>(), false);
        foreach (var reader in await audience.ReadersAsync(alarm.Audience, Languages.German, cancel))
        {
            var person = reader.Person!; // an alarm has no addresses without an account
            CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(person.Language); // holds until this method is through
            QueryResult? result = null;
            string? problem = null;
            try
            {
                result = await queries.RunAsync(person, alarm.WorkspaceId, alarm.Query, cancel);
            }
            catch (Exception ex) when (ex is NotFoundException or ForbiddenException)
            {
                continue; // no access any more: nothing is kept and nothing is sent
            }
            catch (RuleException ex)
            {
                problem = ex.Kept;
            }

            var state = alarm.States.SingleOrDefault(x => x.AccountId == person.Id);
            if (state is null)
            {
                alarm.States.Add(state = new AlarmState { AccountId = person.Id });
            }

            states.Add(state);
            state.Problem = problem;
            if (result is null)
            {
                continue; // it stays as it was
            }

            state.Value = AlarmService.Value(result) as decimal?;
            state.Before = result.Rows is [{ Compared: [decimal before, ..] }, ..] ? before : null;
            if (AlarmRules.Judge(alarm.Rule, alarm.Limit, result.Measures[0].Format, state.Value, state.Before) is not { } active)
            {
                continue; // without a number nobody can say
            }

            if (active != state.Active)
            {
                (state.Active, state.Since) = (active, active ? now : null);
                alarm.Events.Add(new AlarmEvent { AccountId = person.Id, At = now, Active = active, Value = state.Value, Before = state.Before });
            }

            if (state.Active == state.Told)
            {
                continue;
            }

            if (quiet is not null)
            {
                waits = true;
                continue;
            }

            state.Told = state.Active;
            var (title, text) = (TextCatalog.Get(person.Language, state.Active ? "Mail.Alarm.Begins" : "Mail.Alarm.Ends", alarm.Name), AlarmTexts.Sentence(person.Language, alarm, result.Measures[0], state));
            if (mails.CanSend)
            {
                mails.Add(person.Email, new MailContent(title, text, TextCatalog.Get(person.Language, "Mail.Alarm.Button"), page));
            }

            await (state.Active ? notices.BeginAsync(person, Key(alarm.Id, state.AccountId), title, text, page, cancel) : notices.EndAsync(Key(alarm.Id, state.AccountId), cancel));
        }

        foreach (var gone in alarm.States.Except(states).ToList())
        {
            db.AlarmStates.Remove(gone);
            if (gone is { Told: true, Active: true })
            {
                await notices.EndAsync(Key(alarm.Id, gone.AccountId), cancel); // nobody would ever say that it is over
            }
        }

        alarm.Problem = states.Count > 0 && states.All(x => x.Problem is not null) ? states[0].Problem : null;
        if (alarm.Problem is null)
        {
            (alarm.CheckedAt, alarm.FailureMailedAt) = (now, null);
        }
        else if (alarm.FailureMailedAt is null && quiet is not null)
        {
            waits = true;
        }
        else if (alarm.FailureMailedAt is null && mails.CanSend && alarm.Owner is { Disabled: false } owner)
        {
            alarm.FailureMailedAt = now;
            mails.Add(owner.Email, owner.Language, "AlarmFailed", page, alarm.Name, TextCatalog.Get(owner.Language, alarm.Problem));
        }

        alarm.QuietEndsAt = waits ? quiet : null;
        await db.SaveChangesAsync(cancel);
    }

    /// <summary>What an alarm is called in the notification centre, for one person.</summary>
    internal static string Key(long alarm, long account) => string.Create(CultureInfo.InvariantCulture, $"alarm-{alarm}-{account}");
}
