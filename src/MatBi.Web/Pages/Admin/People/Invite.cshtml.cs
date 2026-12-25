using MatBi.Core.Rights;
using MatBi.Infrastructure.People;
using MatBi.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatBi.Web.Pages.Admin.People;

/// <summary>Invites somebody. The link is shown once.</summary>
[Needs(Right.ManagePeople)]
public sealed class InviteModel(PeopleService people) : PersonPage
{
    [BindProperty]
    public string? Name { get; set; }

    [BindProperty]
    public string? Email { get; set; }

    [BindProperty]
    public AppRole Role { get; set; } = AppRole.Member;

    public string? Link { get; private set; }

    public IReadOnlyList<Choice> Roles { get; } = [.. Enum.GetValues<AppRole>().Select(x => new Choice(x.ToString(), T("Role." + x), T("Role." + x + ".Text")))];

    public void OnGet()
    {
    }

    public async Task<IActionResult> OnPostAsync()
    {
        InvitationSent? sent = null;
        if (await TryAsync(async () => sent = await people.InviteAsync(Person, Name, Email, Role, $"{Request.Scheme}://{Request.Host}", Ct)) && sent!.Mailed)
        {
            Flash(T("People.Invited", Email));
            return Redirect("/admin/people");
        }

        Link = sent?.Link;
        return Page();
    }
}
