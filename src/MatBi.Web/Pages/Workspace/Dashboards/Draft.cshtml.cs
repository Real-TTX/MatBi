using System.Globalization;
using System.Text.Json;
using MatBi.Core;
using MatBi.Core.Dashboards;
using MatBi.Core.Data;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Ai;
using MatBi.Infrastructure.Dashboards;
using MatBi.Infrastructure.Model;
using MatBi.Web.Infrastructure;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBi.Web.Pages.Workspace.Dashboards;

/// <summary>
/// The AI drafts a dashboard from a sentence or a table. The page shows what it would hold and which measures it needs; only what the person confirms is saved, and then it opens in the editor.
/// </summary>
[NeedsLevel(WorkspaceLevel.Edit)]
public sealed class DraftModel(ModelAi ai, DraftService drafts, ModelService models) : WorkspacePage
{
    [BindProperty]
    public string? Wish { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Table { get; set; }

    /// <summary>The proposal as it goes through the browser. It comes back with the form and is checked there like any other input.</summary>
    [BindProperty]
    public string? Proposal { get; set; }

    /// <summary>The proposed measures somebody ticked.</summary>
    [BindProperty]
    public IReadOnlyList<long> Pick { get; set; } = [];

    [BindProperty]
    public string? Name { get; set; }

    public IReadOnlyList<Choice> Tables { get; private set; } = [];

    /// <summary>Null as long as nothing is drafted.</summary>
    public Draft? Found { get; private set; }

    /// <summary>What the draft shows, as the titles of its tiles.</summary>
    public IReadOnlyList<(TileKind Kind, string Title)> Tiles { get; private set; } = [];

    /// <summary>The time it begins with, null for all of it.</summary>
    public string? Time { get; private set; }

    private Catalog _catalog = null!;

    public async Task<IActionResult> OnGetAsync()
    {
        await LoadAsync();
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        await LoadAsync();
        await TryAsync(async () =>
        {
            var draft = await ai.DashboardAsync(Person, Workspace.Id, long.TryParse(Table, NumberStyles.None, CultureInfo.InvariantCulture, out var table) ? table : null, Wish, Ct);
            Show(new Draft(draft.Document, draft.New));
            Name = draft.Name ?? Tables.FirstOrDefault(x => x.Value == Table)?.Label ?? T("Draft.Name");
        });
        return Page();
    }

    /// <summary>The person has confirmed: now it is saved.</summary>
    public async Task<IActionResult> OnPostTakeAsync()
    {
        await LoadAsync();
        var id = 0L;
        if (await TryAsync(async () =>
        {
            Show(DashboardRules.Parse<Draft>(Proposal));
            id = await drafts.CreateAsync(Person, Workspace.Id, new DashboardForm(Name, null, 0), Found!.Document, Found.New, [.. Pick], Ct);
        }))
        {
            Flash(T("Draft.Done"));
            return Redirect(Here($"/dashboards/{id}/edit"));
        }

        return Page();
    }

    /// <summary>What a measure is, in words: <c>Summe: Verkäufe › Betrag</c>.</summary>
    public string Of(NewMeasure measure)
    {
        ArgumentNullException.ThrowIfNull(measure);
        return $"{T("MeasureKind." + measure.Form.Kind)}: {_catalog.NameOf(measure.Form)}";
    }

    private void Show(Draft draft)
    {
        if (draft.Document is null || draft.New is null || draft.New.Any(x => x?.Form is null))
        {
            throw new RuleException("Dashboard.Broken");
        }

        (Found, Proposal) = (draft, JsonSerializer.Serialize(draft, DashboardDocument.Json));
        var names = new BoardNames(_catalog.Tables.SelectMany(x => x.Columns.Select(y => (x.Name, Column: y))).ToDictionary(x => x.Column.Id, x => new BoardColumn(x.Column.Name, x.Name, x.Column.Type)),
            _catalog.Measures.Select(x => (x.Id, x.Name)).Concat(draft.New.DistinctBy(x => x.Id).Select(x => (x.Id, Name: x.Form.Name ?? ""))).DistinctBy(x => x.Id).ToDictionary(x => x.Id, x => new Core.Model.ResultMeasure(x.Id, x.Name, default, 0, null)));
        var document = DashboardRules.Normalise(draft.Document);
        Time = document.Filters.FirstOrDefault(x => x is { Kind: FilterControl.Period, Start.Count: > 0 }) is { } filter && FilterValues.Period(filter.Start[0]) is var (kind, from, to) ? BoardTexts.Period(new Core.Model.QueryPeriod(filter.Column, kind, from, to)) : null;
        Tiles = [.. document.Tiles.Select(x => (x.Kind, BoardTexts.Title(x, names) ?? BoardTexts.Kind(x.Kind)))];
    }

    private async Task LoadAsync()
    {
        if (!await ai.IsAvailableAsync(Ct))
        {
            throw new NotFoundException();
        }

        _catalog = await models.CatalogAsync(Person, Workspace.Id, Ct);
        Tables = [.. _catalog.Tables.Where(x => x.Kind != TableKind.Calendar).Select(x => new Choice(x.Id.ToString(CultureInfo.InvariantCulture), x.Name))];
    }

    /// <summary>A draft on its way through the browser.</summary>
    public sealed record Draft(DashboardDocument Document, IReadOnlyList<NewMeasure> New);
}
