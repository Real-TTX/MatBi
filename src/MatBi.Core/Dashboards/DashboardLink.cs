using MatBi.Core.Common;

namespace MatBi.Core.Dashboards;

/// <summary>
/// An address that shows the published version of one dashboard without signing in. Whoever has it counts as a person without any right on rows. Withdrawing it deletes the row.
/// </summary>
public class DashboardLink : AuditableEntity
{
    public long DashboardId { get; set; }
    public Dashboard? Dashboard { get; set; }

    /// <summary>What it is for, seen only by those who manage it.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Of the secret part of the address. The address itself is shown once and stored nowhere.</summary>
    public byte[] TokenHash { get; set; } = [];
    public DateTime ExpiresAt { get; set; }
    public string? PasswordHash { get; set; }

    /// <summary>Whether the rows behind a number may be looked at.</summary>
    public bool Rows { get; set; }

    /// <summary>The only sites that may show it in a frame, as https://www.example.com. Empty: none.</summary>
    public List<string> Sites { get; set; } = [];

    /// <summary>The rows that whoever made the link has opened for it.</summary>
    public LinkRights Rights { get; set; } = new([]);
    public DateTime? LastUsedAt { get; set; }
    public int FailedTries { get; set; }
    public DateTime? LockedUntil { get; set; }

    /// <summary>Counted by the service, so that using the link does not disturb its form.</summary>
    public uint Version { get; set; }
}

/// <summary>Which rows are open for somebody who has no account.</summary>
public sealed record LinkRights(IReadOnlyList<OpenValues> Open);

/// <summary>The rows where the column has one of these values.</summary>
public sealed record OpenValues(long Column, IReadOnlyList<string> Values);
