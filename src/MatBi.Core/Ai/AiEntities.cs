namespace MatBi.Core.Ai;

/// <summary>What the AI is asked for. The actions beyond the test come with the later stages.</summary>
public enum AiAction
{
    /// <summary>A test of the connection.</summary>
    Test = 0,

    /// <summary>A question about the data gets an answer.</summary>
    Question = 1,

    /// <summary>A sentence becomes a formula.</summary>
    Formula = 2,

    /// <summary>Tables get their relationships.</summary>
    Model = 3,

    /// <summary>A wish becomes a dashboard.</summary>
    Dashboard = 4,

    /// <summary>A dashboard is put into words.</summary>
    Summary = 5,

    /// <summary>MatAi's chat or an automation asks for released measures.</summary>
    Tool = 6,
}

public enum AiRunStatus
{
    Done = 0,

    /// <summary>The provider refused or did not answer.</summary>
    Error = 1,

    /// <summary>The answer did not have the wanted shape, not even after asking again.</summary>
    Stuck = 2,

    /// <summary>Stopped before anything was sent: a limit, or the AI is off.</summary>
    Refused = 3,

    Cancelled = 4,
}

/// <summary>An own provider, used instead of the relay MatAi. At most one.</summary>
public class AiProfile
{
    public long Id { get; set; }

    /// <summary>One of the templates, or <c>custom</c>.</summary>
    public string Preset { get; set; } = string.Empty;
    public string Url { get; set; } = string.Empty;

    /// <summary>Encrypted. A server in the own network may need none.</summary>
    public string? ProtectedKey { get; set; }

    /// <summary>Empty until somebody has chosen one; until then the profile is not used.</summary>
    public string? Model { get; set; }
    public uint Version { get; set; }
}

/// <summary>One call of the AI. What somebody asked and what came back is not kept, only the size and the cost.</summary>
public class AiRun
{
    public long Id { get; set; }
    public AiAction Action { get; set; }
    public AiRunStatus Status { get; set; }
    public long? AccountId { get; set; }
    public long? WorkspaceId { get; set; }
    public string Provider { get; set; } = string.Empty;
    public string Model { get; set; } = string.Empty;
    public int PromptTokens { get; set; }
    public int CompletionTokens { get; set; }

    /// <summary>The provider gave no numbers: characters divided by four.</summary>
    public bool Estimated { get; set; }
    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }
    public string? Error { get; set; }
    public ICollection<AiRunStep> Steps { get; } = [];
}

/// <summary>A step of a run: what was sent, what came back, what was odd.</summary>
public class AiRunStep
{
    public long Id { get; set; }
    public long AiRunId { get; set; }
    public int Number { get; set; }
    public string Text { get; set; } = string.Empty;
}
