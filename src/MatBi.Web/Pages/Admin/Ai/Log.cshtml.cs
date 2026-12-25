using MatBi.Core.Rights;
using MatBi.Infrastructure.Ai;
using MatBi.Web.Infrastructure;

namespace MatBi.Web.Pages.Admin.Ai;

/// <summary>The calls of the AI, the newest first.</summary>
[Needs(Right.ManageAi)]
public sealed class LogModel(AiAdminService ai) : PersonPage
{
    private const int PageSize = 50;

    public IReadOnlyList<AiRunLine> Lines { get; private set; } = [];

    public PagerModel Pager { get; private set; } = null!;

    public async Task OnGetAsync()
    {
        var all = await ai.RunsAsync(Person, Ct);
        var page = Math.Clamp(ListQuery.Page(Request), 1, Math.Max(1, (all.Count + PageSize - 1) / PageSize));
        Lines = [.. all.Skip((page - 1) * PageSize).Take(PageSize)];
        Pager = new PagerModel { Page = page, PageSize = PageSize, Total = all.Count, Url = number => "/admin/ai/log?page=" + number };
    }
}
