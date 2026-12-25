using MatBi.Core.Rights;
using MatBi.Infrastructure.Ai;
using MatBi.Infrastructure.Model;
using MatBi.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatBi.Web.Pages.Workspace.Explore;

/// <summary>Choose measures and dimensions, see picture and table. Everything stands in the address, so that a view can be shared inside the workspace.</summary>
[NeedsLevel(WorkspaceLevel.View)]
public sealed class IndexModel(ModelService models, QueryService queries, ModelAi ai) : WorkspacePage
{
    /// <summary>A question in words, for the AI.</summary>
    [BindProperty]
    public string? Question { get; set; }

    /// <summary>Whether an AI is there to be asked.</summary>
    public bool MayAsk { get; private set; }

    /// <summary>What a question was understood as, in one line.</summary>
    public string? Understood { get; private set; }

    public QuerySelection Selection { get; private set; } = null!;

    public ResultView? Result { get; private set; }

    /// <summary>Why there is no result.</summary>
    public string? Problem { get; private set; }

    public bool MayEdit => Workspace.Level >= WorkspaceLevel.Edit;

    /// <summary>Whether there is anything to choose.</summary>
    public bool HasTables { get; private set; }

    public async Task OnGetAsync()
    {
        var catalog = await models.CatalogAsync(Person, Workspace.Id, Ct);
        HasTables = catalog.Tables.Count > 0;
        MayAsk = HasTables && await ai.IsAvailableAsync(Ct);
        Selection = new QuerySelection(catalog, Request.Query);
        Understood = Request.Query["ai"] == "1" && !Selection.IsEmpty ? Selection.Describe() : null;
        if (Selection.IsEmpty)
        {
            return;
        }

        try
        {
            Result = new ResultView(await queries.RunAsync(Person, Workspace.Id, Selection.Query() with { Total = true }, Ct), Selection.Chart, Selection.Compare);
        }
        catch (RuleException ex)
        {
            Problem = T(ex.Key, [.. ex.Values]);
        }
    }

    /// <summary>The answer of the AI becomes an ordinary address, which anybody could have put together by hand.</summary>
    public async Task<IActionResult> OnPostAskAsync()
    {
        AiQuestion? found = null;
        if (await TryAsync(async () => found = await ai.QuestionAsync(Person, Workspace.Id, Question, Ct)) && found is not null)
        {
            return Redirect(Here("/explore?" + new QuerySelection(await models.CatalogAsync(Person, Workspace.Id, Ct), found.Query, found.Chart).Address() + "&ai=1"));
        }

        await OnGetAsync();
        return Page();
    }

    public string Sorted(int column) => Here("/explore?" + Selection.Address(Selection.Sort == $"{column}d" ? $"{column}" : $"{column}d"));
}
