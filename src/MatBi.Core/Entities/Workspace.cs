using MatBi.Core.Common;
using MatBi.Core.Workspaces;

namespace MatBi.Core.Entities;

/// <summary>The place everything belongs to: sources, imports, tables, dashboards. Who may see it says <see cref="Access"/>.</summary>
public class Workspace : SoftDeletableEntity
{
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string Colour { get; set; } = "#6d5df6";

    /// <summary>Whether MatAi may see values and not only the names of tables and columns.</summary>
    public bool AiSeesValues { get; set; }
    public uint Version { get; set; }

    public ICollection<WorkspaceAccess> Access { get; set; } = [];
}
