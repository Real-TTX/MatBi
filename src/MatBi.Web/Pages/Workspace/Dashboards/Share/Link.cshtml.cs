using System.Globalization;
using MatBi.Core.Dashboards;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Dashboards;
using MatBi.Infrastructure.Instance;
using MatBi.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatBi.Web.Pages.Workspace.Dashboards.Share;

/// <summary>A link without signing in: until when, with which password, which rows and in whose frames. Its address is shown once, after it was made.</summary>
[NeedsDashboard(WorkspaceLevel.Manage)]
public sealed class LinkModel(LinkService links, InstanceService instance) : DashboardPageModel
{
    [BindProperty(SupportsGet = true)]
    public string Link { get; set; } = "";

    [BindProperty]
    public string? Name { get; set; }

    /// <summary>The last day, as 2026-12-31.</summary>
    [BindProperty]
    public string? Until { get; set; } = Day(UiDates.Today.AddDays(30));

    [BindProperty]
    public bool Protected { get; set; }

    [BindProperty]
    public string? Password { get; set; }

    [BindProperty]
    public bool Rows { get; set; }

    [BindProperty]
    public string? Sites { get; set; }

    /// <summary>For each column the open values, joined as in <see cref="BoardView.Between"/>.</summary>
    [BindProperty(SupportsGet = true)]
    public Dictionary<string, string?> Open { get; set; } = [];

    [BindProperty]
    public uint Version { get; set; }

    public bool Fresh => Link == "new";

    /// <summary>Whether a password is stored already.</summary>
    public bool HasPassword { get; private set; }

    public LinkScope Scope { get; private set; } = null!;

    /// <summary>The whole address, right after it was made. It is stored nowhere.</summary>
    public string? Address { get; private set; }

    public string Embed => $"<iframe src=\"{Address}\" title=\"{System.Net.WebUtility.HtmlEncode(Dashboard.Name)}\" width=\"100%\" height=\"800\" style=\"border:0\" loading=\"lazy\" referrerpolicy=\"no-referrer\"></iframe>";

    private long Number => long.TryParse(Link, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : 0;

    private IReadOnlyList<OpenValues> Chosen => [.. Open.Where(x => long.TryParse(x.Key, NumberStyles.None, CultureInfo.InvariantCulture, out _) && !string.IsNullOrEmpty(x.Value))
        .Select(x => new OpenValues(long.Parse(x.Key, CultureInfo.InvariantCulture), x.Value!.Split(BoardView.Between).Select(y => y == BoardView.Nothing ? "" : y).ToList()))];

    public Task OnGetAsync() => LoadAsync(true);

    /// <summary>The sentence for what is chosen in the form right now.</summary>
    public async Task<IActionResult> OnGetShowsAsync()
    {
        try
        {
            return Content(BoardTexts.Shows(await links.ScopeAsync(Person, WorkspaceId, Id, new LinkRights(Chosen), false, Ct)));
        }
        catch (RuleException ex)
        {
            return Content(T(ex.Key, [.. ex.Values]));
        }
    }

    public async Task<IActionResult> OnPostAsync()
    {
        var form = new LinkForm(Name, DateOnly.TryParseExact(Until, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var until) ? until : null, Protected, Password, Rows, Sites, Chosen, Version);
        string? token = null;
        if (await TryAsync(async () =>
        {
            if (Fresh)
            {
                token = await links.CreateAsync(Person, WorkspaceId, Id, form, Ct);
            }
            else
            {
                await links.SaveAsync(Person, WorkspaceId, Id, Number, form, Ct);
            }
        }))
        {
            if (token is not null)
            {
                return await ShowAsync(token);
            }

            Flash(T("Page.Saved"));
            return Redirect(At("/share"));
        }

        await LoadAsync(Conflicted);
        return Page();
    }

    public async Task<IActionResult> OnPostRenewAsync() => await ShowAsync(await links.RenewAsync(Person, WorkspaceId, Id, Number, Ct));

    public async Task<IActionResult> OnPostDeleteAsync()
    {
        await links.WithdrawAsync(Person, WorkspaceId, Id, Number, Ct);
        Flash(T("Share.Link.Withdrawn"));
        return Redirect(At("/share"));
    }

    private static string Day(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private async Task<IActionResult> ShowAsync(string token)
    {
        Address = $"{await instance.PublicUrlAsync(Ct) ?? $"{Request.Scheme}://{Request.Host}"}/s/{token}";
        if (!Fresh)
        {
            await LoadAsync(true);
            return Page();
        }

        Scope = await links.ScopeAsync(Person, WorkspaceId, Id, new LinkRights(Chosen), false, Ct);
        return Page();
    }

    private async Task LoadAsync(bool values)
    {
        if (!Fresh)
        {
            var link = await links.OpenAsync(Person, WorkspaceId, Id, Number, Ct);
            HasPassword = link.Protected;
            if (values)
            {
                (Name, Until, Protected, Rows, Sites, Version) = (link.Name, Day(DateOnly.FromDateTime(UiDates.Local(link.ExpiresAt.AddMinutes(-1)))), link.Protected, link.Rows, string.Join("\n", link.Sites), link.Version);
                Open = link.Rights.Open.ToDictionary(x => x.Column.ToString(CultureInfo.InvariantCulture), x => (string?)string.Join(BoardView.Between, x.Values.Select(y => y.Length == 0 ? BoardView.Nothing : y)));
            }
        }

        Scope = await links.ScopeAsync(Person, WorkspaceId, Id, new LinkRights(Chosen), true, Ct);
    }
}
