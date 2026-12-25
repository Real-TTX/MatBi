using System.Globalization;
using MatBi.Infrastructure.Model;

namespace MatBi.Web.Infrastructure;

/// <summary>Columns to choose from in a form.</summary>
public static class QueryFields
{
    public static IReadOnlyList<Choice> Columns(Catalog catalog, Func<CatalogColumn, bool>? which = null)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        return [.. catalog.Tables.SelectMany(table => table.Columns.Where(x => which is null || which(x)).Select(x => new Choice(x.Id.ToString(CultureInfo.InvariantCulture), $"{table.Name} › {x.Name}", PageTexts.Get("ColumnType." + x.Type))))];
    }

    /// <summary>The number a field holds; 0 when nothing is chosen.</summary>
    public static long Number(string? text) => long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : 0;

    public static long? Optional(string? text) => Number(text) is > 0 and var id ? id : null;
}
