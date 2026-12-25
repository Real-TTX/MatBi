using System.Globalization;
using MatBi.Core.Data;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Ai;
using MatBi.Infrastructure.Tables;
using MatBi.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatBi.Web.Pages.Workspace.Tables;

/// <summary>The columns of a table with their types.</summary>
[NeedsLevel(WorkspaceLevel.View)]
public sealed class ColumnsModel(TableService tables, ModelAi ai) : TablePage(tables, "columns")
{
    public IReadOnlyList<ColumnView> Lines { get; private set; } = [];

    /// <summary>What the AI proposes, after somebody asked for it.</summary>
    public Suggestions? Found { get; private set; }

    /// <summary>Whether an AI is there to be asked about the types.</summary>
    public bool MayAsk { get; private set; }

    /// <summary>The proposals somebody ticked: <c>12:Text:Automatic</c>.</summary>
    [BindProperty]
    public IReadOnlyList<string> Pick { get; set; } = [];

    public async Task OnGetAsync()
    {
        await OpenAsync();
        Lines = await Tables.ColumnsAsync(Person, Workspace.Id, TableId, Ct);
        MayAsk = MayEdit && Table.Kind == TableKind.Imported && Lines.Count > 0 && await ai.IsAvailableAsync(Ct);
    }

    public async Task<IActionResult> OnPostSuggestAsync()
    {
        await TryAsync(async () => Found = new Suggestions(At("/columns"), [.. (await ai.ColumnTypesAsync(Person, Workspace.Id, TableId, Ct))
            .Select(x => new Suggestion($"{x.Column}:{x.Type}:{x.Notation}", x.Name, T("Column.Type.Change", T("ColumnType." + x.Before), T("ColumnType." + x.Type))))]));
        if (Found?.Lines.Count == 0)
        {
            Flash(T("Column.AllRight"));
            return Redirect(At("/columns"));
        }

        await OnGetAsync();
        return Page();
    }

    public async Task<IActionResult> OnPostApplyAsync()
    {
        if (await TryAsync(ApplyAsync))
        {
            Flash(T("Page.Saved"));
            return Redirect(At("/columns"));
        }

        await OnGetAsync();
        return Page();
    }

    private async Task ApplyAsync()
    {
        var columns = (await Tables.ColumnsAsync(Person, Workspace.Id, TableId, Ct)).Where(x => !x.Calculated).ToDictionary(x => x.Id);
        foreach (var pick in Pick is { Count: > 0 and <= 50 } ? Pick : throw new RuleException("Ai.Suggestions.None"))
        {
            if (pick.Split(':') is not [var id, var type, var notation] || !long.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var number) || !columns.TryGetValue(number, out var column)
                || !Enum.TryParse<ColumnType>(type, out var wanted) || !Enum.TryParse<Notation>(notation, out var written))
            {
                throw new RuleException("Ai.Suggestions.None");
            }

            await Tables.SaveColumnAsync(Person, Workspace.Id, TableId, number, new ColumnForm(column.Name, wanted, written, column.Version, column.Hidden), Ct);
        }
    }
}
