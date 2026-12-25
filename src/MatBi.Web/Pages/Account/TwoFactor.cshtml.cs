using MatBi.Infrastructure.Accounts;
using MatBi.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using QRCoder;

namespace MatBi.Web.Pages.Account;

/// <summary>The second factor: set up, new recovery codes, off.</summary>
[SignedIn]
public sealed class TwoFactorModel(TwoFactorService twoFactor) : PersonPage
{
    [BindProperty]
    public string? Password { get; set; }

    [BindProperty]
    public string? Code { get; set; }

    public bool On { get; private set; }

    public TwoFactorSetup? Setup { get; private set; }

    public IReadOnlyList<string>? Codes { get; private set; }

    public static string Picture(string address)
    {
        using var data = QRCodeGenerator.GenerateQrCode(address, QRCodeGenerator.ECCLevel.M);
        using var code = new PngByteQRCode(data);
        return "data:image/png;base64," + Convert.ToBase64String(code.GetGraphic(8));
    }

    public async Task OnGetAsync(bool setup = false)
    {
        On = await twoFactor.IsOnAsync(Person, Ct);
        Setup = setup && !On ? await twoFactor.BeginAsync(Session, Ct) : null;
    }

    public async Task<IActionResult> OnPostFinishAsync()
    {
        if (!await TryAsync(async () => Codes = await twoFactor.FinishAsync(Session, Password, Code, Ct)))
        {
            await OnGetAsync(true);
        }

        return Page();
    }

    public async Task<IActionResult> OnPostCodesAsync()
    {
        if (!await TryAsync(async () => Codes = await twoFactor.RenewCodesAsync(Session, Password, Ct)))
        {
            await OnGetAsync();
        }

        return Page();
    }

    public async Task<IActionResult> OnPostOffAsync()
    {
        if (await TryAsync(() => twoFactor.RemoveAsync(Session, Password, Ct)))
        {
            Flash(T("Page.Saved"));
            return Redirect("/account/two-factor");
        }

        await OnGetAsync();
        return Page();
    }
}
