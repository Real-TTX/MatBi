using System.Data.Common;
using MatBi.Core;
using MatBi.Core.Data;

namespace MatBi.Infrastructure.Loading;

/// <summary>A column of a source. Without a type MatBi finds it out from the values.</summary>
internal sealed record ReadColumn(string Name, ColumnType? Type)
{
    /// <summary>What people read, when the source has a name for them. It only counts for a new column.</summary>
    public string? Label { get; init; }

    /// <summary>A new column comes in hidden.</summary>
    public bool Hidden { get; init; }
}

/// <summary>Goes through the rows of a source, one at a time. Nothing keeps more than the current row.</summary>
internal abstract class RowReader : IAsyncDisposable
{
    public IReadOnlyList<ReadColumn> Columns { get; protected set; } = [];

    /// <summary>The number of the current row as a person counts it: the line of a file, the row of a sheet, else from 1.</summary>
    public long Row { get; protected set; }

    public abstract ValueTask<bool> NextAsync(CancellationToken cancel);

    public abstract object? Value(int column);

    public virtual ValueTask DisposeAsync() => ValueTask.CompletedTask;

    /// <summary>Names for the columns: empty ones get the letters of a spreadsheet, and none comes twice.</summary>
    protected static IReadOnlyList<string> Names(IEnumerable<string?> names)
    {
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<string>();
        foreach (var raw in names)
        {
            var name = (raw ?? "").Replace("\0", "", StringComparison.Ordinal).ReplaceLineEndings(" ").Trim();
            name = name.Length == 0 ? Letters(result.Count) : name.Length > Limits.ColumnName - 6 ? name[..(Limits.ColumnName - 6)] : name;
            result.Add(Free(name, taken));
        }

        return result.Count > Limits.Columns ? throw new RuleException("Load.TooManyColumns", null, Limits.Columns) : result;
    }

    internal static string Free(string name, HashSet<string> taken)
    {
        var free = name;
        for (var i = 2; !taken.Add(free); i++)
        {
            free = $"{name} ({i})";
        }

        return free;
    }

    internal static string Letters(int index)
    {
        var letters = "";
        for (index++; index > 0; index = (index - 1) / 26)
        {
            letters = (char)('A' + ((index - 1) % 26)) + letters;
        }

        return letters;
    }
}

/// <summary>Something that can be read from the start, more than once when its columns have no types.</summary>
internal abstract class RowSource : IAsyncDisposable
{
    /// <summary>Only rows above this value are of interest. A source that can leave the others out does so; the loader checks every row anyway.</summary>
    public (string Column, object Value)? Above { get; set; }

    public abstract Task<RowReader> OpenAsync(CancellationToken cancel);

    public virtual ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

/// <summary>The rows of a query. The types come from the database.</summary>
internal class QueryReader : RowReader
{
    private readonly DbDataReader _reader;

    protected QueryReader(DbDataReader reader)
    {
        _reader = reader;
        var names = Names(Enumerable.Range(0, reader.FieldCount).Select(reader.GetName));
        Columns = [.. names.Select((name, i) => new ReadColumn(name, TypeOf(reader.GetFieldType(i), reader.GetDataTypeName(i))))];
    }

    public override async ValueTask<bool> NextAsync(CancellationToken cancel)
    {
        if (!await _reader.ReadAsync(cancel))
        {
            return false;
        }

        Row++;
        return true;
    }

    public override object? Value(int column)
    {
        try
        {
            return _reader.IsDBNull(column) ? null : _reader.GetValue(column);
        }
        catch (Exception ex) when (ex is OverflowException or InvalidCastException or FormatException)
        {
            throw new RuleException("Load.DoesNotFit", null, Columns[column].Name, Row, "?");
        }
    }

    public override ValueTask DisposeAsync() => _reader.DisposeAsync();

    private static ColumnType TypeOf(Type type, string database) =>
        type == typeof(bool) ? ColumnType.YesNo
        : type == typeof(byte) || type == typeof(sbyte) || type == typeof(short) || type == typeof(ushort) || type == typeof(int) || type == typeof(uint) || type == typeof(long) ? ColumnType.Whole
        : type == typeof(decimal) || type == typeof(double) || type == typeof(float) || type == typeof(ulong) ? ColumnType.Decimal
        : type == typeof(DateOnly) || (type == typeof(DateTime) && database.Equals("date", StringComparison.OrdinalIgnoreCase)) ? ColumnType.Date
        : type == typeof(DateTime) || type == typeof(DateTimeOffset) ? ColumnType.DateTime
        : ColumnType.Text;
}
