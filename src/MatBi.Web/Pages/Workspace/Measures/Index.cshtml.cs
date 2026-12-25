using System.Globalization;
using MatBi.Core.Enums;
using MatBi.Core.Model;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Ai;
using MatBi.Infrastructure.Model;
using MatBi.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatBi.Web.Pages.Workspace.Measures;

/// <summary>The measures of the workspace.</summary>
[NeedsLevel(WorkspaceLevel.Edit)]
public sealed class IndexModel(ModelService models, ModelAi ai) : WorkspacePage
{
    /// <summary>What the AI proposes, after somebody asked for it.</summary>
    public Suggestions? Found { get; private set; }

    /// <summary>Whether an AI is there to be asked.</summary>
    public bool MayAsk { get; private set; }

    /// <summary>The proposals somebody ticked.</summary>
    [BindProperty]
    public IReadOnlyList<string> Pick { get; set; } = [];

    public ListView<MeasureView> List { get; private set; } = null!;

    public async Task OnGetAsync()
    {
        MayAsk = await ai.IsAvailableAsync(Ct);
        List = new ListView<MeasureView>(Request, await models.MeasuresAsync(Person, Workspace.Id, Ct), x => x.Name, x => $"{x.Description} {x.Table}", (T("Measure.One"), T("Measure.Many"), T("Measure.Search")));
    }

    public async Task<IActionResult> OnPostSuggestAsync()
    {
        await TryAsync(async () => Found = new Suggestions(Here("/measures"), await LinesAsync()));
        await OnGetAsync();
        return Page();
    }

    public async Task<IActionResult> OnPostApplyAsync()
    {
        if (await TryAsync(ApplyAsync))
        {
            Flash(T("Page.Saved"));
            return Redirect(Here("/measures"));
        }

        await OnGetAsync();
        return Page();
    }

    private async Task ApplyAsync()
    {
        foreach (var pick in Pick is { Count: > 0 and <= 50 } ? Pick : throw new RuleException("Ai.Suggestions.None"))
        {
            // Sum:c12:2:Umsatz, the kind, what it is of, the decimals and the name
            var parts = pick.Split(':', 4);
            if (parts.Length < 4 || !Enum.TryParse<MeasureKind>(parts[0], out var kind) || !int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var decimals))
            {
                throw new RuleException("Ai.Suggestions.None");
            }

            var of = QueryFields.Optional(parts[1].TrimStart('c', 't'));
            var table = parts[1].StartsWith('t');
            await models.SaveMeasureAsync(Person, Workspace.Id, 0, new MeasureForm(parts[3], null, kind, table ? of : null, table ? null : of, null, null, null, NumberFormat.Plain, decimals, null, 0), Ct);
        }
    }

    private async Task<IReadOnlyList<Suggestion>> LinesAsync()
    {
        var found = await ai.MeasuresAsync(Person, Workspace.Id, Ct);
        var catalog = await models.CatalogAsync(Person, Workspace.Id, Ct);
        return [.. found.Select(x => new Suggestion(FormattableString.Invariant($"{x.Kind}:{(x.TableId is { } table ? $"t{table}" : $"c{x.ColumnId}")}:{x.Decimals}:{x.Name}"), x.Name!, $"{T("MeasureKind." + x.Kind)}: {catalog.NameOf(x)}"))];
    }
}
