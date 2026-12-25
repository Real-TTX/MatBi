using MatBi.Core.Alarms;
using MatBi.Core.Common;
using MatBi.Core.Data;
using MatBi.Core.Enums;
using MatBi.Core.Model;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Ai;
using MatBi.Infrastructure.Alarms;
using MatBi.Infrastructure.Model;
using MatBi.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatBi.Web.Pages.Workspace.Alarms;

/// <summary>An alarm: how it stands for whoever looks, and what it did for them.</summary>
[NeedsLevel(WorkspaceLevel.View)]
public sealed class ViewModel(AlarmService alarms, ModelService models, QueryService queries, ModelAi ai) : WorkspacePage
{
    public AlarmView Alarm { get; private set; } = null!;

    public IReadOnlyList<AlarmEvent> Events { get; private set; } = [];

    /// <summary>The number in words. The values of the filters are only for those who edit: they could be ones the person has no right to.</summary>
    public string What { get; private set; } = "";

    public IEnumerable<string> When => new[] { Alarm.AfterData ? T("Alarm.AfterData") : null, Alarm.Plan.Kind == Schedule.ByHand ? null : PlanPage.When(Alarm.Plan) }.OfType<string>();

    public bool MayEdit => Workspace.Level >= WorkspaceLevel.Edit;

    public bool CanTell { get; private set; }

    /// <summary>Whether the AI may put it into words here.</summary>
    public bool Words { get; private set; }

    /// <summary>Its words, only right after somebody has asked for them.</summary>
    public string? Summary { get; private set; }

    public async Task OnGetAsync(long alarm)
    {
        Alarm = await alarms.OpenAsync(Person, Workspace.Id, alarm, Ct);
        Events = await alarms.EventsAsync(Person, Workspace.Id, alarm, Ct);
        CanTell = await alarms.CanTellAsync(Ct);
        if (Alarm.Measure is not null)
        {
            var hidden = !MayEdit && Alarm.Query.Filters.Count > 0;
            What = new QuerySelection(await models.CatalogAsync(Person, Workspace.Id, Ct), hidden ? Alarm.Query with { Filters = [] } : Alarm.Query).Describe() + (hidden ? " · " + T("Alarm.Filtered") : "");
            Words = await ai.MaySummariseAsync(Workspace.Id, Ct);
        }
    }

    public async Task<IActionResult> OnPostSummaryAsync(long alarm)
    {
        await OnGetAsync(alarm);
        await TryAsync(async () => Summary = await ai.SummaryAsync(Person, Workspace.Id, await NumbersAsync(), Ct));
        return Page();
    }

    public async Task<IActionResult> OnPostLookAsync(long alarm)
    {
        await alarms.LookAsync(Person, Workspace.Id, alarm, Ct);
        return Redirect(Here("/alarms/" + alarm));
    }

    public async Task<IActionResult> OnPostPauseAsync(long alarm, bool on)
    {
        await alarms.PauseAsync(Person, Workspace.Id, alarm, on, Ct);
        return Redirect(Here("/alarms/" + alarm));
    }

    /// <summary>The number of now, the limit, the last months and what the alarm did, all with the rights of whoever asks.</summary>
    private async Task<SummaryInput> NumbersAsync()
    {
        var now = await queries.RunAsync(Person, Workspace.Id, Alarm.Query, Ct);
        var measure = now.Measures[0];
        var (value, before) = (now.Rows is [{ Values: [var first, ..] }, ..] ? first : null, now.Rows is [{ Compared: [var second, ..] }, ..] ? second : null);
        var sheets = new List<SummarySheet>
        {
            new(Alarm.Name, [measure.Name, T("Alarm.Before"), T("Explore.Change"), T("Alarm.Limit"), T("Alarm.State")],
                [[Cells.Number(measure, value), Cells.Number(measure, before), AlarmRules.Change(value as decimal?, before as decimal?) is { } change ? NumberFormatter.Format(change / 100, NumberFormat.Percent, 1, null, Cells.Culture) : "–", Cells.Watches(Alarm), Cells.State(Alarm)]]),
        };
        if (Alarm.Query.Period is { } period)
        {
            var months = await queries.RunAsync(Person, Workspace.Id, Alarm.Query with { Compare = Compare.None, Period = new QueryPeriod(period.Column, PeriodKind.Last12Months), Dimensions = [new QueryDimension(period.Column, TimeGranularity.Month)] }, Ct);
            sheets.Add(new SummarySheet(T("Period.Last12Months"), [T("Grain.Month"), measure.Name], [.. months.Rows.Select(x => (IReadOnlyList<string>)[Cells.Key(x.Keys[0], TimeGranularity.Month), Cells.Number(measure, x.Values[0])])]));
        }

        sheets.Add(new SummarySheet(T("Import.History"), [T("Report.When"), T("Alarm.Event"), measure.Name], [.. Events.Take(10).Select(x => (IReadOnlyList<string>)[UiDates.Stamp(x.At), T(x.Active ? "Alarm.Event.Begins" : "Alarm.Event.Ends"), Cells.Number(measure, x.Value)])]));
        return new SummaryInput(Alarm.Name, What, sheets);
    }
}
