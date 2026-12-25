using System.Globalization;
using MatBi.Core;
using MatBi.Core.Data;
using MatBi.Core.Enums;
using MatBi.Core.Model;
using MatBi.Infrastructure.Loading;
using Npgsql;

namespace MatBi.Infrastructure.Model;

/// <param name="Measures">The type of the value of each measure.</param>
/// <param name="Compared">Whether the values of the other period follow, one for each measure.</param>
internal sealed record BuiltQuery(string Sql, Arguments Arguments, IReadOnlyList<ColumnType> Dimensions, IReadOnlyList<ColumnType> Measures, bool Compared, DateOnly? From, DateOnly? To);

/// <summary>
/// Makes one statement out of a query. Each table with rows to put together ("fact") is read on its own and only then laid side by side, so that no row counts twice. The other period is
/// read the same way with the days moved forward, so that both fall on the same step. Every reading of a table carries the rights on its rows.
/// </summary>
internal sealed class QueryBuilder(ModelSnapshot model, DataQuery query, DateOnly today)
{
    public const int MostSteps = 5000;

    /// <summary>The first dimension with a grain. Its steps are never skipped.</summary>
    private readonly int _axis = query.Dimensions.ToList().FindIndex(x => x.Grain != TimeGranularity.None);
    private Arguments _arguments = new();
    private readonly List<Atom> _atoms = [];

    /// <summary>Each formula is read once, so that the same part of it is found again.</summary>
    private readonly Dictionary<long, FormulaNode> _trees = [];
    private DateOnly? _from;
    private DateOnly? _to;
    private DateOnly[]? _steps;

    /// <summary>Something that is put together from the rows of one table.</summary>
    private sealed record Atom(long Table, MeasureKind Kind, FormulaNode? Inner, long? Column, ColumnType Type);

    private enum Variant
    {
        Now,
        Before,
        SoFar,
    }

    private ModelSnapshot Source => model;

    private DataQuery Asked => query;

    private TimeGranularity AxisGrain => _axis < 0 ? TimeGranularity.None : query.Dimensions[_axis].Grain;

    /// <summary>The column whose days are compared.</summary>
    private long? TimeColumn => query.Period?.Column ?? (_axis < 0 ? null : query.Dimensions[_axis].Column);

    /// <param name="ask">Runs a small statement first: from when to when there are rows at all.</param>
    /// <param name="limit">Null: all lines.</param>
    public async Task<BuiltQuery> BuildAsync(Func<string, Arguments, Task<(DateOnly? First, DateOnly? Last)>> ask, int? limit)
    {
        var dimensions = query.Dimensions.Select(TypeOf).ToList();
        var (results, sql) = Measures();
        var facts = _atoms.Select(x => x.Table).Distinct().ToList();
        if (facts.Count == 0)
        {
            facts = [Home()];
        }

        if (query.Period is { } period)
        {
            (_from, _to) = PeriodRules.Days(period, today);
            if (_from > _to)
            {
                throw new RuleException("Query.PeriodOrder", "Period");
            }
        }

        if (query.Compare != Compare.None)
        {
            if (TimeColumn is null || _atoms.Count == 0)
            {
                throw new RuleException("Query.NeedsPeriod", "Compare");
            }

            if (query.Period is not null && _axis >= 0 && query.Dimensions[_axis].Column != query.Period.Column)
            {
                throw new RuleException("Query.OneCalendar", "Compare");
            }
        }

        if (_axis >= 0 && _atoms.Count > 0)
        {
            await StepsAsync(facts, ask);
        }

        _arguments = new Arguments();
        (results, sql) = Measures();
        var (atoms, compared) = (_atoms.Count, query.Compare != Compare.None);
        var (keys, plain) = (Enumerable.Range(0, dimensions.Count).Select(x => $"d{x}").ToList(), new List<string>());
        foreach (var fact in facts)
        {
            plain.Add(Read(fact, Variant.Now, dimensions));
            if (compared)
            {
                plain.Add(Read(fact, query.Compare == Compare.YearToDate ? Variant.SoFar : Variant.Before, dimensions));
            }
        }

        var columns = Enumerable.Range(0, atoms).Select(x => $"a{x}").Concat(compared ? Enumerable.Range(0, atoms).Select(x => $"b{x}") : []).ToList();
        var text = $"with u as (\n{string.Join("\nunion all\n", plain)}\n), g as (select {List([.. keys, .. columns.Select(x => $"max({x}) as {x}")])} from u{(keys.Count > 0 ? " group by " + string.Join(", ", keys) : "")})";
        var source = "g";
        if (_steps is not null)
        {
            text += ", r as (" + Fill(keys, columns) + ")";
            source = "r";
        }

        var values = sql.Select(x => x("a")).Concat(compared ? sql.Select(x => x("b")) : []).ToList();
        text += $"\nselect {List([.. keys, .. values.Select((x, i) => $"{x} as v{i}")])} from {source}{Order(keys, values.Count)}{(limit is { } most ? FormattableString.Invariant($" limit {most} offset {query.Offset}") : "")}";
        return new BuiltQuery(text, _arguments, dimensions, results, compared, _from, _to);
    }

    /// <summary>Checks the measures without reading anything.</summary>
    public IReadOnlyList<ColumnType> Types() => Measures().Types;

    /// <summary>The tables whose rows are put together, in the order of the measures.</summary>
    public IReadOnlyList<long> Facts()
    {
        Measures();
        return _atoms.Count > 0 ? [.. _atoms.Select(x => x.Table).Distinct()] : [Home()];
    }

    /// <summary>The rows of a table that meet the period, the filters and the rights of the query, with how many there are in the first place of each line.</summary>
    public (string Sql, Arguments Arguments, IReadOnlyList<ColumnType> Types) Behind(long fact, IReadOnlyList<long> columns, int take, int skip)
    {
        (_from, _to) = query.Period is { } period ? PeriodRules.Days(period, today) : (null, null);
        _arguments = new Arguments();
        var read = new Reading(this, fact);
        var pieces = columns.Select(x => model.Columns[x].Formula is not null && read.Column(x) is { IsNumber: true } number ? number with { Sql = $"trim_scale(round({number.Sql}, 10))" } : read.Column(x)).ToList();
        var order = query.Period is { } sorted ? $"{read.Day(sorted.Column)} desc nulls last, " : "";
        var from = read.From(Conditions(read, Variant.Now));
        return (FormattableString.Invariant($"select {List([.. pieces.Select(x => x.Sql).Prepend("count(*) over ()")])} from {from} order by {order}f.ctid limit {take} offset {skip}"), _arguments, [.. pieces.Select(x => x.Type)]);
    }

    private static string List(IReadOnlyList<string> parts) => parts.Count == 0 ? "1" : string.Join(", ", parts);

    /// <summary>The measures as expressions over what is put together (<c>a0</c>, <c>b0</c>).</summary>
    private (List<ColumnType> Types, List<Func<string, string>> Sql) Measures()
    {
        var (types, sql) = (new List<ColumnType>(), new List<Func<string, string>>());
        foreach (var id in query.Measures)
        {
            var measure = model.Measures[id];
            var type = Write(measure, "a", []).Type;
            types.Add(type is ColumnType.Whole ? ColumnType.Decimal : type is ColumnType.Decimal or ColumnType.Date or ColumnType.DateTime ? type : throw new RuleException("Formula.NeedsNumber", "Formula"));
            sql.Add(side => Write(measure, side, []) is var value && value.IsNumber ? $"trim_scale(round({value.Sql}, 10))" : value.Sql);
        }

        return (types, sql);
    }

    private Piece Write(Measure measure, string side, HashSet<long> open)
    {
        if (!open.Add(measure.Id))
        {
            throw new RuleException("Formula.Circle", "Formula", measure.Name);
        }

        var result = measure.Kind switch
        {
            MeasureKind.Formula => FormulaSql.Result(_trees.TryGetValue(measure.Id, out var tree) ? tree : _trees[measure.Id] = Formula.Open(measure.Formula!, true), id => Write(Find(id), side, open), x => At(new Atom(TableOf(x, measure), x.Kind, x.Inner, null, default), side), _arguments, model),
            MeasureKind.Ratio => FormulaSql.Result(new BinaryNode("/", new MeasureNode(measure.NumeratorId ?? 0), new MeasureNode(measure.DenominatorId ?? 0)), id => Write(Find(id), side, open), _ => throw new InvalidOperationException(), _arguments, model),
            _ => At(new Atom(measure.ColumnId is { } column ? model.Columns[column].DataTableId : measure.DataTableId ?? throw new RuleException("Formula.Gone", "Formula"), measure.Kind, null, measure.ColumnId, default), side),
        };
        open.Remove(measure.Id);
        return result;

        Measure Find(long id) => model.Measures.GetValueOrDefault(id) ?? throw new RuleException("Formula.Gone", "Formula");
    }

    private Piece At(Atom atom, string side)
    {
        var at = _atoms.FindIndex(x => x.Table == atom.Table && x.Kind == atom.Kind && x.Column == atom.Column && Equals(x.Inner, atom.Inner));
        if (at < 0)
        {
            at = _atoms.Count;
            _atoms.Add(atom with { Type = Value(atom, "f", new FormulaSql(model, new Arguments())).Type });
        }

        return new Piece($"{side}{at}", _atoms[at].Type);
    }

    private long TableOf(AggregateNode aggregate, Measure measure)
    {
        var tables = Columns(aggregate.Inner).Select(x => model.Columns.TryGetValue(x, out var column) ? column.DataTableId : throw new RuleException("Formula.Gone", "Formula")).Distinct().ToList();
        return tables.Count switch
        {
            1 => tables[0],
            0 => measure.DataTableId ?? throw new RuleException("Formula.NoColumn", "Formula"),
            _ => throw new RuleException("Formula.TwoTables", "Formula", model.Tables[tables[0]].Name, model.Tables[tables[1]].Name),
        };
    }

    private static IEnumerable<long> Columns(FormulaNode node) => node switch
    {
        ColumnNode x => [x.Id],
        MinusNode x => Columns(x.Inner),
        NotNode x => Columns(x.Inner),
        BinaryNode x => Columns(x.Left).Concat(Columns(x.Right)),
        CallNode x => x.Arguments.SelectMany(Columns),
        AggregateNode x => Columns(x.Inner),
        _ => [],
    };

    private Piece Value(Atom atom, string alias, FormulaSql formulas)
    {
        if (atom.Column is null && atom.Inner is null)
        {
            return new Piece("count(*)::numeric", ColumnType.Decimal);
        }

        var inner = atom.Column is { } column ? formulas.Column(model.Columns[column], alias) : formulas.Row(atom.Inner!, atom.Table, alias);
        return new Piece(FormulaSql.Aggregate(atom.Kind, inner), FormulaSql.TypeOf(atom.Kind, inner));
    }

    /// <summary>Without measures: the table from which all dimensions are reached.</summary>
    private long Home()
    {
        var tables = query.Dimensions.Select(x => model.Columns[x.Column].DataTableId).Distinct().ToList();
        if (tables.Count == 0)
        {
            throw new RuleException("Query.Empty");
        }

        var home = tables.Where(x => tables.TrueForAll(y => model.Paths(x, y).Count == 1)).ToList();
        return home.Count == 1 ? home[0] : throw new RuleException("Query.NeedsMeasure");
    }

    /// <summary>Which steps the time axis has: the period, or from the first to the last row the person may see.</summary>
    private async Task StepsAsync(List<long> facts, Func<string, Arguments, Task<(DateOnly? First, DateOnly? Last)>> ask)
    {
        var (first, last) = (_from, _to);
        if (first is null || last is null || last > today)
        {
            _arguments = new Arguments();
            var parts = facts.Select(x =>
            {
                var read = new Reading(this, x);
                var day = read.Day(query.Dimensions[_axis].Column);
                return $"select min({day}) as a, max({day}) as b from {read.From(Conditions(read, Variant.Now))}";
            }).ToList();
            var (least, most) = await ask($"select min(a), max(b) from ({string.Join(" union all ", parts)}) x", _arguments);
            first ??= least;
            // a running month goes to today, further only when there are rows
            last = last is null ? most : most > today ? most : today;
            if (first is null || last is null)
            {
                return;
            }

            last = last < first ? first : last;
        }

        var steps = new List<DateOnly>();
        for (var step = PeriodRules.Start(first.Value, AxisGrain); step <= last; step = PeriodRules.Next(step, AxisGrain))
        {
            steps.Add(step);
            if (steps.Count > MostSteps)
            {
                throw new RuleException("Query.TooManySteps", "Period");
            }
        }

        _steps = [.. steps];
    }

    private string Read(long fact, Variant variant, List<ColumnType> types)
    {
        var read = new Reading(this, fact);
        var keys = query.Dimensions.Select((x, i) => $"{read.Dimension(x, variant).Sql} as d{i}").ToList();
        var atoms = _atoms.Select((x, i) => (x, i)).ToList();
        var values = atoms.Select(x => (Sql: x.x.Table == fact && variant == Variant.Now ? Value(x.x, "f", read.Formulas).Sql : "null", x.x, x.i))
            .Select(x => $"{x.Sql}::{TableStore.SqlType(x.x.Type)} as a{x.i}").ToList();
        if (query.Compare != Compare.None)
        {
            values.AddRange(atoms.Select(x => $"{(x.x.Table == fact && variant != Variant.Now ? Value(x.x, "f", read.Formulas).Sql : "null")}::{TableStore.SqlType(x.x.Type)} as b{x.i}"));
        }

        var conditions = Conditions(read, variant);
        return $"select {List([.. keys, .. values])} from {read.From(conditions)}{(types.Count > 0 ? " group by " + string.Join(", ", Enumerable.Range(1, types.Count)) : "")}";
    }

    /// <summary>What the rows have to meet: period, filters and rights.</summary>
    private List<string> Conditions(Reading read, Variant variant)
    {
        var conditions = new List<string>();
        if (query.Period is not null || variant != Variant.Now || query.Compare != Compare.None)
        {
            if (TimeColumn is { } time)
            {
                var day = read.Day(time);
                if (variant == Variant.SoFar)
                {
                    if (_axis < 0)
                    {
                        var end = _to is { } to && to < today ? to : today;
                        conditions.Add($"{day} between {Date(new DateOnly(end.Year, 1, 1))} and {Date(end)}");
                    }
                    else
                    {
                        read.Steps = _arguments.Add(_steps ?? [], "date[]");
                        var next = $"(s.d + interval '{AxisGrain switch { TimeGranularity.Day => "1 day", TimeGranularity.Week => "7 days", TimeGranularity.Month => "1 month", TimeGranularity.Quarter => "3 months", _ => "1 year" }}')";
                        conditions.Add($"{day} >= date_trunc('year', s.d) and {day} < least({next}, date_trunc('year', s.d) + interval '1 year')");
                        if (_to is { } to)
                        {
                            conditions.Add($"{day} <= {Date(to)}");
                        }
                    }
                }
                else
                {
                    var (from, to) = (_from, _to);
                    if (query.Compare is Compare.PreviousPeriod or Compare.PreviousYear && _steps is { Length: > 0 } steps && to is null)
                    {
                        to = PeriodRules.Next(steps[^1], AxisGrain).AddDays(-1);
                    }

                    if (query.Compare is Compare.PreviousPeriod or Compare.PreviousYear && (from is null || from <= today) && (to is null || to > today))
                    {
                        to = today; // a running period is compared with the same days of the earlier one
                    }

                    var moved = read.Moved(time, variant);
                    if (from is { } first)
                    {
                        conditions.Add($"{moved} >= {Date(first)}");
                    }

                    if (to is { } last)
                    {
                        conditions.Add($"{moved} <= {Date(last)}");
                    }

                    if (variant == Variant.Before && AxisGrain == TimeGranularity.Day && Back() is { Months: > 0 } back)
                    {
                        conditions.Add($"({moved} - {Interval(back)})::date = {day}"); // the 29th of February has no day beside it
                    }
                }
            }
        }

        conditions.AddRange(query.Filters.Select(x => Filter(x, read.Column(x.Column))));
        if (new RowRights(model, read.Formulas, _arguments).Condition(model.Tables[read.Fact], "f") is { } rights)
        {
            conditions.Add(rights);
        }

        return conditions;
    }

    private Shift Back() => PeriodRules.Back(query.Compare, _from, _to, AxisGrain);

    private static string Interval(Shift shift) => FormattableString.Invariant($"make_interval(months => {shift.Months}, days => {shift.Days})");

    private string Date(DateOnly day) => _arguments.Add(day, "date");

    private string Filter(QueryFilter filter, Piece column)
    {
        var sql = column.Sql;
        switch (filter.Kind)
        {
            case FilterKind.Empty: return $"({sql} is null)";
            case FilterKind.Filled: return $"({sql} is not null)";
            case FilterKind.In or FilterKind.NotIn:
                var (empty, values) = (filter.Values.Any(x => x.Length == 0), QueryValues.Read(filter.Values.Where(x => x.Length > 0), column.Type)!);
                var any = $"coalesce({sql} = any({_arguments.Add(values, QueryValues.ArrayType(column.Type))}), {(empty ? "true" : "false")})";
                return filter.Kind == FilterKind.In ? any : $"(not {any})";
            case FilterKind.AtLeast or FilterKind.AtMost when (column.IsNumber || column.IsDay) && filter.Values.Count == 1:
                var one = QueryValues.Read(filter.Values, column.Type)!;
                var day = column.Type == ColumnType.DateTime && filter.Values[0].Length == 10 ? "::date" : ""; // "at most the 5th" includes the whole day
                return $"({sql}{day} {(filter.Kind == FilterKind.AtLeast ? ">=" : "<=")} ({_arguments.Add(one, QueryValues.ArrayType(column.Type))})[1])";
            case FilterKind.Contains when column.Type == ColumnType.Text && filter.Values is [{ Length: > 0 } part]:
                return $"(strpos(lower({sql}), lower({_arguments.Add(part, "text")})) > 0)";
            default: throw new RuleException("Query.Filter", "Filters");
        }
    }

    private ColumnType TypeOf(QueryDimension dimension)
    {
        var column = new FormulaSql(model, new Arguments()).Column(model.Columns[dimension.Column], "f");
        return dimension.Grain == TimeGranularity.None ? column.Type : column.IsDay && Enum.IsDefined(dimension.Grain) ? ColumnType.Date : throw new RuleException("Query.Grain", "Dimensions");
    }

    /// <summary>Lays the lines on the steps of the time axis, so that a month without rows is there and empty.</summary>
    private string Fill(List<string> keys, List<string> columns)
    {
        var axis = keys[_axis];
        var others = keys.Where(x => x != axis).ToList();
        var steps = _arguments.Add(_steps!, "date[]");
        var laid = keys.Select(x => x == axis ? $"s.d as {x}" : $"o.{x}").Concat(columns.Select(x => $"g.{x}"));
        return $"select {string.Join(", ", laid)} from unnest({steps}) s(d){(others.Count > 0 ? $" cross join (select distinct {string.Join(", ", others)} from g) o" : "")}"
            + $" left join g on g.{axis} = s.d{string.Concat(others.Select(x => $" and g.{x} is not distinct from o.{x}"))}"
            + $" union all select {string.Join(", ", keys.Concat(columns))} from g where {axis} is null or {axis} <> all({steps})";
    }

    private string Order(List<string> keys, int values)
    {
        var parts = new List<string>();
        if (query.Sort is { } sort)
        {
            parts.Add(sort.Column >= 0 && sort.Column < keys.Count + values ? $"{sort.Column + 1} {(sort.Descending ? "desc" : "asc")} nulls last" : throw new RuleException("Query.Unknown", "Sort"));
        }
        else if (_axis >= 0)
        {
            parts.Add($"{_axis + 1} asc nulls last");
        }
        else if (values > 0)
        {
            parts.Add($"{keys.Count + 1} desc nulls last");
        }

        parts.AddRange(keys.Select((_, i) => $"{i + 1} asc nulls last"));
        return parts.Count == 0 || keys.Count == 0 ? "" : " order by " + string.Join(", ", parts);
    }

    /// <summary>One table with the tables its rows belong to.</summary>
    private sealed class Reading(QueryBuilder builder, long fact)
    {
        private readonly List<string> _joins = [];
        private readonly Dictionary<long, string> _aliases = new() { [fact] = "f" };

        public FormulaSql Formulas { get; } = new(builder.Source, builder._arguments);

        public long Fact => fact;

        /// <summary>The steps of the time axis, when each of them reads the rows since the first of January.</summary>
        public string? Steps { get; set; }

        private ModelSnapshot Model => builder.Source;

        public string From(List<string> conditions)
        {
            var table = Model.Tables[fact];
            return TableStore.Table(table.Physical ?? throw new RuleException("Query.NotLoaded", null, table.Name)) + " f" + string.Concat(_joins) + (Steps is null ? "" : $" cross join unnest({Steps}) s(d)")
                + (conditions.Count > 0 ? " where " + string.Join(" and ", conditions) : "");
        }

        public Piece Column(long id)
        {
            var column = Model.Columns[id];
            return Formulas.Column(column, Alias(column.DataTableId));
        }

        public string Day(long id) => Column(id) is { IsDay: true } column ? $"({column.Sql})::date" : throw new RuleException("Query.PeriodColumn", "Period");

        /// <summary>The day it stands beside in the period that is asked for.</summary>
        public string Moved(long id, Variant variant) => variant == Variant.Before ? $"({Day(id)} + {Interval(builder.Back())})::date" : Day(id);

        public Piece Dimension(QueryDimension dimension, Variant variant)
        {
            var time = dimension.Column == builder.TimeColumn && builder.Asked.Compare != Compare.None;
            if (dimension.Grain == TimeGranularity.None)
            {
                var plain = Column(dimension.Column);
                return time && variant == Variant.Before && plain.IsDay ? plain with { Sql = $"({plain.Sql} + {Interval(builder.Back())})::{TableStore.SqlType(plain.Type)}" }
                    : time && variant == Variant.SoFar ? throw new RuleException("Query.OneCalendar", "Compare") : plain;
            }

            var day = time && variant == Variant.SoFar ? "s.d" : time ? Moved(dimension.Column, variant) : Day(dimension.Column);
            return new Piece(dimension.Grain == TimeGranularity.Day ? $"({day})::date" : $"date_trunc('{dimension.Grain switch
            {
                TimeGranularity.Week => "week",
                TimeGranularity.Month => "month",
                TimeGranularity.Quarter => "quarter",
                TimeGranularity.Year => "year",
                _ => throw new RuleException("Query.Grain", "Dimensions"),
            }}', {day})::date", ColumnType.Date);
        }

        private string Alias(long table)
        {
            if (_aliases.TryGetValue(table, out var alias))
            {
                return alias;
            }

            var paths = Model.Paths(fact, table);
            if (paths.Count != 1)
            {
                throw new RuleException(paths.Count == 0 ? "Query.NoPath" : "Query.TwoPaths", "Dimensions", Model.Tables[fact].Name, Model.Tables[table].Name);
            }

            foreach (var edge in paths[0].Where(x => !_aliases.ContainsKey(x.ToTableId)))
            {
                var (from, to) = (Model.Tables[edge.FromTableId], Model.Tables[edge.ToTableId]);
                if (Model.Problem(edge) is { } problem)
                {
                    throw new RuleException(problem == "Join.KeyTwice" ? "Query.KeyTwice" : "Query.Broken", null, from.Name, to.Name);
                }

                var next = $"j{_aliases.Count}";
                _joins.Add($" left join {TableStore.Table(to.Physical ?? throw new RuleException("Query.NotLoaded", null, to.Name))} {next}"
                    + $" on {next}.{TableStore.Column(Model.Columns[edge.ToColumnId].Number)} = {_aliases[from.Id]}.{TableStore.Column(Model.Columns[edge.FromColumnId].Number)}");
                _aliases[to.Id] = next;
            }

            return _aliases[table];
        }
    }
}
