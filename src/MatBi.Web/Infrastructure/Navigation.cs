using MatBi.Core.Accounts;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Workspaces;

namespace MatBi.Web.Infrastructure;

/// <summary>A step of the breadcrumb.</summary>
public sealed record Crumb(string Text, string Url);

public sealed record MenuItem(string? Group, string Icon, string Text, string Url)
{
    public bool Holds(string path) => path == Url || path.StartsWith(Url + "/", StringComparison.Ordinal);
}

/// <summary>The menu: only what exists and what the person may use.</summary>
public sealed record Menu(IReadOnlyList<MenuItem> Items)
{
    public MenuItem? Active(string path) => Items.Where(item => item.Holds(path)).MaxBy(item => item.Url.Length);

    public static Menu For(Person person, WorkspaceView? workspace)
    {
        ArgumentNullException.ThrowIfNull(person);
        List<MenuItem> items = [new(null, "home", T("Nav.Home"), "/"), new(null, "briefcase", T("Nav.Workspaces"), "/workspaces")];
        if (workspace is not null)
        {
            var here = "/w/" + workspace.Id;
            items.Add(new(workspace.Name, "layers", T("Nav.Overview"), here));
            items.Add(new(workspace.Name, "dashboard", T("Nav.Dashboards"), here + "/dashboards"));
            items.Add(new(workspace.Name, "chart-column", T("Nav.Explore"), here + "/explore"));
            Add(items, workspace.Level >= WorkspaceLevel.Edit, workspace.Name, "mail", T("Nav.Reports"), here + "/reports");
            items.Add(new(workspace.Name, "bell", T("Nav.Alarms"), here + "/alarms"));
            Add(items, workspace.Level >= WorkspaceLevel.Manage, workspace.Name, "users", T("Nav.Access"), here + "/access");
            Add(items, workspace.Level >= WorkspaceLevel.Manage, workspace.Name, "settings", T("Nav.Settings"), here + "/settings");
            var (data, edits) = (T("Nav.Data"), workspace.Level >= WorkspaceLevel.Edit);
            items.Add(new(data, "table", T("Nav.Tables"), here + "/tables"));
            Add(items, edits, data, "network", T("Nav.Model"), here + "/model");
            Add(items, edits, data, "sum", T("Nav.Measures"), here + "/measures");
            Add(items, workspace.Level >= WorkspaceLevel.Manage, data, "shield", T("Nav.Rights"), here + "/rights");
            Add(items, edits, data, "download", T("Nav.Imports"), here + "/imports");
            Add(items, edits, data, "database", T("Nav.Sources"), here + "/sources");
        }

        var admin = T("Nav.Admin");
        Add(items, person.Can(Right.ManagePeople), admin, "user", T("Nav.People"), "/admin/people");
        Add(items, person.Can(Right.ManageGroups), admin, "users", T("Nav.Groups"), "/admin/groups");
        Add(items, person.Can(Right.ManageConnections), admin, "plug", T("Nav.Connections"), "/admin/connections");
        Add(items, person.Can(Right.ManageAi), admin, "sparkles", T("Nav.Ai"), "/admin/ai");
        Add(items, person.Can(Right.SeeSystem), admin, "settings", T("Nav.System"), "/admin/system");
        return new Menu(items);
    }

    private static void Add(List<MenuItem> items, bool allowed, string group, string icon, string text, string url)
    {
        if (allowed)
        {
            items.Add(new MenuItem(group, icon, text, url));
        }
    }

    private static string T(string key) => PageTexts.Get(key);
}
