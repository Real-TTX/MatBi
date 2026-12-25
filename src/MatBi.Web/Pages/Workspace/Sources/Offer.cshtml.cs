using MatBi.Core.Data;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Sources;
using MatBi.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatBi.Web.Pages.Workspace.Sources;

/// <summary>What a connected Mat app offers. Nothing of it is made before somebody ticks it and presses the button.</summary>
[NeedsLevel(WorkspaceLevel.Edit)]
public sealed class OfferModel(AppSourceService apps, DataSourceService sources) : PlanPage
{
    [BindProperty(SupportsGet = true)]
    public long Source { get; set; }

    [BindProperty]
    public string[] Pick { get; set; } = [];

    /// <summary>Null when the app cannot be asked. The page says why.</summary>
    public AppOffer? Offer { get; private set; }

    public string Title { get; private set; } = "";

    public IReadOnlyList<string> Problems { get; private set; } = [];

    /// <summary>Whether the app says that the approval is gone.</summary>
    public bool Withdrawn { get; private set; }

    public override IReadOnlyList<Schedule> Kinds => [Schedule.Daily, Schedule.Minutes, Schedule.Weekly, Schedule.ByHand];

    public async Task OnGetAsync()
    {
        Schedule = Schedule.Daily;
        await LoadAsync();
    }

    public async Task<IActionResult> OnPostTablesAsync()
    {
        if (await TryAsync(() => apps.LoadAsync(Person, Workspace.Id, Source, Pick, ReadPlan(), Ct)))
        {
            return Redirect(Self);
        }

        await LoadAsync();
        return Page();
    }

    public async Task<IActionResult> OnPostAdoptAsync()
    {
        AppAdopted? done = null;
        if (Pick.Length == 0)
        {
            ModelState.AddModelError("", T("Ai.Suggestions.None"));
        }
        else if (await TryAsync(async () => done = await apps.AdoptAsync(Person, Workspace.Id, Source, Pick, Ct)) && done!.Problems.Count == 0)
        {
            Flash(T("Page.Saved"));
            return Redirect(done.Dashboard is { } dashboard ? Here(FormattableString.Invariant($"/dashboards/{dashboard}")) : Self);
        }

        Problems = done?.Problems ?? [];
        await LoadAsync();
        return Page();
    }

    private string Self => Here(FormattableString.Invariant($"/sources/{Source}/app"));

    private async Task LoadAsync()
    {
        Title = (await sources.OpenAsync(Person, Workspace.Id, Source, Ct)).Name;
        try
        {
            Offer = await apps.OfferAsync(Person, Workspace.Id, Source, Ct);
        }
        catch (RuleException ex)
        {
            Withdrawn = ex.Key == "Load.App.Withdrawn";
            ModelState.AddModelError("", PageTexts.Get(ex.Key, [.. ex.Values]));
        }
    }
}
