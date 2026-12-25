using MatBi.Core.Accounts;
using MatBi.Core.Common;
using MatBi.Core.Dashboards;
using MatBi.Core.Data;
using MatBi.Core.Entities;

namespace MatBi.Core.Reports;

/// <summary>A dashboard, or a page of it, that goes out by mail. Everybody gets the numbers of their own rights.</summary>
public class Report : AuditableEntity
{
    public long WorkspaceId { get; set; }
    public Workspace? Workspace { get; set; }
    public long DashboardId { get; set; }
    public Dashboard? Dashboard { get; set; }

    /// <summary>Who has set it up and hears about a failure.</summary>
    public long? OwnerId { get; set; }
    public Account? Owner { get; set; }
    public string Name { get; set; } = string.Empty;

    /// <summary>The id of the page. Null: all of them.</summary>
    public string? Page { get; set; }

    /// <summary>What is chosen in the filters, as the fields of the address (<see cref="BoardState"/>).</summary>
    public Dictionary<string, IReadOnlyList<string>> Fields { get; set; } = [];

    public bool Pdf { get; set; }
    public bool Excel { get; set; }
    public bool Csv { get; set; }

    /// <summary>Whether the key figures stand in the mail itself.</summary>
    public bool Figures { get; set; }

    /// <summary>Whether the AI puts the numbers into words.</summary>
    public bool Summary { get; set; }
    public Audience Audience { get; set; } = new([], [], []);

    /// <summary>The MatDrive the files are stored in as well, with the numbers its owner may see. Null: none.</summary>
    public long? DriveLinkId { get; set; }
    public DriveLink? DriveLink { get; set; }

    /// <summary>The number of the folder. Null: the drive itself.</summary>
    public long? DriveFolder { get; set; }

    /// <summary>Its path, for people. Null: nothing is stored.</summary>
    public string? DrivePath { get; set; }
    public Plan Plan { get; set; } = Plan.ByHand;
    public bool Paused { get; set; }
    public DateTime? NextRunAt { get; set; }

    /// <summary>Set with the first failure that was mailed, cleared by the next success.</summary>
    public DateTime? FailureMailedAt { get; set; }

    /// <summary>Counted by the service, so that a run does not disturb the form.</summary>
    public uint Version { get; set; }
    public ICollection<ReportRun> Runs { get; set; } = [];
}

/// <summary>One time a report went out.</summary>
public class ReportRun
{
    public long Id { get; set; }
    public long ReportId { get; set; }
    public Report? Report { get; set; }
    public RunState State { get; set; }

    /// <summary>Whoever had it sent to themselves. Null: the plan, to everybody.</summary>
    public long? OnlyToId { get; set; }
    public Account? OnlyTo { get; set; }

    /// <summary>Somebody had the files stored in MatDrive, without a mail to anybody.</summary>
    public bool OnlyDrive { get; set; }
    public DateTime StartedAt { get; set; }
    public DateTime? EndedAt { get; set; }

    /// <summary>The key of the text, null when nothing went wrong.</summary>
    public string? Error { get; set; }
    public ICollection<ReportDelivery> Deliveries { get; set; } = [];
}

public enum DeliveryState
{
    /// <summary>The mail lies in the queue.</summary>
    Waiting = 1,
    Sent = 2,

    /// <summary>Nothing was sent, and that is right so.</summary>
    Skipped = 3,
    Failed = 4,
}

/// <summary>What became of a report for one recipient. Without any numbers.</summary>
public class ReportDelivery
{
    public long Id { get; set; }
    public long ReportRunId { get; set; }
    public ReportRun? Run { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;

    /// <summary>Whether the numbers were those of an account, or those of somebody without one.</summary>
    public bool Outside { get; set; }
    public DeliveryState State { get; set; }

    /// <summary>The key of the text.</summary>
    public string? Error { get; set; }
    public DateTime At { get; set; }
}
