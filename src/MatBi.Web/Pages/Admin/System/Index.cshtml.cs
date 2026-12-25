using MatBi.Core.Rights;
using MatBi.Infrastructure.Instance;
using MatBi.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatBi.Web.Pages.Admin.System;

/// <summary>The state of the installation and its public address.</summary>
[Needs(Right.SeeSystem)]
public sealed class IndexModel(InstanceService instance) : PersonPage
{
    [BindProperty]
    public string? PublicUrl { get; set; }

    [BindProperty]
    public bool AllowLinks { get; set; }

    [BindProperty]
    public bool AllowLocal { get; set; }

    public bool Fixed => instance.PublicUrlFixed;

    public InstanceNumbers Numbers { get; private set; } = null!;

    public (string Database, string? MailServer) Places { get; private set; }

    public async Task OnGetAsync()
    {
        (PublicUrl, AllowLinks, AllowLocal) = (await instance.PublicUrlAsync(Ct), await instance.AllowLinksAsync(Ct), await instance.AllowLocalAsync(Ct));
        await LoadAsync();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (await TryAsync(async () =>
        {
            await instance.SavePublicUrlAsync(Person, PublicUrl, Ct);
            await instance.SaveLinksAsync(Person, AllowLinks, Ct);
            await instance.SaveLocalAsync(Person, AllowLocal, Ct);
        }))
        {
            Flash(T("Page.Saved"));
            return Redirect("/admin/system");
        }

        await LoadAsync();
        return Page();
    }

    public async Task<IActionResult> OnPostMailAsync()
    {
        if (await TryAsync(() => instance.TryMailAsync(Person, Ct)))
        {
            Flash(T("System.Mail.Tried", Person.Email));
            return Redirect("/admin/system");
        }

        await OnGetAsync();
        return Page();
    }

    public async Task<IActionResult> OnPostCleanUpAsync()
    {
        Flash(T("System.CleanUp.Done", await instance.CleanUpAsync(Person, Ct)));
        return Redirect("/admin/system");
    }

    private async Task LoadAsync() => (Numbers, Places) = (await instance.NumbersAsync(Person, Ct), instance.Places(Person));
}
