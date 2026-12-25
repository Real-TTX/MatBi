using MatBi.Core.Accounts;
using MatBi.Core.Common;
using MatBi.Core.Data;
using MatBi.Core.Entities;
using MatBi.Core.Enums;

namespace MatBi.Core.Model;

/// <summary>Many rows of one table belong to one row of another. The key on the side "To" holds every value only once.</summary>
public class Relationship : AuditableEntity
{
    public long WorkspaceId { get; set; }
    public Workspace? Workspace { get; set; }
    public long FromTableId { get; set; }
    public DataTable? FromTable { get; set; }
    public long FromColumnId { get; set; }
    public DataColumn? FromColumn { get; set; }
    public long ToTableId { get; set; }
    public DataTable? ToTable { get; set; }
    public long ToColumnId { get; set; }
    public DataColumn? ToColumn { get; set; }

    /// <summary>The key of the text that says why it cannot be used since the last change of the rows. Nothing is calculated over it until then.</summary>
    public string? Problem { get; set; }
    public uint Version { get; set; }
}

public enum MeasureKind
{
    Sum = 1,

    /// <summary>The rows of a table, or the filled values of a column.</summary>
    Count = 2,
    DistinctCount = 3,
    Average = 4,
    Minimum = 5,
    Maximum = 6,

    /// <summary>One measure divided by another.</summary>
    Ratio = 7,
    Formula = 8,
}

public class Measure : AuditableEntity
{
    public long WorkspaceId { get; set; }
    public Workspace? Workspace { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public MeasureKind Kind { get; set; }

    /// <summary>Whose rows are counted, and where a formula looks for columns without a table.</summary>
    public long? DataTableId { get; set; }
    public DataTable? DataTable { get; set; }
    public long? ColumnId { get; set; }
    public DataColumn? Column { get; set; }
    public long? NumeratorId { get; set; }
    public Measure? Numerator { get; set; }
    public long? DenominatorId { get; set; }
    public Measure? Denominator { get; set; }

    /// <summary>With the numbers of columns and measures in place of their names, see <see cref="Formula.Store"/>.</summary>
    public string? Formula { get; set; }

    /// <summary>The source and the id over there, when a Mat app proposed it, for example <c>s12:revenue</c>. Whatever it is called here, it is known by this.</summary>
    public string? Origin { get; set; }
    public NumberFormat Format { get; set; }
    public int Decimals { get; set; }
    public string? Currency { get; set; }

    /// <summary>Whether MatAi's chat and automations may ask for it. An editor decides that for each measure.</summary>
    public bool ForAi { get; set; }
    public uint Version { get; set; }
}

/// <summary>
/// Which rows of a table a person or a group may see: those where the column is one of the values. As soon as a table has a rule, whoever only looks and is met by none sees nothing.
/// When the person or the group is deleted the rule stays, met by nobody, so that the table does not open by itself.
/// </summary>
public class RowRule : AuditableEntity
{
    public long DataTableId { get; set; }
    public DataTable? DataTable { get; set; }
    public long ColumnId { get; set; }
    public DataColumn? Column { get; set; }
    public long? AccountId { get; set; }
    public Account? Account { get; set; }
    public long? GroupId { get; set; }
    public Group? Group { get; set; }

    /// <summary>Dates as 2026-12-31, numbers with a point.</summary>
    public List<string> Values { get; set; } = [];
    public uint Version { get; set; }
}
