using MatBi.Core.Accounts;
using MatBi.Core.Rights;

namespace MatBi.Web.Infrastructure;

/// <summary>What stands there while somebody has no workspace: one button, or whom to ask.</summary>
public static class WorkspaceEmpty
{
    public static EmptyStateModel For(Person person)
    {
        ArgumentNullException.ThrowIfNull(person);
        return person.Can(Right.CreateWorkspaces)
            ? new EmptyStateModel("briefcase", PageTexts.Get("Home.Empty"), PageTexts.Get("Home.Empty.Create"), true, "/workspaces/new", PageTexts.Get("Workspace.New"))
            : new EmptyStateModel("briefcase", PageTexts.Get("Home.Empty"), PageTexts.Get("Home.Empty.Wait"), true);
    }
}
