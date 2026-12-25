using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace MatBi.Core.Data;

/// <summary>What a Mat app offers to be read: the contract <c>data.tables</c>, version 1. Described in docs/DATA-CONTRACT.md; every name here is a name on the wire.</summary>
public static class AppContract
{
    public const string Capability = "data.tables";
    public const int Version = 1;

    /// <summary>Where it lies in every app, below its address.</summary>
    public const string Root = "/api/provides/data.tables";

    /// <summary>How MatBi calls itself when it asks for approval.</summary>
    public const string Client = "matbi";

    public static JsonSerializerOptions Json { get; } = new(JsonSerializerDefaults.Web) { MaxDepth = 16, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
}

/// <param name="Contract"><see cref="AppContract.Capability"/>.</param>
/// <param name="Versions">Every version of the contract it speaks.</param>
public sealed record AppInfo(string? Contract, IReadOnlyList<int>? Versions, AppName? App);

/// <param name="Id">Small letters, for example <c>matbill</c>.</param>
public sealed record AppName(string? Id, string? Name, string? Version = null);

/// <summary>An approval that waits for somebody in the other app.</summary>
/// <param name="DeviceCode">Secret. Whoever has it gets the token once it is approved.</param>
/// <param name="UserCode">What the person compares.</param>
/// <param name="VerificationUrl">The page of the other app.</param>
/// <param name="Interval">Seconds between two questions.</param>
public sealed record AppSignIn(string DeviceCode, string UserCode, string VerificationUrl, int Interval, int ExpiresIn);

public sealed record AppToken(string Token, string? AccountName);

/// <summary>Everything the approving person may see, and what the app proposes to do with it.</summary>
public sealed partial record AppSchema
{
    private const int MostTables = 100;
    private const int MostProposals = 100;

    public int Version { get; init; }
    public AppName? App { get; init; }

    /// <summary>Who approved it, as a name.</summary>
    public string? Account { get; init; }
    public IReadOnlyList<AppTable> Tables { get; init; } = [];
    public IReadOnlyList<AppRelationship> Relationships { get; init; } = [];
    public IReadOnlyList<AppMeasure> Measures { get; init; } = [];
    public IReadOnlyList<AppDashboard> Dashboards { get; init; } = [];

    public AppTable? Table(string? name) => Tables.FirstOrDefault(x => x.Name == name);

    /// <summary>The table and the column behind <c>invoices.net</c>.</summary>
    public (AppTable Table, AppColumn Column)? Find(string? path) =>
        path?.Split('.') is [var table, var column] && Table(table) is { } found && found.Columns.FirstOrDefault(x => x.Name == column) is { } known ? (found, known) : null;

    /// <summary>The other app is a stranger: what it sends is checked like the input of one.</summary>
    /// <exception cref="RuleException">It does not keep to the contract, and where.</exception>
    public AppSchema Check()
    {
        Demand(Version == AppContract.Version, "version");
        Demand(Tables.Count is > 0 and <= MostTables && Unique(Tables.Select(x => x.Name)), "tables");
        foreach (var table in Tables)
        {
            Demand(Name().IsMatch(table.Name) && Label(table.Label, Limits.Name) && (table.Description?.Length ?? 0) <= Limits.Description, table.Name);
            Demand(table.Columns.Count is > 0 and <= Limits.Columns && Unique(table.Columns.Select(x => x.Name)), table.Name);
            foreach (var column in table.Columns)
            {
                Demand(Name().IsMatch(column.Name) && Label(column.Label, Limits.ColumnName - 6) && column.Kind is not null, $"{table.Name}.{column.Name}");
            }

            Demand(table.Columns.Any(x => x.Name == table.Key && x.Kind is ColumnType.Whole or ColumnType.Text), table.Name + ".key");
            Demand(table.Columns.Any(x => x.Name == table.Group && x.Kind is ColumnType.Whole or ColumnType.Text), table.Name + ".replaceBy");
        }

        Demand(Relationships.Count <= MostProposals && Relationships.All(x => Find(x.From) is not null && Find(x.To) is { } to && to.Table.Key == to.Column.Name), "relationships");
        Demand(Measures.Count <= MostProposals && Unique(Measures.Select(x => x.Id)) && Unique(Measures.Select(x => x.Name)), "measures");
        foreach (var measure in Measures)
        {
            Demand(Name().IsMatch(measure.Id) && Label(measure.Name, Limits.Name) && (measure.Description?.Length ?? 0) <= Limits.Description && measure.Decimals is null or >= 0 and <= 6 && (measure.Currency?.Length ?? 0) <= 3, "measures." + measure.Id);
            Demand(measure.Kind == "ratio"
                ? Measures.Any(x => x.Id == measure.Of && x.Kind != "ratio") && Measures.Any(x => x.Id == measure.To && x.Kind != "ratio")
                : Table(measure.Table) is { } table && (measure.Kind == "count" && measure.Column is null || Find($"{table.Name}.{measure.Column}") is { } column && Fits(measure.Kind, column.Column.Kind))
                    && (measure.Only is null || measure.Kind is "sum" or "count" && Find($"{table.Name}.{measure.Only.Column}") is { Column.Kind: ColumnType.Text or ColumnType.YesNo or ColumnType.Whole } && measure.Only.Values.Count is > 0 and <= 20 && measure.Only.Values.All(x => x.Length <= 100)), "measures." + measure.Id);
        }

        Demand(Dashboards.Count <= 10 && Unique(Dashboards.Select(x => x.Id)) && Dashboards.All(x => Name().IsMatch(x.Id) && Label(x.Name, Limits.Name) && x.Tiles.Count is > 0 and <= 30 && x.Filters.Count <= 10), "dashboards");
        return this;
    }

    private static bool Fits(string kind, ColumnType? type) => kind switch
    {
        "sum" or "average" => type is ColumnType.Whole or ColumnType.Decimal,
        "min" or "max" => type is ColumnType.Whole or ColumnType.Decimal or ColumnType.Date or ColumnType.DateTime,
        "count" or "distinct" => true,
        _ => false,
    };

    private static bool Label(string? text, int most) => !string.IsNullOrWhiteSpace(text) && text.Length <= most && text.AsSpan().IndexOfAny('[', ']') < 0 && !text.Any(char.IsControl);

    private static bool Unique(IEnumerable<string> names) => names.GroupBy(x => x, StringComparer.OrdinalIgnoreCase).All(x => x.Count() == 1);

    private static void Demand(bool fine, string where)
    {
        if (!fine)
        {
            throw new RuleException("Load.App.Broken", null, where.Length > 80 ? where[..80] : where);
        }
    }

    [GeneratedRegex("^[A-Za-z][A-Za-z0-9_]{0,59}$")]
    private static partial Regex Name();
}

/// <param name="Name">Never changes. MatBi finds its table by it.</param>
/// <param name="Label">What people read, in the language that was asked for.</param>
/// <param name="Key">The column whose value stands only once.</param>
/// <param name="ReplaceBy">When rows have changed, everything with the same value here is replaced. Without it: the key.</param>
public sealed record AppTable(string Name, string Label, string? Description, string Key, string? ReplaceBy, IReadOnlyList<AppColumn> Columns)
{
    [JsonIgnore]
    public string Group => ReplaceBy ?? Key;

    /// <summary>Changes when what is loaded has another shape. Then everything is loaded again.</summary>
    [JsonIgnore]
    public string Shape => string.Join('|', Columns.Select(x => x.Name + ':' + x.Type).Prepend(Group));
}

/// <param name="Type"><c>text</c>, <c>whole</c>, <c>decimal</c>, <c>date</c>, <c>datetime</c> or <c>yesno</c>.</param>
/// <param name="Hidden">A number that only ties tables together. It comes in hidden.</param>
public sealed record AppColumn(string Name, string Label, string Type, bool Hidden = false)
{
    [JsonIgnore]
    public ColumnType? Kind => Type switch
    {
        "text" => ColumnType.Text,
        "whole" => ColumnType.Whole,
        "decimal" => ColumnType.Decimal,
        "date" => ColumnType.Date,
        "datetime" => ColumnType.DateTime,
        "yesno" => ColumnType.YesNo,
        _ => null,
    };
}

/// <summary>Many rows of <paramref name="From"/> belong to one of <paramref name="To"/>, for example <c>invoices.customerId</c> to <c>customers.id</c>.</summary>
public sealed record AppRelationship(string From, string To);

/// <param name="Kind"><c>sum</c>, <c>count</c>, <c>distinct</c>, <c>average</c>, <c>min</c>, <c>max</c>, or <c>ratio</c> of two others.</param>
/// <param name="Only">Which rows count, for a sum or a count.</param>
/// <param name="Format"><c>money</c>, <c>number</c> or <c>percent</c>.</param>
public sealed record AppMeasure(string Id, string Name, string? Description, string Kind, string? Table, string? Column, AppOnly? Only, string? Of, string? To, string? Format, int? Decimals, string? Currency);

public sealed record AppOnly(string Column, IReadOnlyList<string> Values);

/// <param name="Filters">Columns people choose from above the tiles.</param>
public sealed record AppDashboard(string Id, string Name, string? Description, IReadOnlyList<AppTile> Tiles, IReadOnlyList<string> Filters);

/// <param name="Kind">A <see cref="Dashboards.TileKind"/> in small letters.</param>
/// <param name="Measures">The ids of measures of the app.</param>
/// <param name="Period">For example <c>thisYear</c> along <paramref name="PeriodColumn"/>.</param>
/// <param name="Compare"><c>previousYear</c> or <c>previousPeriod</c>.</param>
/// <param name="Trend">The date a small line under a number runs along.</param>
public sealed record AppTile(string Kind, string? Title, IReadOnlyList<string>? Measures, IReadOnlyList<string>? Lines, IReadOnlyList<AppDimension>? Rows, AppDimension? Split, IReadOnlyList<AppFilter>? Only,
    string? Period, string? PeriodColumn, string? Compare, string? Trend, int? Top, bool? Lying, bool? Stacked, string? Wanted);

/// <param name="Step">For dates: <c>day</c>, <c>week</c>, <c>month</c>, <c>quarter</c> or <c>year</c>.</param>
public sealed record AppDimension(string Column, string? Step = null);

public sealed record AppFilter(string Column, IReadOnlyList<string> Values);

/// <summary>One page of rows.</summary>
/// <param name="Columns">The order of the values in every row.</param>
/// <param name="Rows">Decimals as texts with a point, dates as 2026-12-31, moments as ISO 8601 with their offset.</param>
/// <param name="Gone">Values of <see cref="AppTable.Group"/> of which nothing is left.</param>
/// <param name="Next">Where the next page begins. Null: this was the last one.</param>
/// <param name="State">What to ask with the next time, to get only what has changed.</param>
/// <param name="Total">On the last page: how many rows the table has now.</param>
/// <param name="Full">These are all rows, although only the changes were asked for.</param>
public sealed record AppRowsPage(IReadOnlyList<string>? Columns, IReadOnlyList<IReadOnlyList<JsonElement>>? Rows, IReadOnlyList<JsonElement>? Gone, string? Next, string? State, long? Total, bool Full);
