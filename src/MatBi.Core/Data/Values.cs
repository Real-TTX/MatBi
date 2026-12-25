using System.Globalization;

namespace MatBi.Core.Data;

/// <summary>What the values of a column turned out to be.</summary>
public readonly record struct Recognised(ColumnType? Type, Notation Notation);

/// <summary>
/// Finds the type of a column by looking at every value. Something that can be read in two ways stays text: "007", a phone number, a column with nothing but "1.234".
/// </summary>
public sealed class TypeRecogniser
{
    private static readonly string[] Yes = ["true", "ja", "yes", "wahr"];
    private static readonly string[] No = ["false", "nein", "no", "falsch"];
    private bool _seen, _bool = true, _german = true, _english = true, _germanFraction, _englishFraction, _separated, _big;
    private bool _iso = true, _dotted = true, _dayFirst = true, _monthFirst = true, _slashed, _time;

    public void Add(object? value)
    {
        switch (value)
        {
            case null or DBNull:
                return;
            case string text:
                text = text.Trim();
                if (text.Length > 0)
                {
                    AddText(text);
                }

                return;
        }

        _seen = true;
        switch (value)
        {
            case bool:
                (_german, _english) = (false, false);
                NoDate();
                break;
            case DateTime moment:
                (_bool, _german, _english) = (false, false, false);
                _time |= moment.TimeOfDay != TimeSpan.Zero;
                break;
            case DateOnly:
                (_bool, _german, _english) = (false, false, false);
                break;
            case sbyte or byte or short or ushort or int or uint or long:
                _bool = false;
                NoDate();
                break;
            case ulong or decimal or double or float:
                _bool = false;
                NoDate();
                var number = Convert.ToDouble(value, CultureInfo.InvariantCulture);
                _big |= Math.Abs(number) >= 9e18;
                var fraction = double.IsNaN(number) || number != Math.Truncate(number) || (value is decimal exact && exact != decimal.Truncate(exact));
                (_germanFraction, _englishFraction) = (_germanFraction || fraction, _englishFraction || fraction);
                break;
            default:
                (_bool, _german, _english) = (false, false, false);
                NoDate();
                break;
        }
    }

    /// <summary>The type. Null when the column was empty.</summary>
    public Recognised Result
    {
        get
        {
            if (!_seen)
            {
                return new(null, Notation.Automatic);
            }

            if (_bool)
            {
                return new(ColumnType.YesNo, Notation.Automatic);
            }

            if (_iso || _dotted || _dayFirst || _monthFirst)
            {
                var type = _time ? ColumnType.DateTime : ColumnType.Date;
                return _slashed && _dayFirst && _monthFirst
                    ? new(ColumnType.Text, Notation.Automatic)
                    : new(type, _slashed ? _dayFirst ? Notation.German : Notation.English : Notation.Automatic);
            }

            if (_german && _english)
            {
                return _separated ? new(ColumnType.Text, Notation.Automatic) : new(_germanFraction || _big ? ColumnType.Decimal : ColumnType.Whole, Notation.Automatic);
            }

            return _german ? new(_germanFraction || _big ? ColumnType.Decimal : ColumnType.Whole, Notation.German)
                : _english ? new(_englishFraction || _big ? ColumnType.Decimal : ColumnType.Whole, Notation.English)
                : new(ColumnType.Text, Notation.Automatic);
        }
    }

    private void AddText(string text)
    {
        _seen = true;
        _bool = _bool && (Yes.Contains(text, StringComparer.OrdinalIgnoreCase) || No.Contains(text, StringComparer.OrdinalIgnoreCase));
        if (_german || _english)
        {
            var german = _german ? Values.Number(text, ',', '.') : null;
            var english = _english ? Values.Number(text, '.', ',') : null;
            (_german, _english) = (german is not null, english is not null);
            _germanFraction |= german?.Fraction ?? false;
            _englishFraction |= english?.Fraction ?? false;
            _separated |= german?.Separated ?? english?.Separated ?? false;
        }

        if (_iso || _dotted || _dayFirst || _monthFirst)
        {
            _iso = _iso && Read(text, DateShape.Iso);
            _dotted = _dotted && Read(text, DateShape.Dotted);
            _dayFirst = _dayFirst && Read(text, DateShape.DayFirst);
            _monthFirst = _monthFirst && Read(text, DateShape.MonthFirst);
            _slashed |= _dayFirst || _monthFirst;
        }
    }

    private bool Read(string text, DateShape shape)
    {
        if (Values.Date(text, shape, TimeZoneInfo.Utc) is not { } found)
        {
            return false;
        }

        _time |= found.HasTime;
        return true;
    }

    private void NoDate() => (_iso, _dotted, _dayFirst, _monthFirst) = (false, false, false, false);

    /// <summary>Whether a column that had the type before can keep it: whole numbers fit into decimals, days fit into dates with a time.</summary>
    public static ColumnType Keep(ColumnType before, ColumnType found) => (before, found) switch
    {
        (ColumnType.Decimal, ColumnType.Whole) => ColumnType.Decimal,
        (ColumnType.DateTime, ColumnType.Date) => ColumnType.DateTime,
        _ => found,
    };
}

internal enum DateShape
{
    Iso,
    Dotted,
    DayFirst,
    MonthFirst,
}

/// <summary>Reads and writes values. A value comes from a source as it is there: a text, a number, a date.</summary>
public static class Values
{
    private static readonly string[] Yes = ["true", "ja", "yes", "wahr", "1"];
    private static readonly string[] No = ["false", "nein", "no", "falsch", "0"];

    /// <summary>The value as the type of the column: string, long, decimal, DateOnly, DateTime or bool. Empty is null.</summary>
    /// <returns>False when it does not fit.</returns>
    public static bool TryRead(object? value, ColumnType type, Notation notation, TimeZoneInfo zone, out object? result)
    {
        result = null;
        if (value is null or DBNull)
        {
            return true;
        }

        if (value is DateTimeOffset offset)
        {
            value = DateTime.SpecifyKind(TimeZoneInfo.ConvertTime(offset, zone).DateTime, DateTimeKind.Unspecified);
        }
        else if (value is DateTime { Kind: DateTimeKind.Utc } utc)
        {
            value = DateTime.SpecifyKind(TimeZoneInfo.ConvertTimeFromUtc(utc, zone), DateTimeKind.Unspecified);
        }

        if (type == ColumnType.Text)
        {
            result = Text(value).Replace("\0", "", StringComparison.Ordinal);
            return true;
        }

        if (value is string text)
        {
            text = text.Trim();
            if (text.Length == 0)
            {
                return true;
            }

            result = type switch
            {
                ColumnType.Whole => FromText(text, notation, true),
                ColumnType.Decimal => FromText(text, notation, false),
                ColumnType.YesNo => Yes.Contains(text, StringComparer.OrdinalIgnoreCase) ? true : No.Contains(text, StringComparer.OrdinalIgnoreCase) ? false : null,
                _ => FromText(text, notation, zone) is { } moment ? Moment(moment, type) : null,
            };
            return result is not null;
        }

        try
        {
            result = (type, value) switch
            {
                (ColumnType.YesNo, bool yes) => yes,
                (ColumnType.YesNo, _) when IsNumber(value) && Convert.ToDecimal(value, CultureInfo.InvariantCulture) is var bit and (0 or 1) => bit == 1,
                (ColumnType.Whole or ColumnType.Decimal, bool yes) => type == ColumnType.Whole ? (yes ? 1L : 0L) : (object)(yes ? 1m : 0m),
                (ColumnType.Whole, _) when IsNumber(value) => Convert.ToDecimal(value, CultureInfo.InvariantCulture) is var whole && whole == decimal.Truncate(whole) ? (long)whole : null,
                (ColumnType.Decimal, _) when IsNumber(value) => Convert.ToDecimal(value, CultureInfo.InvariantCulture),
                (ColumnType.Date or ColumnType.DateTime, DateTime moment) => Moment(moment, type),
                (ColumnType.Date, DateOnly) => value,
                (ColumnType.DateTime, DateOnly day) => day.ToDateTime(TimeOnly.MinValue),
                _ => null,
            };
        }
        catch (Exception ex) when (ex is OverflowException or InvalidCastException or FormatException)
        {
            return false;
        }

        return result is not null;
    }

    /// <summary>The value as text in a form every program can read again.</summary>
    public static string Text(object value) => value switch
    {
        string text => text,
        bool yes => yes ? "true" : "false",
        DateTime { TimeOfDay.Ticks: 0 } day => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        DateTime moment => moment.ToString("yyyy-MM-dd HH:mm:ss.FFFFFF", CultureInfo.InvariantCulture),
        DateOnly day => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        byte[] bytes => "0x" + Convert.ToHexString(bytes),
        System.Collections.IEnumerable list => System.Text.Json.JsonSerializer.Serialize(list.Cast<object>().Select(x => x is null ? null : Text(x))),
        _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? "",
    };

    private static bool IsNumber(object value) => value is sbyte or byte or short or ushort or int or uint or long or ulong or decimal or double or float;

    private static object? Moment(DateTime moment, ColumnType type) =>
        type == ColumnType.DateTime ? moment : moment.TimeOfDay == TimeSpan.Zero ? DateOnly.FromDateTime(moment) : null;

    /// <summary>A person may give a column a type although every value can be read in two ways. Without a notation the German one counts first.</summary>
    private static object? FromText(string text, Notation notation, bool whole)
    {
        var german = notation != Notation.English ? Number(text, ',', '.') : null;
        var english = notation != Notation.German ? Number(text, '.', ',') : null;
        var found = german is not null && !(whole && german.Value.Fraction && english is { Fraction: false }) ? german : english;
        return found is not { } number ? null : !whole ? number.Value : number.Value == decimal.Truncate(number.Value) && Math.Abs(number.Value) < 9e18m ? (long)number.Value : null;
    }

    private static DateTime? FromText(string text, Notation notation, TimeZoneInfo zone) =>
        (Date(text, DateShape.Iso, zone) ?? Date(text, DateShape.Dotted, zone) ?? Date(text, notation == Notation.English ? DateShape.MonthFirst : DateShape.DayFirst, zone))?.Moment;

    /// <summary>A number with this decimal sign and this sign between groups of three. "007", "+49" and more than 18 digits in a row are no numbers.</summary>
    internal static (decimal Value, bool Fraction, bool Separated)? Number(ReadOnlySpan<char> text, char point, char group)
    {
        var negative = text.Length > 1 && text[0] == '-';
        var digits = negative ? text[1..] : text;
        var at = digits.IndexOf(point);
        var whole = at < 0 ? digits : digits[..at];
        var fraction = at < 0 ? [] : digits[(at + 1)..];
        if (whole.Length == 0 || whole.Length + fraction.Length > 40 || (at >= 0 && fraction.Length == 0) || fraction.ContainsAnyExceptInRange('0', '9') || (whole[0] == '0' && whole.Length > 1))
        {
            return null;
        }

        Span<char> plain = stackalloc char[42];
        var length = 0;
        if (negative)
        {
            plain[length++] = '-';
        }

        var grouped = whole.Contains(group);
        for (var i = 0; i < whole.Length; i++)
        {
            var separator = grouped && (whole.Length - i) % 4 == 0;
            if (separator ? whole[i] != group || i == 0 : !char.IsAsciiDigit(whole[i]))
            {
                return null;
            }

            if (!separator)
            {
                plain[length++] = whole[i];
            }
        }

        if (length - (negative ? 1 : 0) > 18)
        {
            return null;
        }

        if (fraction.Length > 0)
        {
            plain[length++] = '.';
            fraction.CopyTo(plain[length..]);
            length += fraction.Length;
        }

        return decimal.TryParse(plain[..length], NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value)
            ? (value, fraction.Length > 0, grouped || at >= 0) : null;
    }

    /// <summary>A date with a year of four digits, with or without a time. A date with an offset is turned into the time zone.</summary>
    internal static (DateTime Moment, bool HasTime)? Date(string text, DateShape shape, TimeZoneInfo zone)
    {
        var sign = shape switch { DateShape.Iso => '-', DateShape.Dotted => '.', _ => '/' };
        if (text.Length is < 8 or > 40 || !char.IsAsciiDigit(text[0]) || !text.Contains(sign, StringComparison.Ordinal))
        {
            return null;
        }

        var end = text.AsSpan().IndexOfAny(' ', 'T');
        var day = end < 0 ? text : text[..end];
        string[] shapes = shape switch
        {
            DateShape.Iso => ["yyyy-MM-dd"],
            DateShape.Dotted => ["d.M.yyyy"],
            DateShape.DayFirst => ["d/M/yyyy"],
            _ => ["M/d/yyyy"],
        };
        if (!DateTime.TryParseExact(day, shapes, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            return null;
        }

        if (end < 0)
        {
            return (date, false);
        }

        var time = text[(end + 1)..].Trim();
        var offset = shape == DateShape.Iso ? time.IndexOfAny(['Z', '+', '-']) : -1;
        var clock = offset < 0 ? time : time[..offset].TrimEnd();
        string[] clocks = ["H:mm", "H:mm:ss", "H:mm:ss.FFFFFFF", "h:mm tt", "h:mm:ss tt"];
        if (!TimeOnly.TryParseExact(clock, clocks, CultureInfo.InvariantCulture, DateTimeStyles.None, out var at))
        {
            return null;
        }

        var moment = date.Add(at.ToTimeSpan());
        if (offset < 0)
        {
            return (moment, true);
        }

        return DateTimeOffset.TryParse($"{moment:yyyy-MM-ddTHH:mm:ss.fffffff}{time[offset..]}", CultureInfo.InvariantCulture, DateTimeStyles.None, out var exact)
            ? (DateTime.SpecifyKind(TimeZoneInfo.ConvertTime(exact, zone).DateTime, DateTimeKind.Unspecified), true) : null;
    }
}
