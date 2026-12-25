using MatBi.Core.Reports;

namespace MatBi.Core.Instance;

/// <summary>The settings of the installation. One row.</summary>
public class SystemSetting
{
    public long Id { get; set; }

    /// <summary>The address people use, for links in mails. Empty: the address of the request.</summary>
    public string? PublicUrl { get; set; }

    /// <summary>Whether dashboards may be shown and sent to somebody without an account. While it is off, no link works.</summary>
    public bool AllowLinks { get; set; }

    /// <summary>Whether a source may lie on this very machine (localhost). Off: somebody who may make sources could else reach what only listens there.</summary>
    public bool AllowLocal { get; set; }

    /// <summary>The settings of the AI as JSON.</summary>
    public string? Ai { get; set; }
}

/// <summary>A notification on its way into the centre of MatOS. The content is encrypted, because it holds numbers; once handed over the row goes.</summary>
public class Notice
{
    public long Id { get; set; }

    /// <summary>What it is about: the same thing for the same person has the same key.</summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>It says that something is over.</summary>
    public bool Over { get; set; }
    public string Content { get; set; } = string.Empty;
    public DateTime CreateDate { get; set; }
    public DateTime NextAt { get; set; }
    public int Attempts { get; set; }
}

/// <summary>A mail on its way. The content is encrypted, because it can hold the link of an invitation; once sent the row goes.</summary>
public class OutgoingMail
{
    public long Id { get; set; }
    public string To { get; set; } = string.Empty;
    public string? Content { get; set; }
    public DateTime CreateDate { get; set; }
    public DateTime NextAt { get; set; }
    public int Attempts { get; set; }

    /// <summary>What hangs on it, encrypted like the content.</summary>
    public byte[]? File { get; set; }

    /// <summary>The line in the history of a report that hears what became of it.</summary>
    public long? ReportDeliveryId { get; set; }
    public ReportDelivery? ReportDelivery { get; set; }

    /// <summary>Why it was given up. Then the content is gone.</summary>
    public string? Error { get; set; }
}
