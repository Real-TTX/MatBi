using System.Globalization;
using MatBi.Core.Alarms;
using MatBi.Core.Data;
using MatBi.Core.Model;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Alarms;
using MatBi.Infrastructure.Model;
using MatBi.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatBi.Web.Pages.Workspace.Alarms;

/// <summary>Makes an alarm (<c>/alarms/new/edit</c>, with the fields of an address of "Explore") or changes one.</summary>
[NeedsLevel(WorkspaceLevel.Edit)]
public sealed class EditModel(AlarmService alarms, ModelService models) : PlanPage
{
    [BindProperty(SupportsGet = true)]
    public string Alarm { get; set; } = "";

    [BindProperty]
    public string? Name { get; set; }

    [BindProperty]
    public AlarmRule Rule { get; set; } = AlarmRule.Above;

    /// <summary>With a point, as a number field sends it.</summary>
    [BindProperty]
    public string? Limit { get; set; }

    [BindProperty]
    public bool AfterData { get; set; } = true;

    [BindProperty]
    public string? QuietFrom { get; set; }

    [BindProperty]
    public string? QuietTo { get; set; }

    /// <summary>Who is told, with commas between them.</summary>
    [BindProperty]
    public string? Who { get; set; }

    [BindProperty]
    public uint Version { get; set; }

    public bool Fresh => Alarm == "new";

    public string Title { get; private set; } = "";

    /// <summary>The measure with its period and filters.</summary>
    public QuerySelection Selection { get; private set; } = null!;

    public IReadOnlyList<Choice> People { get; private set; } = [];

    public IReadOnlyList<Choice> Rules => [.. Enum.GetValues<AlarmRule>().Select(x => new Choice(x.ToString(), T("Alarm.Choice." + x)))];

    public IReadOnlyList<Choice> Compares => [.. new[] { Compare.PreviousPeriod, Compare.PreviousYear }.Select(x => new Choice(x.ToString(), T("Compare." + x)))];

    public override IReadOnlyList<Schedule> Kinds => Enum.GetValues<Schedule>();

    public override IReadOnlyList<Choice> Schedules => [.. base.Schedules.Select(x => x.Value == nameof(Schedule.ByHand) ? x with { Label = T("Alarm.NoPlan") } : x)];

    private long Id => long.TryParse(Alarm, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : 0;

    public Task OnGetAsync()
    {
        Who = "p" + Person.Id;
        return LoadAsync(true);
    }

    public async Task<IActionResult> OnPostAsync()
    {
        var id = 0L;
        if (await TryAsync(async () =>
        {
            var query = new QuerySelection(await models.CatalogAsync(Person, Workspace.Id, Ct), Request.Form).Query();
            var limit = decimal.TryParse(Limit, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number) ? number : (decimal?)null;
            id = await alarms.SaveAsync(Person, Workspace.Id, Known(), new AlarmForm(Name, query, Rule, limit, AfterData, ReadPlan(), Time(QuietFrom), Time(QuietTo),
                (Who ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), Version), Ct);
        }))
        {
            Flash(T("Page.Saved"));
            return Redirect(Here("/alarms/" + id));
        }

        await LoadAsync(Conflicted);
        return Page();
    }

    public async Task<IActionResult> OnPostDeleteAsync()
    {
        await alarms.DeleteAsync(Person, Workspace.Id, Known(), Ct);
        Flash(T("Page.Deleted"));
        return Redirect(Here("/alarms"));
    }

    private static TimeOnly? Time(string? text) => TimeOnly.TryParseExact(text, ["HH:mm", "H:mm"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) ? time : null;

    private long Known() => Fresh || Id > 0 ? Id : throw new NotFoundException();

    private async Task LoadAsync(bool values)
    {
        var catalog = await models.CatalogAsync(Person, Workspace.Id, Ct);
        Selection = values ? new QuerySelection(catalog, Request.Query) : new QuerySelection(catalog, Request.Form);
        if (!Fresh)
        {
            var alarm = await alarms.OpenAsync(Person, Workspace.Id, Known(), Ct);
            Title = alarm.Name;
            People = [.. alarm.Audience.Select(Choice)];
            if (values)
            {
                Selection = new QuerySelection(catalog, alarm.Query);
                (Name, Rule, AfterData, Version, Who) = (alarm.Name, alarm.Rule, alarm.AfterData, alarm.Version, string.Join(',', alarm.Audience.Select(x => x.Key)));
                (Limit, QuietFrom, QuietTo) = (alarm.Limit.ToString("0.##########", CultureInfo.InvariantCulture), alarm.QuietFrom?.ToString("HH:mm", CultureInfo.InvariantCulture), alarm.QuietTo?.ToString("HH:mm", CultureInfo.InvariantCulture));
                Show(alarm.Plan);
            }
        }
        else if (values && Selection.MeasureChoices.FirstOrDefault(x => x.Value == Selection.Measures) is { } measure)
        {
            Name = measure.Label;
        }

        People = [.. (await alarms.ChoicesAsync(Person, Workspace.Id, Ct)).Select(Choice).Concat(People).DistinctBy(x => x.Value)];
    }

    private static Choice Choice(MatBi.Infrastructure.Workspaces.AccessChoice x) => new(x.Key, x.Name, x.IsGroup ? T("Access.Group") : x.Detail);
}
