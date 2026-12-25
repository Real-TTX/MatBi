using System.Globalization;
using System.Text.Json;
using MatBi.Core;
using MatBi.Core.Data;

namespace MatBi.Infrastructure.Loading;

/// <summary>What a source that knows its changes says once the last row is read.</summary>
/// <param name="Gone">Values of the column <see cref="IChangingSource.Group"/> whose rows are no longer there.</param>
/// <param name="State">What to ask with the next time.</param>
/// <param name="Total">How many rows there have to be now, when it says so.</param>
internal sealed record Changes(IReadOnlyList<object> Gone, string? State, long? Total);

/// <summary>A source that can say what has changed since the last time, what is gone included.</summary>
internal interface IChangingSource
{
    /// <summary>Where the last run ended. Null: everything is wanted.</summary>
    string? Since { get; set; }

    /// <summary>Known once it is open: these are all rows, whatever was asked for.</summary>
    bool Full { get; }

    /// <summary>The column whose value stands only once.</summary>
    string Key { get; }

    /// <summary>The column whose rows are replaced together.</summary>
    string Group { get; }

    /// <summary>Changes when the rows look different. Then only everything will do.</summary>
    string Shape { get; }

    /// <summary>Known after the last row.</summary>
    Changes Changes { get; }
}

/// <summary>The rows of a table of another Mat app, page by page.</summary>
internal sealed class AppRows(MatAppClient apps, AppPlace place, string? table) : RowSource, IChangingSource
{
    private const int Take = 1000;
    private AppTable? _table;

    public string? Since { get; set; }

    public bool Full { get; private set; } = true;

    public string Key => _table!.Key;

    public string Group => _table!.Group;

    public string Shape => _table!.Shape;

    public Changes Changes { get; private set; } = new([], null, null);

    public override async Task<RowReader> OpenAsync(CancellationToken cancel)
    {
        _table ??= (await apps.SchemaAsync(place, cancel)).Table(table) ?? throw new RuleException("Load.App.NoTable", null, place.Name);
        var gone = new List<object>();
        Changes = new Changes(gone, null, null);
        var first = await PageAsync(null);
        Full = Since is null || first.Full;
        return new Pages(_table, first, PageAsync);

        async Task<AppRowsPage> PageAsync(string? cursor)
        {
            var page = await apps.RowsAsync(place, _table.Name, Since, cursor, Take, cancel);
            if (page.Rows is null || page.Next is { } next && (next == cursor || next.Length is 0 or > 2000) || page.State?.Length > 2000)
            {
                throw new RuleException("Load.App.NoAnswer", null, place.Name);
            }

            var column = _table.Columns.First(x => x.Name == _table.Group);
            gone.AddRange((page.Gone ?? []).Select(x => Read(x, column, 0) ?? throw new RuleException("Load.App.NoAnswer", null, place.Name)));
            Changes = new Changes(gone, page.State ?? Changes.State, page.Next is null ? page.Total : null); // the first page says where the next run goes on
            return page;
        }
    }

    /// <summary>Exactly what the contract says for each type. Nothing is guessed, and an amount never becomes a floating point number.</summary>
    private static object? Read(JsonElement value, AppColumn column, long row)
    {
        if (value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            return null;
        }

        var text = value.ValueKind == JsonValueKind.String ? value.GetString()! : value.GetRawText();
        object? read = column.Kind switch
        {
            ColumnType.Text => value.ValueKind == JsonValueKind.String ? text : null,
            ColumnType.Whole => long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var whole) ? whole : null,
            ColumnType.Decimal => value.ValueKind == JsonValueKind.String && decimal.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var exact) ? exact : null,
            ColumnType.Date => DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null,
            ColumnType.DateTime => text.Length > 10 && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var moment) ? moment : null,
            ColumnType.YesNo => value.ValueKind is JsonValueKind.True or JsonValueKind.False ? value.GetBoolean() : null,
            _ => null,
        };
        return read ?? throw new RuleException("Load.DoesNotFit", null, column.Label, row, text.Length > 40 ? text[..40] + "…" : text);
    }

    private sealed class Pages : RowReader
    {
        private readonly AppTable _table;
        private readonly Func<string?, Task<AppRowsPage>> _next;
        private AppRowsPage _page;
        private int[] _places = [];
        private int _at = -1;

        public Pages(AppTable table, AppRowsPage first, Func<string?, Task<AppRowsPage>> next)
        {
            (_table, _page, _next) = (table, first, next);
            Columns = [.. table.Columns.Select(x => new ReadColumn(x.Name, x.Kind) { Label = x.Label, Hidden = x.Hidden })];
            Order();
        }

        public override async ValueTask<bool> NextAsync(CancellationToken cancel)
        {
            while (++_at >= _page.Rows!.Count)
            {
                if (_page.Next is not { } cursor)
                {
                    return false;
                }

                (_page, _at) = (await _next(cursor), -1);
                Order();
            }

            Row++;
            return true;
        }

        public override object? Value(int column) => _places[column] < _page.Rows![_at].Count ? Read(_page.Rows[_at][_places[column]], _table.Columns[column], Row) : throw new RuleException("Load.App.Broken", null, _table.Name);

        /// <summary>Where the values of each column stand on this page. All of them have to be there.</summary>
        private void Order()
        {
            var names = _page.Columns ?? [];
            _places = [.. _table.Columns.Select(x => names.IndexOf(x.Name))];
            if (_page.Rows!.Count > 0 && _places.Contains(-1))
            {
                throw new RuleException("Load.App.Broken", null, _table.Name);
            }
        }
    }
}

internal static class Lists
{
    public static int IndexOf(this IReadOnlyList<string> list, string value)
    {
        for (var i = 0; i < list.Count; i++)
        {
            if (list[i] == value)
            {
                return i;
            }
        }

        return -1;
    }
}
