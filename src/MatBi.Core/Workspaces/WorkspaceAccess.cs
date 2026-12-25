using MatBi.Core.Accounts;
using MatBi.Core.Common;
using MatBi.Core.Entities;
using MatBi.Core.Rights;

namespace MatBi.Core.Workspaces;

/// <summary>One line of the access list of a workspace: a person or a group, and what they may do.</summary>
public class WorkspaceAccess : AuditableEntity
{
    public long WorkspaceId { get; set; }
    public Workspace? Workspace { get; set; }
    public long? AccountId { get; set; }
    public Account? Account { get; set; }
    public long? GroupId { get; set; }
    public Group? Group { get; set; }
    public WorkspaceLevel Level { get; set; }
    public uint Version { get; set; }
}
