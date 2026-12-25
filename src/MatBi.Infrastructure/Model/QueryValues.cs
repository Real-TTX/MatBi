using MatBi.Core;
using MatBi.Core.Data;
using MatBi.Infrastructure.Loading;

namespace MatBi.Infrastructure.Model;

/// <summary>Values of filters and rules: dates as 2026-12-31, numbers with a point.</summary>
internal static class QueryValues
{
    public static string ArrayType(ColumnType type) => TableStore.SqlType(type) + "[]";

    /// <summary>The values as an array of the type of the column.</summary>
    /// <param name="lenient">Leaves out what does not fit; null when nothing is left. Else such a value is an error.</param>
    public static Array? Read(IEnumerable<string> texts, ColumnType type, bool lenient = false)
    {
        var values = new List<object>();
        foreach (var text in texts)
        {
            if (type == ColumnType.Text)
            {
                values.Add(text);
            }
            else if (Values.TryRead(text, type, Notation.English, TimeZoneInfo.Utc, out var value) && value is not null)
            {
                values.Add(value);
            }
            else if (!lenient)
            {
                throw new RuleException("Query.Value", "Filters", text.Length > 40 ? text[..40] + "…" : text);
            }
        }

        return values.Count == 0 && lenient ? null : type switch
        {
            ColumnType.Whole => values.Cast<long>().ToArray(),
            ColumnType.Decimal => values.Cast<decimal>().ToArray(),
            ColumnType.Date => values.Cast<DateOnly>().ToArray(),
            ColumnType.DateTime => values.Cast<DateTime>().ToArray(),
            ColumnType.YesNo => values.Cast<bool>().ToArray(),
            _ => values.Cast<string>().ToArray(),
        };
    }
}
