using MatBi.Core.Rights;
using MatBi.Infrastructure.Alarms;
using MatBi.Infrastructure.Dashboards;
using MatBi.Infrastructure.Workspaces;
using MatBi.Web.Infrastructure;

namespace MatBi.Web.Pages;

/// <summary>The start page: the dashboards of the person, the favourites first, and the workspaces.</summary>
[SignedIn]
public sealed class IndexModel(WorkspaceService workspaces, DashboardService dashboards, HomeService home, AlarmService alarms) : PersonPage
{
    private const int Most = 8;

    public IReadOnlyList<DashboardView> Dashboards { get; private set; } = [];

    public IReadOnlyList<WorkspaceView> Workspaces { get; private set; } = [];

    /// <summary>The key figures the person has put here.</summary>
    public IReadOnlyList<HomeWords> Numbers { get; private set; } = [];

    /// <summary>What has crossed its limit for the person.</summary>
    public IReadOnlyList<AlarmView> Alarms { get; private set; } = [];

    /// <summary>How many dashboards the person has without their workspace.</summary>
    public int Shared { get; private set; }

    public EmptyStateModel Empty => WorkspaceEmpty.For(Person);

    public async Task OnGetAsync()
    {
        var all = await dashboards.HomeAsync(Person, Ct);
        (Workspaces, Dashboards, Shared) = (await workspaces.ListAsync(Person, cancel: Ct), [.. all.Take(Most)], all.Count(x => x.Place is null));
        Alarms = await alarms.ActiveAsync(Person, Ct);
        Numbers = [.. (await home.MineAsync(Person, Ct)).Select(HomeWords.Of)];
    }
}
