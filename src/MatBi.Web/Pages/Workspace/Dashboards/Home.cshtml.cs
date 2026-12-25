using MatBi.Core.Rights;
using MatBi.Infrastructure.Dashboards;
using MatBi.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatBi.Web.Pages.Workspace.Dashboards;

/// <summary>Which key figures of a dashboard stand on the own start page, and which everybody sees on the home screen of MatOS.</summary>
[NeedsDashboard(WorkspaceLevel.View)]
public sealed class HomeModel(HomeService home) : DashboardPageModel
{
    /// <summary>The dashboard itself among its tiles.</summary>
    private const string Whole = "*";

    [BindProperty]
    public string? Mine { get; set; }

    [BindProperty]
    public string? Everyone { get; set; }

    public IReadOnlyList<Choice> Choices { get; private set; } = [];

    /// <summary>Whether the person decides what everybody sees.</summary>
    public bool Gives { get; private set; }

    public Task OnGetAsync() => LoadAsync(true);

    public async Task<IActionResult> OnPostAsync()
    {
        var gives = (await home.OpenAsync(Person, WorkspaceId, Id, Ct)).Everyone is not null;
        if (await TryAsync(() => home.SaveAsync(Person, WorkspaceId, Id, Read(Mine), gives ? Read(Everyone) : null, Ct)))
        {
            Flash(T("Page.Saved"));
            return Redirect(At());
        }

        await LoadAsync(false);
        return Page();
    }

    private static List<string> Read(string? text) => [.. (text ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(x => x == Whole ? "" : x)];

    private static string Write(IReadOnlyList<string> tiles) => string.Join(',', tiles.Select(x => x.Length == 0 ? Whole : x));

    private async Task LoadAsync(bool fresh)
    {
        var choice = await home.OpenAsync(Person, WorkspaceId, Id, Ct);
        Choices = [new(Whole, T("Home.Whole")), .. choice.Tiles.Select(x => new Choice(x.Id, BoardTexts.Title(x, choice.Names) ?? BoardTexts.Kind(x.Kind)))];
        Gives = choice.Everyone is not null;
        if (fresh)
        {
            (Mine, Everyone) = (Write(choice.Mine), Write(choice.Everyone ?? []));
        }
    }
}
