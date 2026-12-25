using MatBi.Core.Accounts;
using MatBi.Core.Dashboards;
using MatBi.Core.Model;
using MatBi.Core.Rights;

namespace MatBi.Infrastructure.Model;

/// <summary>Who asks for numbers, and how far that goes. Nothing is read without one.</summary>
/// <param name="Level">What the person may do in the workspace. Null: nothing there is open to them but one dashboard.</param>
/// <param name="Account">Whose rights on rows count. Null: somebody without an account, who has none.</param>
public sealed record Reading(long Workspace, WorkspaceLevel? Level, long? Account)
{
    /// <summary>The only columns and measures that exist for them. Null: all of the workspace.</summary>
    public DashboardOffer? Only { get; init; }

    /// <summary>Whether they may know what the tables behind the numbers are called.</summary>
    public bool Inside => Only is null;

    /// <summary>The rows somebody who manages the workspace has opened for a link. The tables they are in count as limited, whether they have rules or not.</summary>
    public LinkRights? Opened { get; init; }

    /// <summary>Who edits the workspace sees every row and hears what is wrong with a formula.</summary>
    public bool Edits => Level >= WorkspaceLevel.Edit;

    /// <summary>Whose queries wait for each other: those of one person, or of everybody with the same link.</summary>
    internal long Gate { get; private init; } = Account ?? 0;

    internal static Reading Of(Person person, long workspace, WorkspaceLevel level) => new(workspace, level, person.Id);

    /// <summary>Somebody without an account: only what the document holds, and only the rows that are open for the link.</summary>
    internal static Reading OfLink(long workspace, long link, DashboardDocument shown, LinkRights rights) => new(workspace, null, null) { Only = DashboardOffer.Of(shown), Opened = rights, Gate = -link };
}
