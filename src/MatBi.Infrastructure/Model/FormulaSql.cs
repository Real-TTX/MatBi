using System.Globalization;
using MatBi.Core;
using MatBi.Core.Data;
using MatBi.Core.Enums;
using MatBi.Core.Model;
using MatBi.Infrastructure.Loading;
using Npgsql;

namespace MatBi.Infrastructure.Model;

/// <summary>The values of one statement. What a person typed only ever gets here, never into the text of the statement.</summary>
internal sealed class Arguments
{
    public List<NpgsqlParameter> All { get; } = [];

    /// <param name="type">The type in PostgreSQL.</param>
    public string Add(object value, string type)
    {
        All.Add(new NpgsqlParameter { Value = value });
        return $"${All.Count.ToString(CultureInfo.InvariantCulture)}::{type}";
    }

    public NpgsqlCommand Command(string sql, NpgsqlConnection connection, NpgsqlTransaction? transaction)
    {
        var command = new NpgsqlCommand(sql, connection, transaction) { CommandTimeout = 660 };
        command.Parameters.AddRange(All.ToArray());
        return command;
    }
}

/// <summary>A piece of a statement and what it yields.</summary>
internal readonly record struct Piece(string Sql, ColumnType Type)
{
    public bool IsNumber => Type is ColumnType.Whole or ColumnType.Decimal;

    public bool IsDay => Type is ColumnType.Date or ColumnType.DateTime;
}

/// <summary>Turns formulas into SQL. Names of columns come from the model (<c>c3</c>), texts become values, functions are the ones written here.</summary>
internal sealed class FormulaSql(ModelSnapshot model, Arguments arguments)
{
    /// <summary>So that brackets inside brackets do not grow without an end.</summary>
    private const int Longest = 60_000;
    private readonly HashSet<long> _open = [];

    /// <summary>The value of a column in the row <paramref name="alias"/>, calculated if it has a formula.</summary>
    public Piece Column(DataColumn column, string alias)
    {
        if (column.Formula is null)
        {
            return new Piece($"{alias}.{TableStore.Column(column.Number)}", column.Type);
        }

        if (!_open.Add(column.Id))
        {
            throw Wrong("Formula.Circle", column.Name);
        }

        try
        {
            return Row(Formula.Open(column.Formula, false), column.DataTableId, alias);
        }
        finally
        {
            _open.Remove(column.Id);
        }
    }

    /// <summary>A formula for one row of a table.</summary>
    public Piece Row(FormulaNode node, long table, string alias) => Write(node, id => model.Columns.TryGetValue(id, out var column) && column.DataTableId == table
        ? Column(column, alias) : throw Wrong("Formula.Gone"), _ => throw Wrong("Formula.Gone"), null);

    /// <summary>A formula over the results of a query.</summary>
    /// <param name="aggregate">Calculates what stands inside sum(…) and the like.</param>
    public static Piece Result(FormulaNode node, Func<long, Piece> measure, Func<AggregateNode, Piece> aggregate, Arguments arguments, ModelSnapshot model) =>
        new FormulaSql(model, arguments).Write(node, _ => throw Wrong("Formula.Gone"), measure, aggregate);

    public static string Aggregate(MeasureKind kind, Piece inner) => kind switch
    {
        MeasureKind.Sum => $"sum({Number(inner)})",
        MeasureKind.Average => $"avg({Number(inner)})",
        MeasureKind.Count => $"count({inner.Sql})::numeric",
        MeasureKind.DistinctCount => $"count(distinct {inner.Sql})::numeric",
        MeasureKind.Minimum => $"min({Ordered(inner)})",
        MeasureKind.Maximum => $"max({Ordered(inner)})",
        _ => throw new InvalidOperationException(),
    };

    public static ColumnType TypeOf(MeasureKind kind, Piece inner) => kind is MeasureKind.Minimum or MeasureKind.Maximum && inner.IsDay ? inner.Type : ColumnType.Decimal;

    private Piece Write(FormulaNode node, Func<long, Piece> column, Func<long, Piece> measure, Func<AggregateNode, Piece>? aggregate)
    {
        var result = node switch
        {
            NumberNode x => new Piece(x.Value.ToString(CultureInfo.InvariantCulture) + "::numeric", ColumnType.Decimal),
            TextNode x => new Piece(arguments.Add(x.Value, "text"), ColumnType.Text),
            YesNoNode x => new Piece(x.Value ? "true" : "false", ColumnType.YesNo),
            ColumnNode x => column(x.Id),
            MeasureNode x => measure(x.Id),
            AggregateNode x => aggregate?.Invoke(x) ?? throw Wrong("Formula.OnlyMeasure", "sum"),
            MinusNode x => new Piece($"(- {Number(Inner(x.Inner))})", ColumnType.Decimal),
            NotNode x => new Piece($"(not {YesNo(Inner(x.Inner))})", ColumnType.YesNo),
            BinaryNode { Operator: "+" or "-" } x => Sum(x),
            BinaryNode { Operator: "*" } x => new Piece($"({Number(Inner(x.Left))} * {Number(Inner(x.Right))})", ColumnType.Decimal),
            BinaryNode { Operator: "/" } x => new Piece($"({Number(Inner(x.Left))} / nullif({Number(Inner(x.Right))}, 0))", ColumnType.Decimal),
            BinaryNode { Operator: "&" } x => new Piece($"(coalesce({Text(Inner(x.Left))}, '') || coalesce({Text(Inner(x.Right))}, ''))", ColumnType.Text),
            BinaryNode { Operator: "and" or "or" } x => new Piece($"({YesNo(Inner(x.Left))} {x.Operator} {YesNo(Inner(x.Right))})", ColumnType.YesNo),
            BinaryNode x => Compare(x),
            CallNode x => Call(x),
            _ => throw new InvalidOperationException(),
        };
        return result.Sql.Length > Longest ? throw Wrong("Formula.Deep") : result;

        Piece Inner(FormulaNode inner) => Write(inner, column, measure, aggregate);

        // like in a spreadsheet, nothing counts as zero, unless all of it is nothing
        Piece Sum(BinaryNode sum)
        {
            var parts = new Stack<(string Sign, FormulaNode Node)>();
            FormulaNode left = sum;
            while (left is BinaryNode { Operator: "+" or "-" } more)
            {
                parts.Push((more.Operator, more.Right));
                left = more.Left;
            }

            parts.Push(("+", left));
            var all = parts.Select(x => (x.Sign, Sql: Number(Inner(x.Node)))).ToList();
            return new Piece($"(case when coalesce({string.Join(", ", all.Select(x => x.Sql))}) is not null then {string.Concat(all.Select((x, i) => (i == 0 ? "" : $" {x.Sign} ") + $"coalesce({x.Sql}, 0)"))} end)", ColumnType.Decimal);
        }

        Piece Compare(BinaryNode x)
        {
            var (a, b) = Same(Inner(x.Left), Inner(x.Right), x.Left, x.Right);
            return new Piece($"({a.Sql} {x.Operator} {b.Sql})", ColumnType.YesNo);
        }

        (Piece A, Piece B) Same(Piece a, Piece b, FormulaNode left, FormulaNode right)
        {
            if (a.IsDay && right is TextNode day)
            {
                b = Day(day);
            }
            else if (b.IsDay && left is TextNode other)
            {
                a = Day(other);
            }

            return a.IsNumber && b.IsNumber || a.IsDay && b.IsDay || a.Type == b.Type ? (a, b) : throw Wrong("Formula.Types");
        }

        Piece Call(CallNode call)
        {
            var x = call.Arguments.Select(Inner).ToList();
            switch (call.Function)
            {
                case "if":
                    var (then, otherwise) = Same(x[1], x[2], call.Arguments[1], call.Arguments[2]);
                    return new Piece($"(case when {YesNo(x[0])} then {Cast(then)} else {Cast(otherwise)} end)", Wide(then));
                case "coalesce" or "least" or "greatest":
                    for (var i = 1; i < x.Count; i++)
                    {
                        (x[0], x[i]) = Same(x[0], x[i], call.Arguments[0], call.Arguments[i]);
                    }

                    return new Piece($"{call.Function}({string.Join(", ", x.Select(Cast))})", Wide(x[0]));
                case "isempty": return new Piece($"({x[0].Sql} is null)", ColumnType.YesNo);
                case "round": return Numeric(x.Count == 1 ? $"round({Number(x[0])})" : $"round({Number(x[0])}, {Small(x[1], -10, 10)})");
                case "floor" or "ceil" or "abs": return Numeric($"{call.Function}({Number(x[0])})");
                case "sqrt": return Numeric($"(case when {Number(x[0])} >= 0 then sqrt({Number(x[0])}) end)");
                case "mod": return Numeric($"mod({Number(x[0])}, nullif({Number(x[1])}, 0))");
                case "year" or "quarter" or "month" or "day": return Numeric($"extract({call.Function} from {Days(x[0])})::numeric");
                case "weekday": return Numeric($"extract(isodow from {Days(x[0])})::numeric");
                case "days": return Numeric($"({Days(x[0])}::date - {Days(x[1])}::date)::numeric");
                case "left" or "right": return new Piece($"{call.Function}({Text(x[0])}, {Small(x[1], 0, 10_000)})", ColumnType.Text);
                case "upper" or "lower": return new Piece($"{call.Function}({Text(x[0])})", ColumnType.Text);
                case "trim": return new Piece($"btrim({Text(x[0])})", ColumnType.Text);
                case "length": return Numeric($"length({Text(x[0])})::numeric");
                case "contains": return new Piece($"(strpos(lower({Text(x[0])}), lower({Text(x[1])})) > 0)", ColumnType.YesNo);
                default: throw Wrong("Formula.Function", call.Function);
            }
        }
    }

    private static Piece Numeric(string sql) => new(sql, ColumnType.Decimal);

    private static ColumnType Wide(Piece piece) => piece.IsNumber ? ColumnType.Decimal : piece.IsDay ? ColumnType.DateTime : piece.Type;

    private static string Cast(Piece piece) => piece.IsNumber ? Number(piece) : piece.IsDay ? piece.Sql + "::timestamp" : piece.Sql;

    private static string Small(Piece piece, int least, int most) => $"least(greatest({Number(piece)}, {least}), {most})::int";

    private static string Number(Piece piece) => piece.Type switch
    {
        ColumnType.Decimal => piece.Sql,
        ColumnType.Whole => piece.Sql + "::numeric",
        _ => throw Wrong("Formula.NeedsNumber"),
    };

    private static string YesNo(Piece piece) => piece.Type == ColumnType.YesNo ? piece.Sql : throw Wrong("Formula.NeedsYesNo");

    private static string Days(Piece piece) => piece.IsDay ? piece.Sql : throw Wrong("Formula.NeedsDate");

    private static string Ordered(Piece piece) => piece.IsNumber ? Number(piece) : piece.IsDay ? piece.Sql : throw Wrong("Formula.NeedsNumber");

    private static string Text(Piece piece) => piece.Type switch
    {
        ColumnType.Text => piece.Sql,
        ColumnType.Decimal => $"trim_scale({piece.Sql})::text",
        _ => piece.Sql + "::text",
    };

    private Piece Day(TextNode node) => DateOnly.TryParseExact(node.Value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
        ? new Piece(arguments.Add(day, "date"), ColumnType.Date) : throw Wrong("Formula.Day", node.Value);

    private static RuleException Wrong(string key, params object[] values) => new(key, "Formula", values);
}
