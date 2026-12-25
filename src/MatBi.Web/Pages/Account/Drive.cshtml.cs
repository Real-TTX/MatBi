using MatBi.Infrastructure.Sources;
using MatBi.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatBi.Web.Pages.Account;

/// <summary>The own MatDrive: connect it with an approval over there, or end that.</summary>
[SignedIn]
public sealed class DriveModel(DriveService drives) : ApprovalPage
{
    /// <summary>Where the person came from and goes on once it is connected. Only a page of MatBi.</summary>
    [BindProperty(SupportsGet = true, Name = "back")]
    public string? Origin { get; set; }

    /// <summary>Asks for a new approval although there is one.</summary>
    [BindProperty(SupportsGet = true)]
    public bool Renew { get; set; }

    public DriveAccount? Connected { get; private set; }

    /// <summary>What MatDrive says to the approval it gave. Null: it still holds.</summary>
    public string? Problem { get; private set; }

    public override string Own => "/account/drive?renew=" + (Renew ? "true" : "false") + (Home is null ? "" : "&back=" + Uri.EscapeDataString(Home));

    private string? Home => Url.IsLocalUrl(Origin) ? Origin : null;

    protected override Task<AppRequest> AskAsync() => drives.AskAsync(Person, Address, Request.Host.Host, Ct);

    protected override async Task<(AppApproval State, string Next)> LookAsync() => (await drives.ConnectAsync(Person, Ticket, Ct), Home ?? "/account/drive");

    protected override async Task LoadAsync()
    {
        Connected = await drives.AccountAsync(Person, Ct);
        Address ??= Connected?.Address ?? await drives.UsualAddressAsync(Ct);
        if (Connected is not null && !Renew)
        {
            try
            {
                await drives.LookAsync(Person, null, Ct);
            }
            catch (RuleException ex)
            {
                Problem = T(ex.Key, [.. ex.Values]);
            }
        }
    }

    public async Task<IActionResult> OnPostLeaveAsync()
    {
        await drives.LeaveAsync(Person, Ct);
        Flash(T("Drive.Left"));
        return Redirect("/account/drive");
    }
}
