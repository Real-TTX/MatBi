using System.Globalization;
using MatBi.Core.Accounts;
using MatBi.Infrastructure.Dashboards;

namespace MatBi.Web.Infrastructure;

/// <summary>The addresses around one dashboard for somebody who is signed in.</summary>
internal static class DashboardPlace
{
    public static string At(DashboardView dashboard, string path = "") => string.Create(CultureInfo.InvariantCulture, $"/w/{dashboard.Workspace}/dashboards/{dashboard.Id}{path}");
}

/// <summary>A page of one dashboard: <c>/w/3/dashboards/7/…</c>. Somebody can have the dashboard without its workspace.</summary>
public abstract class DashboardPageModel : BoardPage
{
    public Person Person => Visitor.Person ?? throw new InvalidOperationException("Nobody is signed in: the access attribute of the page is wrong.");

    /// <summary>As it was when the page was asked for.</summary>
    public DashboardView Dashboard => Visitor.Dashboard ?? throw new InvalidOperationException("No dashboard is open: the access attribute of the page is wrong.");

    protected long Id => Dashboard.Id;

    protected long WorkspaceId => Dashboard.Workspace;

    /// <summary>Where the person finds this dashboard among others.</summary>
    public Crumb List => Dashboard.Place is null ? new(T("Shared.Title"), "/shared") : new(T("Nav.Dashboards"), $"/w/{WorkspaceId}/dashboards");

    public string At(string path = "") => DashboardPlace.At(Dashboard, path);
}
