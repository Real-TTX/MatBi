using MatBi.Core.Accounts;
using MatBi.Core.Common;
using MatBi.Core.Entities;
using MatBi.Core.Rights;

namespace MatBi.Core.Dashboards;

/// <summary>A dashboard. People who only look see the published version, never the draft.</summary>
public class Dashboard : AuditableEntity
{
    public long WorkspaceId { get; set; }
    public Workspace? Workspace { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }

    /// <summary>What is being worked on.</summary>
    public DashboardDocument Draft { get; set; } = new();

    /// <summary>Counts every saving of the draft. Whoever saves names the one they started from.</summary>
    public int Revision { get; set; }

    /// <summary>The version people see. Null: not published yet.</summary>
    public int? Published { get; set; }

    /// <summary>The revision of the draft that is the same as the published version.</summary>
    public int? PublishedRevision { get; set; }

    /// <summary>Of name and description, which count at once and are not part of the draft.</summary>
    public uint Version { get; set; }

    /// <summary>Only the people of its own list see it, and those who manage the workspace.</summary>
    public bool Limited { get; set; }

    /// <summary>What the people of the workspace have put in, kept while somebody edits who has only this dashboard: they can choose from it and add nothing. Null: what the draft holds.</summary>
    public DashboardOffer? Offer { get; set; }
    public ICollection<DashboardAccess> Access { get; set; } = [];
    public ICollection<DashboardVersion> Versions { get; set; } = [];
    public ICollection<DashboardFavourite> Favourites { get; set; } = [];
}

/// <summary>A person or a group that may use this one dashboard, with or without the rest of the workspace. The level is to view or to edit.</summary>
public class DashboardAccess : AuditableEntity
{
    public long DashboardId { get; set; }
    public Dashboard? Dashboard { get; set; }
    public long? AccountId { get; set; }
    public Account? Account { get; set; }
    public long? GroupId { get; set; }
    public Group? Group { get; set; }
    public WorkspaceLevel Level { get; set; }
    public uint Version { get; set; }
}

/// <summary>What was published once. It never changes.</summary>
public class DashboardVersion
{
    public long Id { get; set; }
    public long DashboardId { get; set; }
    public Dashboard? Dashboard { get; set; }
    public int Number { get; set; }
    public DashboardDocument Document { get; set; } = new();
    public DateTime PublishedAt { get; set; }
    public long? AccountId { get; set; }
    public Account? Account { get; set; }
}

public class DashboardFavourite
{
    public long DashboardId { get; set; }
    public Dashboard? Dashboard { get; set; }
    public long AccountId { get; set; }
    public Account? Account { get; set; }
}

/// <summary>A key figure of a dashboard, or the dashboard itself, on a start page.</summary>
public class HomePin : AuditableEntity
{
    public long DashboardId { get; set; }
    public Dashboard? Dashboard { get; set; }

    /// <summary>Whose start page it is. Null: the home screen of everybody who opens MatOS.</summary>
    public long? AccountId { get; set; }
    public Account? Account { get; set; }

    /// <summary>The name of the tile in the document. Empty: the dashboard itself.</summary>
    public string Tile { get; set; } = string.Empty;
}

/// <summary>A picture for dashboards. Only the server reads it out, for a tile that shows it.</summary>
public class DashboardImage : AuditableEntity
{
    public long WorkspaceId { get; set; }
    public Workspace? Workspace { get; set; }

    /// <summary>Who has uploaded it.</summary>
    public long? AccountId { get; set; }
    public Account? Account { get; set; }
    public string Name { get; set; } = string.Empty;

    /// <summary>Found out from the bytes, not from what the browser says.</summary>
    public string Type { get; set; } = string.Empty;
    public byte[] Bytes { get; set; } = [];
}
