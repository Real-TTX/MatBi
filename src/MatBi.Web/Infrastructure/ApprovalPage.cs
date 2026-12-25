using MatBi.Infrastructure.Sources;
using Microsoft.AspNetCore.Mvc;

namespace MatBi.Web.Infrastructure;

/// <summary>A page that connects something for which somebody has to approve elsewhere: first an address, then a code (<c>_Approval</c>) until the approval is there. No password is typed here.</summary>
public abstract class ApprovalPage : PersonPage
{
    [BindProperty(Name = "Url")]
    public string? Address { get; set; }

    /// <summary>The approval that is waited for. Only the services can read it.</summary>
    [BindProperty]
    public string? Ticket { get; set; }

    [BindProperty]
    public string? AppName { get; set; }

    [BindProperty]
    public string? Code { get; set; }

    [BindProperty]
    public string? Link { get; set; }

    [BindProperty]
    public int Interval { get; set; }

    /// <summary>The link of the form came from the other side and went through the browser: only the web, nothing else.</summary>
    public Uri? Confirm => Uri.TryCreate(Link, UriKind.Absolute, out var url) && url.Scheme is "http" or "https" ? url : null;

    public bool Waiting => !string.IsNullOrEmpty(Ticket) && Confirm is not null;

    /// <summary>The address of this page, with what it needs to be itself.</summary>
    public abstract string Own { get; }

    /// <summary>More fields the form carries along.</summary>
    public virtual IReadOnlyList<(string Name, string Value)> Fields => [];

    protected abstract Task<AppRequest> AskAsync();

    /// <summary>Looks whether it is approved.</summary>
    /// <returns>Where it goes on once it is connected.</returns>
    protected abstract Task<(AppApproval State, string Next)> LookAsync();

    /// <summary>What a page shows besides the form.</summary>
    protected virtual Task LoadAsync() => Task.CompletedTask;

    /// <param name="ended">How the last approval ended, when the script found out.</param>
    public async Task OnGetAsync(AppApproval? ended = null, string? app = null)
    {
        if (ended is AppApproval.Denied or AppApproval.Gone && app?.Length <= Limits.Name)
        {
            ModelState.AddModelError("", T(ended == AppApproval.Denied ? "App.Denied" : "App.Gone", app));
        }

        await LoadAsync();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        AppRequest? asked = null;
        if (await TryAsync(async () => asked = await AskAsync()))
        {
            ModelState.Clear();
            (Ticket, AppName, Code, Link, Interval) = (asked!.Ticket, asked.AppName, asked.Code, asked.Url, asked.Interval);
        }
        else
        {
            Ticket = null;
        }

        await LoadAsync();
        return Page();
    }

    /// <summary>"I have approved it", and what the script asks every few seconds.</summary>
    public async Task<IActionResult> OnPostLookAsync(bool quiet = false)
    {
        var (state, next) = (AppApproval.Waiting, "");
        var asked = await TryAsync(async () => (state, next) = await LookAsync());
        if (asked && state == AppApproval.Connected)
        {
            Flash(T("App.Connected", AppName));
            return quiet ? new JsonResult(new { next }) : Redirect(next);
        }

        if (quiet)
        {
            var ended = FormattableString.Invariant($"{Own}{(Own.Contains('?', StringComparison.Ordinal) ? '&' : '?')}ended={state}&app={Uri.EscapeDataString(AppName ?? "")}");
            return new JsonResult(asked && state != AppApproval.Waiting ? new { next = ended } : new object());
        }

        if (asked && state == AppApproval.Waiting)
        {
            ModelState.AddModelError("", T("App.Waiting", AppName));
        }
        else
        {
            Ticket = null;
            if (asked)
            {
                ModelState.Clear();
                ModelState.AddModelError("", T(state == AppApproval.Denied ? "App.Denied" : "App.Gone", AppName));
            }
        }

        await LoadAsync();
        return Page();
    }
}
