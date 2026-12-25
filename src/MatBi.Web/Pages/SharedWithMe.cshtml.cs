using MatBi.Infrastructure.Dashboards;
using MatBi.Web.Infrastructure;

namespace MatBi.Web.Pages;

/// <summary>The dashboards the person has without the workspace they belong to.</summary>
[SignedIn]
public sealed class SharedWithMeModel(DashboardService dashboards) : PersonPage
{
    public ListView<DashboardView> List { get; private set; } = null!;

    public async Task OnGetAsync() => List = new ListView<DashboardView>(Request, await dashboards.SharedAsync(Person, Ct), x => x.Name, x => x.Description, (T("Dashboards.One"), T("Dashboards.Many"), T("Dashboards.Search")));
}
