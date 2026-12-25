using MatBi.Core.Accounts;
using MatBi.Core.Common;
using MatBi.Core.Entities;
using MatBi.Core.Model;

namespace MatBi.Core.Data;

public enum SourceKind
{
    /// <summary>An uploaded CSV or Excel file.</summary>
    File = 1,
    Postgres = 2,
    SqlServer = 3,
    MySql = 4,

    /// <summary>JSON from a web address.</summary>
    Web = 5,

    /// <summary>Another Mat app that offers its tables (<see cref="AppContract"/>).</summary>
    App = 6,

    /// <summary>A CSV or Excel file, or a folder of them, in somebody's MatDrive.</summary>
    Drive = 7,
}

/// <summary>What a column holds.</summary>
public enum ColumnType
{
    Text = 1,
    Whole = 2,
    Decimal = 3,
    Date = 4,
    DateTime = 5,
    YesNo = 6,
}

/// <summary>How numbers and dates are written in a text. Automatic looks at all values of the column.</summary>
public enum Notation
{
    Automatic = 0,

    /// <summary>1.234,56 and 31/12/2026</summary>
    German = 1,

    /// <summary>1,234.56 and 12/31/2026</summary>
    English = 2,
}

public enum TableKind
{
    /// <summary>Filled by an import.</summary>
    Imported = 1,

    /// <summary>Rows entered by hand.</summary>
    Own = 2,
    Calendar = 3,

    /// <summary>The result of a query, calculated anew after the tables it uses have changed.</summary>
    Calculated = 4,
}

public enum LoadMode
{
    All = 0,

    /// <summary>Only the rows above the highest value of one column.</summary>
    OnlyNew = 1,
}

public enum Schedule
{
    ByHand = 0,
    Minutes = 1,
    Daily = 2,
    Weekly = 3,
    Monthly = 4,
}

public enum RunState
{
    Running = 1,
    Done = 2,
    Failed = 3,
    Cancelled = 4,
}

/// <summary>Where rows come from. What is secret lies encrypted in <see cref="ProtectedSecret"/> and never leaves the services.</summary>
public class DataSource : AuditableEntity
{
    public long WorkspaceId { get; set; }
    public Workspace? Workspace { get; set; }
    public string Name { get; set; } = string.Empty;
    public SourceKind Kind { get; set; }

    /// <summary><see cref="SourceSettings"/> as JSON.</summary>
    public SourceSettings Settings { get; set; } = new();
    public string? ProtectedSecret { get; set; }

    /// <summary>Whose MatDrive it is read from, with the rights of that person. Null once the person has ended the connection.</summary>
    public long? DriveLinkId { get; set; }
    public DriveLink? DriveLink { get; set; }
    public uint Version { get; set; }
}

/// <summary>What is not secret about a source. Each kind uses its own part.</summary>
public sealed record SourceSettings
{
    public string? Host { get; init; }
    public int? Port { get; init; }
    public string? Database { get; init; }
    public string? User { get; init; }

    /// <summary>The connection has to be encrypted.</summary>
    public bool Encrypt { get; init; }

    /// <summary>The certificate of the server is not checked.</summary>
    public bool TrustCertificate { get; init; }
    public string? Url { get; init; }

    /// <summary>The name of the header the secret goes into, for example Authorization.</summary>
    public string? Header { get; init; }

    /// <summary>The name of the uploaded file as the person knows it.</summary>
    public string? FileName { get; init; }

    /// <summary>Its name in the folder of the files.</summary>
    public string? StoredFile { get; init; }

    /// <summary>The id and the name of the Mat app.</summary>
    public string? App { get; init; }
    public string? AppName { get; init; }

    /// <summary>Who approved it over there, as a name.</summary>
    public string? Account { get; init; }

    /// <summary>The language the names of tables and columns were asked for.</summary>
    public string? Language { get; init; }

    /// <summary>The number of the file or the folder in MatDrive. A folder without one is the whole drive.</summary>
    public long? DriveItem { get; init; }

    /// <summary>All CSV and Excel files in the folder are one table.</summary>
    public bool DriveFolder { get; init; }
}

/// <summary>What is read from a source, how and when.</summary>
public class Import : AuditableEntity
{
    public long WorkspaceId { get; set; }
    public Workspace? Workspace { get; set; }
    public long DataSourceId { get; set; }
    public DataSource? DataSource { get; set; }
    public long DataTableId { get; set; }
    public DataTable? DataTable { get; set; }

    /// <summary>Who gets the mail after a failure.</summary>
    public long? OwnerId { get; set; }
    public Account? Owner { get; set; }
    public string Name { get; set; } = string.Empty;
    public ReadSettings Read { get; set; } = new();
    public LoadMode Mode { get; set; }

    /// <summary>The name of the column that says what is new.</summary>
    public string? NewBy { get; set; }

    /// <summary>The name of the column whose value stands only once in the table: a newer row replaces the older one. Null: rows are only added.</summary>
    public string? KeyBy { get; set; }

    /// <summary>What the source said the last run ended with, and the shape the rows had then. A source that knows its changes goes on from there; a file that is still the same is not loaded again.</summary>
    public string? State { get; set; }
    public string? Shape { get; set; }

    /// <summary>When all rows came in last, from a source that else sends only its changes.</summary>
    public DateTime? FullAt { get; set; }
    public Schedule Schedule { get; set; }
    public int? EveryMinutes { get; set; }
    public TimeOnly? TimeOfDay { get; set; }

    /// <summary>Monday is bit 0.</summary>
    public int Weekdays { get; set; }
    public string TimeZone { get; set; } = "Europe/Berlin";
    public Plan Plan => new(Schedule, EveryMinutes, TimeOfDay, Weekdays, null, TimeZone);
    public DateTime? NextRunAt { get; set; }

    /// <summary>Since when it fails. Set with the first failure that was mailed, cleared by the next success.</summary>
    public DateTime? FailureMailedAt { get; set; }
    public uint Version { get; set; }
    public ICollection<ImportRun> Runs { get; set; } = [];
}

/// <summary>What is read: a table or a query of a database, a sheet of a workbook, a list inside a JSON document.</summary>
public sealed record ReadSettings
{
    public string? Table { get; init; }
    public string? Query { get; init; }
    public string? Sheet { get; init; }

    /// <summary>The way to the list in a JSON document, for example <c>data.items</c>.</summary>
    public string? Path { get; init; }

    /// <summary>What separates the values of a CSV file. Empty: MatBi finds out.</summary>
    public string? Separator { get; init; }

    /// <summary>The first line already holds values and no names.</summary>
    public bool NoHeader { get; init; }
}

public class ImportRun
{
    public long Id { get; set; }
    public long ImportId { get; set; }
    public Import? Import { get; set; }
    public RunState State { get; set; }
    public bool Scheduled { get; set; }
    public DateTime StartedAt { get; set; }
    public DateTime? EndedAt { get; set; }
    public long Rows { get; set; }

    /// <summary>The key of the text that says why it failed, with its values.</summary>
    public string? Error { get; set; }
    public List<string> ErrorValues { get; set; } = [];
}

/// <summary>A table of a workspace. Its rows lie in the schema <c>data</c> under <see cref="Physical"/>.</summary>
public class DataTable : AuditableEntity
{
    public long WorkspaceId { get; set; }
    public Workspace? Workspace { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public TableKind Kind { get; set; }

    /// <summary>Null until the first run is through.</summary>
    public string? Physical { get; set; }
    public long Rows { get; set; }
    public DateTime? LoadedAt { get; set; }

    /// <summary>What the calendar covers, as JSON.</summary>
    public CalendarSettings? Calendar { get; set; }

    /// <summary>What a calculated table is made of. Its columns are found by <c>d12:3</c> (column and grain), <c>m5</c> (measure) and <c>v5</c> (the measure in the other period).</summary>
    public DataQuery? Query { get; set; }

    /// <summary>The rows it is made of have changed since, or were never calculated.</summary>
    public bool Stale { get; set; }

    /// <summary>The key of the text that says why it could not be calculated.</summary>
    public string? Problem { get; set; }
    public List<string> ProblemValues { get; set; } = [];

    /// <summary>The tables with rights on rows it is made of, and that somebody who manages the workspace has allowed for everybody. A new one hides the table again.</summary>
    public List<long> ReleasedFor { get; set; } = [];
    public uint Version { get; set; }
    public ICollection<DataColumn> Columns { get; set; } = [];
}

/// <param name="State">See <see cref="Holidays.States"/>.</param>
/// <param name="Language">Of the names in the rows, chosen once.</param>
/// <param name="More">Further states, joined by a comma. Each of them has its holidays and workdays in columns of its own, because a day has one row.</param>
public sealed record CalendarSettings(int FromYear, int ToYear, string State, string Language, string More = "")
{
    /// <summary>The further states, <c>DE</c> for the days that are free everywhere.</summary>
    public IReadOnlyList<string> Others() => (More ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries);
}

public class DataColumn : AuditableEntity
{
    public long DataTableId { get; set; }
    public DataTable? DataTable { get; set; }

    /// <summary>The name in the source. An import finds the column by it.</summary>
    public string SourceName { get; set; } = string.Empty;

    /// <summary>The name people see and formulas use.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>The column in the physical table is <c>c{Number}</c>. It never changes.</summary>
    public int Number { get; set; }
    public int Position { get; set; }
    public ColumnType Type { get; set; }

    /// <summary>A person chose the type, later runs keep it.</summary>
    public bool TypeFixed { get; set; }
    public Notation Notation { get; set; }

    /// <summary>A formula. Such a column has no place in the physical table and no run touches it.</summary>
    public string? Formula { get; set; }

    /// <summary>Not shown to those who only look, and never answered by a query.</summary>
    public bool Hidden { get; set; }

    /// <summary>The last run did not find it in the source. It stays, empty, so that formulas keep working.</summary>
    public bool Missing { get; set; }
    public uint Version { get; set; }
}
