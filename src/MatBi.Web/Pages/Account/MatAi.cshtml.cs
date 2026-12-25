using MatBi.Infrastructure.Accounts;
using MatBi.Web.Infrastructure;
using MatBi.Web.Platform;
using Microsoft.AspNetCore.Mvc;

namespace MatBi.Web.Pages.Account;

/// <summary>Tells MatAi which person of MatBi somebody over there is, so that its chat answers with their rights.</summary>
[SignedIn]
public sealed class MatAiModel(ToolLinkService links, MatAiConnection connection) : PersonPage
{
    /// <summary>Whether MatAi is connected with this MatBi at all.</summary>
    public bool There { get; private set; }

    public ToolLinkState State { get; private set; }

    public DateTime? Since { get; private set; }

    /// <summary>Only right after somebody has asked for it.</summary>
    public string? Code { get; private set; }

    public async Task OnGetAsync()
    {
        if (await connection.NameAsync(Ct) is { } name)
        {
            There = true;
            (State, Since) = await links.StateAsync(Person, name, Ct);
        }
    }

    public async Task<IActionResult> OnPostCodeAsync()
    {
        await OnGetAsync();
        if (There)
        {
            Code = await links.CodeAsync(Person, Ct);
        }

        return Page();
    }

    public async Task<IActionResult> OnPostLeaveAsync()
    {
        await links.EndAsync(Person, Ct);
        Flash(T("Tool.Left"));
        return Redirect("/account/matai");
    }
}
