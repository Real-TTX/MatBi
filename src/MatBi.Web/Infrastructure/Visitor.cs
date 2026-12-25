using MatBi.Core.Accounts;
using MatBi.Infrastructure.Dashboards;
using MatBi.Infrastructure.Workspaces;

namespace MatBi.Web.Infrastructure;

/// <summary>Who is behind the request, and which workspace or dashboard is open.</summary>
public sealed class Visitor
{
    public Session? Session { get; internal set; }

    public WorkspaceView? Workspace { get; internal set; }

    /// <summary>The dashboard of the address. Its workspace is only open as well when the person may use that.</summary>
    public DashboardView? Dashboard { get; internal set; }

    /// <summary>The link of the address (<c>/s/…</c>). Who is signed in plays no part there.</summary>
    public LinkVisit? Link { get; internal set; }

    /// <summary>The person, once completely signed in.</summary>
    public Person? Person => Session is { NeedsCode: false } ? Session.Person : null;
}

/// <summary>The version of the program, as it is shown.</summary>
public static class AppVersion
{
    public static string Current { get; } =
        System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(AppVersion).Assembly)?.InformationalVersion ?? "0";
}
