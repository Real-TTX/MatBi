namespace MatBi.Core.Rights;

/// <summary>What somebody is in the whole app.</summary>
public enum AppRole
{
    /// <summary>Uses what is shared.</summary>
    Member = 0,

    /// <summary>May also create workspaces ("Ersteller").</summary>
    Creator = 1,

    /// <summary>May do everything and sees every workspace.</summary>
    Administrator = 2,
}

/// <summary>What the role of the app allows.</summary>
public enum Right
{
    CreateWorkspaces,
    ManagePeople,
    ManageGroups,
    ManageConnections,
    ManageAi,
    SeeSystem,
}

/// <summary>What somebody may do in one workspace. A higher level holds the lower ones.</summary>
public enum WorkspaceLevel
{
    View = 1,
    Edit = 2,
    Manage = 3,
}

public static class RoleRights
{
    public static bool Has(this AppRole role, Right right) => role switch
    {
        AppRole.Administrator => true,
        AppRole.Creator => right == Right.CreateWorkspaces,
        _ => false,
    };
}
