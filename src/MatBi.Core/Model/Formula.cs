using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace MatBi.Core.Model;

public abstract record FormulaNode;

public sealed record NumberNode(decimal Value) : FormulaNode;

public sealed record TextNode(string Value) : FormulaNode;

public sealed record YesNoNode(bool Value) : FormulaNode;

public sealed record ColumnNode(long Id) : FormulaNode;

public sealed record MeasureNode(long Id) : FormulaNode;

public sealed record MinusNode(FormulaNode Inner) : FormulaNode;

public sealed record NotNode(FormulaNode Inner) : FormulaNode;

/// <param name="Operator">+ - * / &amp; = &lt;&gt; &lt; &lt;= &gt; &gt;= and or</param>
public sealed record BinaryNode(string Operator, FormulaNode Left, FormulaNode Right) : FormulaNode;

public sealed record CallNode(string Function, IReadOnlyList<FormulaNode> Arguments) : FormulaNode;

/// <param name="Inner">What is put together for each row.</param>
public sealed record AggregateNode(MeasureKind Kind, FormulaNode Inner) : FormulaNode;

/// <summary>A formula that was read: the tree, and the text to store, with numbers in place of names, so that nothing breaks when a column is renamed.</summary>
public sealed record FormulaTree(FormulaNode Root, string Stored);

/// <summary>What a name in a formula stands for. Null: there is no such thing.</summary>
/// <param name="table">The part before the point in <c>[Orders].[Amount]</c>.</param>
/// <param name="column">Whether a column is meant and not a measure.</param>
public delegate long? FormulaNames(string? table, string name, bool column);

/// <summary>
/// The language of formulas: numbers, texts in quotes, names in square brackets, + - * / &amp;, comparisons, and, or, not, and a fixed list of functions. It only becomes a tree here; no
/// part of the text ever reaches the database.
/// </summary>
public sealed partial class Formula
{
    public const int Longest = 2000;
    private const int Deepest = 40;

    /// <summary>The functions for one row, with the number of values they take.</summary>
    public static readonly IReadOnlyDictionary<string, (int Least, int Most)> Functions = new Dictionary<string, (int, int)>(StringComparer.OrdinalIgnoreCase)
    {
        ["round"] = (1, 2), ["floor"] = (1, 1), ["ceil"] = (1, 1), ["abs"] = (1, 1), ["least"] = (2, 10), ["greatest"] = (2, 10), ["sqrt"] = (1, 1), ["mod"] = (2, 2),
        ["if"] = (3, 3), ["coalesce"] = (2, 10), ["isempty"] = (1, 1),
        ["year"] = (1, 1), ["quarter"] = (1, 1), ["month"] = (1, 1), ["day"] = (1, 1), ["weekday"] = (1, 1), ["days"] = (2, 2),
        ["left"] = (2, 2), ["right"] = (2, 2), ["upper"] = (1, 1), ["lower"] = (1, 1), ["trim"] = (1, 1), ["length"] = (1, 1), ["contains"] = (2, 2),
    };

    public static readonly IReadOnlyDictionary<string, MeasureKind> Aggregates = new Dictionary<string, MeasureKind>(StringComparer.OrdinalIgnoreCase)
    {
        ["sum"] = MeasureKind.Sum, ["count"] = MeasureKind.Count, ["distinct"] = MeasureKind.DistinctCount, ["average"] = MeasureKind.Average, ["min"] = MeasureKind.Minimum, ["max"] = MeasureKind.Maximum,
    };

    private readonly string _text;
    private readonly bool _measure;
    private readonly FormulaNames? _names;
    private readonly StringBuilder _stored = new();
    private int _at;
    private int _depth;
    private int _copied;
    private bool _inside;

    private Formula(string text, bool measure, FormulaNames? names) => (_text, _measure, _names) = (text, measure, names);

    /// <summary>Reads what a person or the AI wrote.</summary>
    /// <param name="measure">The formula of a measure: columns stand inside sum(…) and the like, other measures outside. Else it is the formula of a column.</param>
    /// <exception cref="RuleException">What is wrong with it.</exception>
    public static FormulaTree Read(string? text, bool measure, FormulaNames names)
    {
        ArgumentNullException.ThrowIfNull(names);
        return string.IsNullOrWhiteSpace(text) ? throw Wrong("Formula.Missing")
            : text.Length > Longest ? throw Wrong("Rule.TooLong", Longest)
            : text.AsSpan().IndexOfAny('{', '}') >= 0 ? throw Wrong("Formula.Sign", "{ }")
            : new Formula(text.Trim(), measure, names).Tree();
    }

    /// <summary>Reads a stored formula.</summary>
    public static FormulaNode Open(string stored, bool measure) => new Formula(stored, measure, null).Tree().Root;

    /// <summary>A stored formula with the names of today.</summary>
    public static string Show(string stored, Func<bool, long, string> name) =>
        Reference().Replace(stored, x => name(x.Groups[1].Value == "c", long.Parse(x.Groups[2].Value, CultureInfo.InvariantCulture)));

    /// <summary>The columns and measures a stored formula names.</summary>
    public static IEnumerable<(bool Column, long Id)> References(string? stored) => stored is null ? [] :
        Reference().Matches(stored).Select(x => (x.Groups[1].Value == "c", long.Parse(x.Groups[2].Value, CultureInfo.InvariantCulture)));

    private FormulaTree Tree()
    {
        var root = Or();
        Blanks();
        if (_at < _text.Length)
        {
            throw Wrong("Formula.Sign", _text[_at].ToString());
        }

        _stored.Append(_text, _copied, _text.Length - _copied);
        return new FormulaTree(root, _stored.ToString());
    }

    private FormulaNode Or() => Chain(And, "or");

    private FormulaNode And() => Chain(Not, "and");

    private FormulaNode Not() => Deeper(() => Word("not") ? new NotNode(Not()) : Comparison());

    private FormulaNode Comparison()
    {
        var left = Chain(Sum, "&");
        foreach (var sign in (string[])["<>", "<=", ">=", "=", "<", ">"])
        {
            if (Sign(sign))
            {
                return new BinaryNode(sign, left, Chain(Sum, "&"));
            }
        }

        return left;
    }

    private FormulaNode Sum() => Chain(Product, "+", "-");

    private FormulaNode Product() => Chain(Single, "*", "/");

    private FormulaNode Single() => Deeper(() =>
    {
        Blanks();
        if (_at >= _text.Length)
        {
            throw Wrong("Formula.End");
        }

        var sign = _text[_at];
        if (Sign("-"))
        {
            return new MinusNode(Single());
        }

        if (Sign("("))
        {
            var inner = Or();
            Close();
            return inner;
        }

        return sign switch
        {
            '[' or '{' => Name(),
            '"' or '\'' => Text(sign),
            >= '0' and <= '9' or '.' => Number(),
            _ when char.IsLetter(sign) => Call(),
            _ => throw Wrong("Formula.Sign", sign.ToString()),
        };
    });

    private NumberNode Number()
    {
        var start = _at;
        while (_at < _text.Length && (char.IsAsciiDigit(_text[_at]) || _text[_at] == '.'))
        {
            _at++;
        }

        var text = _text[start.._at];
        return decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value) ? new NumberNode(value) : throw Wrong("Formula.Number", text);
    }

    private TextNode Text(char quote)
    {
        var end = _text.IndexOf(quote, _at + 1);
        if (end < 0)
        {
            throw Wrong("Formula.Quote");
        }

        var text = _text[(_at + 1)..end];
        _at = end + 1;
        return new TextNode(text);
    }

    private FormulaNode Call()
    {
        var start = _at;
        while (_at < _text.Length && (char.IsLetterOrDigit(_text[_at]) || _text[_at] == '_'))
        {
            _at++;
        }

        var word = _text[start.._at];
        if (word.Equals("true", StringComparison.OrdinalIgnoreCase) || word.Equals("false", StringComparison.OrdinalIgnoreCase))
        {
            return new YesNoNode(word.Length == 4);
        }

        if (!Sign("("))
        {
            throw Wrong("Formula.Word", word);
        }

        if (Aggregates.TryGetValue(word, out var kind))
        {
            if (!_measure || _inside)
            {
                throw Wrong(_measure ? "Formula.Nested" : "Formula.OnlyMeasure", word);
            }

            _inside = true;
            var inner = Or();
            _inside = false;
            Close();
            return new AggregateNode(kind, inner);
        }

        if (!Functions.TryGetValue(word, out var takes))
        {
            throw Wrong("Formula.Function", word);
        }

        var arguments = new List<FormulaNode> { Or() };
        while (Sign(",") || Sign(";"))
        {
            arguments.Add(Or());
        }

        Close();
        return arguments.Count < takes.Least || arguments.Count > takes.Most ? throw Wrong("Formula.Arguments", word) : new CallNode(word.ToLowerInvariant(), arguments);
    }

    private FormulaNode Name()
    {
        var start = _at;
        if (_text[_at] == '{')
        {
            var match = Reference().Match(_text, _at);
            if (_names is not null || !match.Success || match.Index != _at)
            {
                throw Wrong("Formula.Sign", "{");
            }

            _at += match.Length;
            var id = long.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
            return match.Groups[1].Value == "c" ? new ColumnNode(id) : new MeasureNode(id);
        }

        var (table, name) = (default(string), Bracket());
        if (_at + 1 < _text.Length && _text[_at] == '.' && _text[_at + 1] == '[')
        {
            _at++;
            (table, name) = (name, Bracket());
        }

        var column = !_measure || _inside;
        if (!column && table is not null)
        {
            throw Wrong("Formula.ColumnOutside", name);
        }

        if (_names?.Invoke(table, name, column) is not { } found)
        {
            throw Wrong(column ? "Formula.Column" : _names?.Invoke(null, name, true) is null ? "Formula.Measure" : "Formula.ColumnOutside", table is null ? name : table + "." + name);
        }

        _stored.Append(_text, _copied, start - _copied).Append(CultureInfo.InvariantCulture, $"{{{(column ? 'c' : 'm')}{found}}}");
        _copied = _at;
        return column ? new ColumnNode(found) : new MeasureNode(found);
    }

    private string Bracket()
    {
        var end = _text.IndexOf(']', _at);
        if (end < 0)
        {
            throw Wrong("Formula.Bracket");
        }

        var name = _text[(_at + 1)..end].Trim();
        _at = end + 1;
        return name;
    }

    private FormulaNode Chain(Func<FormulaNode> part, params string[] signs)
    {
        var left = part();
        while (Array.Find(signs, x => char.IsLetter(x[0]) ? Word(x) : Sign(x)) is { } sign)
        {
            left = new BinaryNode(sign, left, part());
        }

        return left;
    }

    private void Close()
    {
        if (!Sign(")"))
        {
            throw Wrong("Formula.Parenthesis");
        }
    }

    private bool Sign(string sign)
    {
        Blanks();
        if (string.CompareOrdinal(_text, _at, sign, 0, sign.Length) != 0)
        {
            return false;
        }

        _at += sign.Length;
        return true;
    }

    private bool Word(string word)
    {
        Blanks();
        if (string.Compare(_text, _at, word, 0, word.Length, StringComparison.OrdinalIgnoreCase) != 0 || _at + word.Length < _text.Length && char.IsLetterOrDigit(_text[_at + word.Length]))
        {
            return false;
        }

        _at += word.Length;
        return true;
    }

    private void Blanks()
    {
        while (_at < _text.Length && char.IsWhiteSpace(_text[_at]))
        {
            _at++;
        }
    }

    private FormulaNode Deeper(Func<FormulaNode> work)
    {
        if (++_depth > Deepest * 2)
        {
            throw Wrong("Formula.Deep");
        }

        var node = work();
        _depth--;
        return node;
    }

    private static RuleException Wrong(string key, params object[] values) => new(key, "Formula", values);

    [GeneratedRegex(@"\{([cm])(\d{1,18})\}")]
    private static partial Regex Reference();
}
