using MatBi.Core;
using MatBi.Core.Accounts;
using MatBi.Core.Dashboards;
using MatBi.Core.Data;
using MatBi.Core.Model;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace MatBi.Infrastructure.Model;

/// <summary>
/// The tables, relationships, measures and rights of one workspace at one moment, as one person may use them. <see cref="Mine"/> is null for those who see every row.
/// </summary>
internal sealed class ModelSnapshot
{
    public required long Workspace { get; init; }
    public required IReadOnlyDictionary<long, DataTable> Tables { get; init; }
    public required IReadOnlyDictionary<long, DataColumn> Columns { get; init; }
    public required IReadOnlyList<Relationship> Relationships { get; init; }
    public required IReadOnlyDictionary<long, Measure> Measures { get; init; }

    /// <summary>The tables that have rules, whomever they meet.</summary>
    public required IReadOnlySet<long> Restricted { get; init; }

    /// <summary>The columns the rules look at.</summary>
    public required IReadOnlySet<long> RuleColumns { get; init; }

    /// <summary>The rules that meet the person. Null: every row is open, because the person edits the workspace or MatBi itself is calculating.</summary>
    public required IReadOnlyList<RowRule>? Mine { get; init; }

    /// <summary>What there is for somebody who has only one dashboard. Null: everything.</summary>
    public DashboardOffer? Only { get; init; }

    public bool SeesAll => Mine is null;

    /// <summary>The rights on rows in short: the same text, the same rows.</summary>
    public string RightsStamp() => (SeesAll ? "*" : System.Text.Json.JsonSerializer.Serialize(Mine!.OrderBy(x => x.ColumnId).ThenBy(x => x.Id).Select(x => new { x.ColumnId, x.Values }))) + "|" + string.Join(',', Restricted.Order());

    /// <param name="person">Null: MatBi itself, for calculated tables.</param>
    public static Task<ModelSnapshot> LoadAsync(MatBiDbContext db, long workspace, Person? person, WorkspaceLevel level, CancellationToken cancel) => LoadAsync(db, new Reading(workspace, person is null ? WorkspaceLevel.Manage : level, person?.Id), cancel);

    public static async Task<ModelSnapshot> LoadAsync(MatBiDbContext db, Reading reading, CancellationToken cancel)
    {
        var workspace = reading.Workspace;
        var tables = await db.DataTables.AsNoTracking().Include(x => x.Columns).Where(x => x.WorkspaceId == workspace).ToListAsync(cancel);
        var rules = await db.RowRules.AsNoTracking().Where(x => x.DataTable!.WorkspaceId == workspace).ToListAsync(cancel);
        var groups = reading.Account is null ? [] : await db.GroupMembers.Where(x => x.AccountId == reading.Account).Select(x => x.GroupId).ToListAsync(cancel);
        var columns = tables.SelectMany(x => x.Columns).ToDictionary(x => x.Id);
        var opened = (reading.Opened?.Open ?? []).Select(x => new RowRule { ColumnId = x.Column, DataTableId = columns.TryGetValue(x.Column, out var column) ? column.DataTableId : throw new RuleException("Query.Rights"), Values = [.. x.Values] }).ToList();
        return new ModelSnapshot
        {
            Workspace = workspace,
            Tables = tables.ToDictionary(x => x.Id),
            Columns = columns,
            Relationships = await db.Relationships.AsNoTracking().Where(x => x.WorkspaceId == workspace).OrderBy(x => x.Id).ToListAsync(cancel),
            Measures = await db.Measures.AsNoTracking().Where(x => x.WorkspaceId == workspace).ToDictionaryAsync(x => x.Id, cancel),
            Restricted = rules.Concat(opened).Select(x => x.DataTableId).ToHashSet(),
            RuleColumns = rules.Select(x => x.ColumnId).ToHashSet(),
            Mine = reading.Edits ? null : [.. rules.Where(x => x.AccountId is { } account && account == reading.Account || x.GroupId is { } group && groups.Contains(group)), .. opened],
            Only = reading.Only,
        };
    }

    /// <summary>The same model with one more relationship, to look ahead.</summary>
    public ModelSnapshot With(Relationship more) => new()
    {
        Workspace = Workspace, Tables = Tables, Columns = Columns, Relationships = [.. Relationships, more], Measures = Measures, Restricted = Restricted, RuleColumns = RuleColumns, Mine = Mine, Only = Only,
    };

    /// <summary>The same model with measures nobody has saved yet.</summary>
    public ModelSnapshot With(IEnumerable<Measure> more) => new()
    {
        Workspace = Workspace, Tables = Tables, Columns = Columns, Relationships = Relationships, Measures = Measures.Values.Concat(more).ToDictionary(x => x.Id), Restricted = Restricted, RuleColumns = RuleColumns, Mine = Mine, Only = Only,
    };

    public DataTable TableOf(DataColumn column) => Tables[column.DataTableId];

    /// <summary>Whether the person may know of the table. A calculated table made of rows with rights stays closed until somebody who manages the workspace releases it.</summary>
    public bool IsOpen(DataTable table) => SeesAll || table.Kind != TableKind.Calculated || RestrictedSources(table).All(table.ReleasedFor.Contains);

    /// <summary>A column of a calculated table is as hidden as the column it was made of.</summary>
    public bool IsHidden(DataColumn column) => column.Hidden
        || TableOf(column).Kind == TableKind.Calculated && CalculatedColumns.Source(column.SourceName) is { } source && Columns.TryGetValue(source, out var from) && from.DataTableId != column.DataTableId && IsHidden(from);

    /// <summary>Whether the person may use the column.</summary>
    public bool IsOpen(DataColumn column) => Only?.Columns.Contains(column.Id) != false && IsOpen(TableOf(column)) && !IsHidden(column);

    /// <summary>What a table is called, for those who may know of more than one dashboard.</summary>
    public string NameOf(DataTable table) => Only is null ? table.Name : "";

    public bool IsOpen(Measure measure) => Only?.Measures.Contains(measure.Id) != false && TablesOf(measure).All(x => Tables.TryGetValue(x, out var table) && IsOpen(table));

    /// <summary>The tables whose rows a measure puts together.</summary>
    public IReadOnlySet<long> TablesOf(Measure measure)
    {
        var (tables, seen) = (new HashSet<long>(), new HashSet<long>());
        Visit(measure);
        return tables;

        void Visit(Measure current)
        {
            if (!seen.Add(current.Id))
            {
                return;
            }

            if (current.ColumnId is { } own && Columns.TryGetValue(own, out var of))
            {
                tables.Add(of.DataTableId);
            }
            else if (current is { Kind: not MeasureKind.Formula and not MeasureKind.Ratio, DataTableId: { } table })
            {
                tables.Add(table);
            }

            foreach (var (isColumn, id) in Formula.References(current.Formula))
            {
                if (isColumn && Columns.TryGetValue(id, out var column))
                {
                    tables.Add(column.DataTableId);
                }
                else if (!isColumn && Measures.TryGetValue(id, out var inner))
                {
                    Visit(inner);
                }
            }

            foreach (var part in (long?[])[current.NumeratorId, current.DenominatorId])
            {
                if (part is { } id && Measures.TryGetValue(id, out var inner))
                {
                    Visit(inner);
                }
            }
        }
    }

    public IReadOnlySet<long> TablesOf(DataQuery query) => query.Dimensions.Select(x => x.Column).Concat(query.Filters.Select(x => x.Column)).Concat(query.Period is { } period ? [period.Column] : [])
        .Where(Columns.ContainsKey).Select(x => Columns[x].DataTableId)
        .Concat(query.Measures.Where(Measures.ContainsKey).SelectMany(x => TablesOf(Measures[x]))).ToHashSet();

    /// <summary>Every table a query reads, also those that only lie on the way.</summary>
    public IReadOnlySet<long> TablesRead(DataQuery query)
    {
        var ends = TablesOf(query);
        return ends.Concat(ends.SelectMany(x => ends.SelectMany(y => Paths(x, y))).SelectMany(x => x).Select(x => x.ToTableId)).ToHashSet();
    }

    /// <summary>What uses a column: the name of the first measure, column, table or person. Null: nothing.</summary>
    public string? UserOf(DataColumn column) =>
        Relationships.Where(x => x.FromColumnId == column.Id || x.ToColumnId == column.Id).Select(x => $"{Tables[x.FromTableId].Name} → {Tables[x.ToTableId].Name}").FirstOrDefault()
        ?? (RuleColumns.Contains(column.Id) ? TableOf(column).Name : null)
        ?? Measures.Values.FirstOrDefault(x => x.ColumnId == column.Id || Formula.References(x.Formula).Contains((true, column.Id)))?.Name
        ?? Columns.Values.FirstOrDefault(x => Formula.References(x.Formula).Contains((true, column.Id)))?.Name
        ?? Tables.Values.FirstOrDefault(x => x.Query is { } query && (query.Dimensions.Any(y => y.Column == column.Id) || query.Filters.Any(y => y.Column == column.Id) || query.Period?.Column == column.Id))?.Name;

    public string? UserOf(Measure measure) =>
        Measures.Values.FirstOrDefault(x => x.NumeratorId == measure.Id || x.DenominatorId == measure.Id || Formula.References(x.Formula).Contains((false, measure.Id)))?.Name
        ?? Tables.Values.FirstOrDefault(x => x.Query?.Measures.Contains(measure.Id) == true)?.Name;

    /// <summary>What uses a table from outside.</summary>
    public string? UserOf(DataTable table) =>
        Measures.Values.FirstOrDefault(x => x.DataTableId == table.Id || TablesOf(x).Contains(table.Id))?.Name
        ?? Tables.Values.FirstOrDefault(x => x.Id != table.Id && x.Query is { } query && TablesOf(query).Contains(table.Id))?.Name;

    /// <summary>The tables with rules that reach this one. A calendar holds no secrets and passes nothing on.</summary>
    public IReadOnlySet<long> RulesReaching(long table)
    {
        var (seen, next) = (new HashSet<long> { table }, new Queue<long>([table]));
        while (next.TryDequeue(out var current))
        {
            if (Tables[current].Kind == TableKind.Calendar)
            {
                continue;
            }

            foreach (var edge in Relationships.Where(x => x.FromTableId == current || x.ToTableId == current))
            {
                var other = edge.FromTableId == current ? edge.ToTableId : edge.FromTableId;
                if (seen.Add(other))
                {
                    next.Enqueue(other);
                }
            }
        }

        return seen.Where(Restricted.Contains).ToHashSet();
    }

    /// <summary>The tables with rights on rows a calculated table is made of, also over other calculated tables.</summary>
    public IReadOnlySet<long> RestrictedSources(DataTable table)
    {
        var (found, seen) = (new HashSet<long>(), new HashSet<long>());
        Visit(table);
        return found;

        void Visit(DataTable current)
        {
            if (current.Query is null || !seen.Add(current.Id))
            {
                return;
            }

            foreach (var source in TablesOf(current.Query))
            {
                found.UnionWith(RulesReaching(source));
                Visit(Tables[source]);
            }
        }
    }

    /// <summary>Whether everything that leads over a relationship between two tables still has exactly one way.</summary>
    public bool OneWay(long from, long to)
    {
        var targets = Tables.Keys.Where(x => Paths(to, x).Count > 0).ToList();
        return Tables.Keys.Where(x => Paths(x, from).Count > 0).All(x => targets.TrueForAll(y => Paths(x, y).Count == 1));
    }

    /// <summary>All ways from many rows to one, from a table to another. More than one means that nobody can say which is meant.</summary>
    public IReadOnlyList<IReadOnlyList<Relationship>> Paths(long from, long to)
    {
        var found = new List<IReadOnlyList<Relationship>>();
        Walk(from, [], [from]);
        return found;

        void Walk(long at, List<Relationship> way, HashSet<long> seen)
        {
            if (at == to)
            {
                found.Add([.. way]);
                return;
            }

            foreach (var edge in Relationships.Where(x => x.FromTableId == at && !seen.Contains(x.ToTableId)))
            {
                if (found.Count > 1)
                {
                    return;
                }

                way.Add(edge);
                seen.Add(edge.ToTableId);
                Walk(edge.ToTableId, way, seen);
                seen.Remove(edge.ToTableId);
                way.RemoveAt(way.Count - 1);
            }
        }
    }

    /// <summary>Why a relationship cannot be used right now.</summary>
    public string? Problem(Relationship edge) => edge.Problem ?? (Fits(Columns[edge.FromColumnId], Columns[edge.ToColumnId]) ? null : "Join.KeyTypes");

    /// <summary>Keys fit when both are of the same type; whole and decimal numbers can be compared.</summary>
    public static bool Fits(DataColumn from, DataColumn to) => from.Formula is null && to.Formula is null
        && (from.Type == to.Type || from.Type is ColumnType.Whole or ColumnType.Decimal && to.Type is ColumnType.Whole or ColumnType.Decimal);
}

/// <summary>How the columns of a calculated table are named after what they are made of.</summary>
internal static class CalculatedColumns
{
    public static string Dimension(QueryDimension dimension) => FormattableString.Invariant($"d{dimension.Column}:{(int)dimension.Grain}");

    public static string Measure(long id) => FormattableString.Invariant($"m{id}");

    public static string Compared(long id) => FormattableString.Invariant($"v{id}");

    /// <summary>The column a dimension was made of.</summary>
    public static long? Source(string name) => name.StartsWith('d') && name.IndexOf(':', StringComparison.Ordinal) is > 1 and var end && long.TryParse(name.AsSpan(1, end - 1), out var id) ? id : null;
}
