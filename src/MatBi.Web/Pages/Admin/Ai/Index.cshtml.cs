using MatBi.Core.Ai;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Ai;
using MatBi.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatBi.Web.Pages.Admin.Ai;

/// <summary>Who answers, and within which limits.</summary>
[Needs(Right.ManageAi)]
public sealed class IndexModel(AiAdminService ai) : PersonPage
{
    [BindProperty]
    public AiSettings Settings { get; set; } = new();

    public AiOverview Overview { get; private set; } = null!;

    public async Task OnGetAsync() => Settings = (Overview = await ai.OpenAsync(Person, Ct)).Settings;

    public async Task<IActionResult> OnPostAsync()
    {
        if (await TryAsync(() => ai.SaveSettingsAsync(Person, Settings, Ct)))
        {
            Flash(T("Page.Saved"));
            return Redirect("/admin/ai");
        }

        Overview = await ai.OpenAsync(Person, Ct);
        return Page();
    }

    public async Task<IActionResult> OnPostTestAsync()
    {
        var outcome = await ai.TestAsync(Person, Ct);
        if (outcome.Status == AiRunStatus.Done)
        {
            Flash(T("Ai.Test.Ok", outcome.Provider, outcome.Model));
        }
        else
        {
            FlashError(outcome.Error!);
        }

        return Redirect("/admin/ai");
    }
}
