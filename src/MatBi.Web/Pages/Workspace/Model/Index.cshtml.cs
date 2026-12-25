using MatBi.Core.Rights;
using MatBi.Infrastructure.Ai;
using MatBi.Infrastructure.Model;
using MatBi.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatBi.Web.Pages.Workspace.Model;

/// <summary>The relationships between the tables, as a drawing to look at and a list to work with.</summary>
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

    public ListView<RelationshipView> List { get; private set; } = null!;

    public ModelDrawing Drawing { get; private set; } = null!;

    public async Task OnGetAsync()
    {
        var all = await models.RelationshipsAsync(Person, Workspace.Id, Ct);
        Drawing = new ModelDrawing(all);
        MayAsk = await ai.IsAvailableAsync(Ct);
        List = new ListView<RelationshipView>(Request, all, x => x.FromTable + " " + x.ToTable, x => x.FromColumn + " " + x.ToColumn, (T("Relationship.One"), T("Relationship.Many"), T("Relationship.Search")));
    }

    public async Task<IActionResult> OnPostSuggestAsync()
    {
        await TryAsync(async () => Found = new Suggestions(Here("/model"), [.. (await ai.RelationshipsAsync(Person, Workspace.Id, Ct))
            .Select(x => new Suggestion($"{x.FromColumnId}:{x.ToColumnId}", $"{x.FromTable} → {x.ToTable}", $"{x.FromColumn} → {x.ToColumn}"))]));
        await OnGetAsync();
        return Page();
    }

    public async Task<IActionResult> OnPostApplyAsync()
    {
        if (await TryAsync(ApplyAsync))
        {
            Flash(T("Page.Saved"));
            return Redirect(Here("/model"));
        }

        await OnGetAsync();
        return Page();
    }

    private async Task ApplyAsync()
    {
        foreach (var pick in Pick is { Count: > 0 and <= 50 } ? Pick : throw new RuleException("Ai.Suggestions.None"))
        {
            var parts = pick.Split(':');
            await models.SaveRelationshipAsync(Person, Workspace.Id, 0, new RelationshipForm(QueryFields.Optional(parts[0]) ?? 0, QueryFields.Optional(parts[^1]) ?? 0, 0), Ct);
        }
    }
}
