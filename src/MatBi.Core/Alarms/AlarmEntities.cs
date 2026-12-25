using MatBi.Core.Accounts;
using MatBi.Core.Common;
using MatBi.Core.Data;
using MatBi.Core.Entities;
using MatBi.Core.Model;
using MatBi.Core.Reports;

namespace MatBi.Core.Alarms;

public enum AlarmRule
{
    Above = 1,
    Below = 2,

    /// <summary>Against the period of <see cref="DataQuery.Compare"/>, in percent of what it was.</summary>
    RisesBy = 3,
    FallsBy = 4,
}

/// <summary>Watches one number. Everybody on the list has it calculated with their own rights, and hears once when it crosses the limit and once when that is over.</summary>
public class Alarm : AuditableEntity
{
    public long WorkspaceId { get; set; }
    public Workspace? Workspace { get; set; }

    /// <summary>Who has set it up and hears when it can no longer be checked.</summary>
    public long? OwnerId { get; set; }
    public Account? Owner { get; set; }
    public string Name { get; set; } = string.Empty;

    /// <summary>One measure without dimensions, with its period and filters.</summary>
    public DataQuery Query { get; set; } = new();
    public AlarmRule Rule { get; set; }

    /// <summary>As the measure is shown: 25 for 25 %. For a change always in percent.</summary>
    public decimal Limit { get; set; }

    /// <summary>Whether it looks after every import and every other change of the tables it reads.</summary>
    public bool AfterData { get; set; }
    public Plan Plan { get; set; } = Plan.ByHand;

    /// <summary>From when to when no mail goes out, in the time zone of the plan. It may go over midnight. Null: always.</summary>
    public TimeOnly? QuietFrom { get; set; }
    public TimeOnly? QuietTo { get; set; }
    public Audience Audience { get; set; } = new([], [], []);
    public bool Paused { get; set; }
    public DateTime? NextRunAt { get; set; }

    /// <summary>The numbers are new, so it looks as soon as it can.</summary>
    public bool Due { get; set; }

    /// <summary>When the quiet hours end in which somebody would have got a mail.</summary>
    public DateTime? QuietEndsAt { get; set; }
    public DateTime? CheckedAt { get; set; }

    /// <summary>The key of the text that says why nobody's number could be calculated.</summary>
    public string? Problem { get; set; }

    /// <summary>When the owner got a mail about the problem. The next one comes only after it has worked again.</summary>
    public DateTime? FailureMailedAt { get; set; }

    /// <summary>Counted by the service, so that a check does not disturb the form.</summary>
    public uint Version { get; set; }
    public ICollection<AlarmState> States { get; set; } = [];
    public ICollection<AlarmEvent> Events { get; set; } = [];
}

/// <summary>How an alarm stands for one person. The numbers are theirs and are shown to nobody else.</summary>
public class AlarmState
{
    public long AlarmId { get; set; }
    public Alarm? Alarm { get; set; }
    public long AccountId { get; set; }
    public Account? Account { get; set; }

    /// <summary>Whether the limit is crossed. A missing number changes nothing.</summary>
    public bool Active { get; set; }

    /// <summary>What the person knows by mail.</summary>
    public bool Told { get; set; }
    public DateTime? Since { get; set; }
    public decimal? Value { get; set; }
    public decimal? Before { get; set; }

    /// <summary>The key of the text that says why this person gets no number.</summary>
    public string? Problem { get; set; }
}

/// <summary>An alarm began or was over for one person.</summary>
public class AlarmEvent
{
    public long Id { get; set; }
    public long AlarmId { get; set; }
    public Alarm? Alarm { get; set; }
    public long AccountId { get; set; }
    public Account? Account { get; set; }
    public DateTime At { get; set; }
    public bool Active { get; set; }
    public decimal? Value { get; set; }
    public decimal? Before { get; set; }
}
