using MatBi.Core.Rights;
using MatBi.Infrastructure.People;
using MatBi.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatBi.Web.Pages.Admin.People;

/// <summary>One person: name, address, role, closed or not.</summary>
[Needs(Right.ManagePeople)]
public sealed class EditModel(PeopleService people) : PersonPage
{
    [BindProperty(SupportsGet = true)]
    public long Id { get; set; }

    [BindProperty]
    public string? Name { get; set; }

    [BindProperty]
    public string? Email { get; set; }

    [BindProperty]
    public AppRole Role { get; set; }

    [BindProperty]
    public bool Disabled { get; set; }

    [BindProperty]
    public uint Version { get; set; }

    public PersonDetail Detail { get; private set; } = null!;

    public IReadOnlyList<Choice> Roles { get; } = [.. Enum.GetValues<AppRole>().Select(x => new Choice(x.ToString(), T("Role." + x), T("Role." + x + ".Text")))];

    public Task OnGetAsync() => LoadAsync(true);

    public Task<IActionResult> OnPostAsync() => DoAsync(() => people.SaveAsync(Person, Id, new PersonForm(Name, Email, Role, Disabled, Version), Ct), T("Page.Saved"));

    public Task<IActionResult> OnPostDeleteAsync() => DoAsync(() => people.DeleteAsync(Person, Id, Ct), T("Page.Deleted"));

    public Task<IActionResult> OnPostTwoFactorAsync() => DoAsync(() => people.ResetTwoFactorAsync(Person, Id, Ct), T("Page.Saved"));

    private async Task<IActionResult> DoAsync(Func<Task> change, string done)
    {
        if (await TryAsync(change))
        {
            Flash(done);
            return Redirect("/admin/people");
        }

        await LoadAsync(Conflicted);
        return Page();
    }

    private async Task LoadAsync(bool values)
    {
        Detail = await people.OpenAsync(Person, Id, Ct);
        if (values)
        {
            (Name, Email, Role, Disabled, Version) = (Detail.Name, Detail.Email, Detail.Role, Detail.Disabled, Detail.Version);
        }
    }
}
