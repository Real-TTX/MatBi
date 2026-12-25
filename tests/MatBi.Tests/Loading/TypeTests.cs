using MatBi.Core.Data;

namespace MatBi.Tests.Loading;

/// <summary>What a column turns out to be, from all its values.</summary>
public sealed class TypeTests
{
    [Theory]
    [InlineData(ColumnType.Decimal, "1.234,56", "7", "-0,5")]
    [InlineData(ColumnType.Decimal, "1,234.56", "7", "")]
    [InlineData(ColumnType.Decimal, "1.5", "2.25")]
    [InlineData(ColumnType.Decimal, "1.234", "2,5")]
    [InlineData(ColumnType.Whole, "1", "-20", "0", " 300 ")]
    [InlineData(ColumnType.Whole, "1.234.567", "12")]
    [InlineData(ColumnType.Text, "1.234", "5.678")] // thousands or thousandths
    [InlineData(ColumnType.Text, "1,5", "1.5")]
    [InlineData(ColumnType.Text, "007", "8")]
    [InlineData(ColumnType.Text, "0171234567")]
    [InlineData(ColumnType.Text, "+49 171 234567")]
    [InlineData(ColumnType.Text, "01067", "80331")]
    [InlineData(ColumnType.Text, "12345678901234567890")]
    [InlineData(ColumnType.Text, "1", "2", "x")]
    [InlineData(ColumnType.Date, "31.12.2026", "1.2.2026")]
    [InlineData(ColumnType.Date, "2026-12-31")]
    [InlineData(ColumnType.Date, "31/12/2026", "01/02/2026")]
    [InlineData(ColumnType.Text, "01/02/2026", "03/04/2026")]
    [InlineData(ColumnType.Text, "31.12.2026", "2026-12-31")]
    [InlineData(ColumnType.Text, "31.12.26")]
    [InlineData(ColumnType.Text, "31.02.2026")]
    [InlineData(ColumnType.DateTime, "31.12.2026 14:05", "1.1.2027")]
    [InlineData(ColumnType.DateTime, "2026-12-31T14:05:09.123Z")]
    [InlineData(ColumnType.YesNo, "ja", "Nein")]
    [InlineData(ColumnType.YesNo, "TRUE", "false")]
    [InlineData(ColumnType.Text, "ja", "vielleicht")]
    public void Every_value_counts(ColumnType expected, params string[] values)
    {
        var recogniser = new TypeRecogniser();
        Array.ForEach(values, recogniser.Add);
        var found = recogniser.Result;
        Assert.Equal(expected, found.Type);
        Assert.All(values, x => Assert.True(Values.TryRead(x, found.Type!.Value, found.Notation, TimeZoneInfo.Utc, out _)));
    }

    [Fact]
    public void Typed_values_and_an_empty_column()
    {
        Assert.Null(Of("", null, " ").Type);
        Assert.Equal(ColumnType.Whole, Of(1.0, 2.0).Type);
        Assert.Equal(ColumnType.Decimal, Of(1.0, 2.5, "3,5").Type);
        Assert.Equal(ColumnType.Date, Of(new DateTime(2026, 12, 31), "1.1.2027").Type);
        Assert.Equal(ColumnType.DateTime, Of(new DateTime(2026, 12, 31, 8, 0, 0)).Type);
        Assert.Equal(ColumnType.Text, Of(new DateTime(2026, 12, 31), 5L).Type);
        Assert.Equal(ColumnType.YesNo, Of(true, "nein").Type);
    }

    [Fact]
    public void Values_are_read_as_they_are_meant()
    {
        Assert.Equal(1234.56m, Read("1.234,56", ColumnType.Decimal));
        Assert.Equal(1234.56m, Read("1,234.56", ColumnType.Decimal, Notation.English));
        Assert.Equal(1234L, Read("1.234", ColumnType.Whole));
        Assert.Equal(new DateOnly(2026, 12, 31), Read("31.12.2026", ColumnType.Date));
        Assert.Equal(new DateOnly(2026, 2, 1), Read("01/02/2026", ColumnType.Date));
        Assert.Equal(new DateOnly(2026, 1, 2), Read("01/02/2026", ColumnType.Date, Notation.English));
        Assert.Equal(new DateTime(2026, 7, 1, 14, 0, 0), Read("2026-07-01T12:00:00Z", ColumnType.DateTime));
        Assert.Equal("007", Read("007", ColumnType.Text));
        Assert.False(Values.TryRead("abc", ColumnType.Whole, Notation.Automatic, TimeZoneInfo.Utc, out _));
        Assert.False(Values.TryRead(1.5, ColumnType.Whole, Notation.Automatic, TimeZoneInfo.Utc, out _));
    }

    private static Recognised Of(params object?[] values)
    {
        var recogniser = new TypeRecogniser();
        Array.ForEach(values, recogniser.Add);
        return recogniser.Result;
    }

    private static object? Read(string text, ColumnType type, Notation notation = Notation.Automatic)
    {
        Assert.True(Values.TryRead(text, type, notation, TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), out var value));
        return value;
    }
}
