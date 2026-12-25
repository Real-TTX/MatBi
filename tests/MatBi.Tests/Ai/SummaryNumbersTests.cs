using MatBi.Core.Ai;

namespace MatBi.Tests.Ai;

/// <summary>Which numbers a text of the AI may contain.</summary>
public sealed class SummaryNumbersTests
{
    private static readonly string[] German = ["Umsatz", "334.408,50 €", "Nord", "-5,0 %", "84 %", "Stand 24.12.2026, 06:23", "1,2 Mio. €", "Q1 2026", "Filiale 12", "Drei Eichen", "17.710,00"];
    private static readonly string[] English = ["Revenue", "334,408.50 €", "-5.0 %", "2026-03", "1.2 m €", "17,710.00"];

    [Theory]
    [InlineData("Der Umsatz liegt bei 334.408,50 €.")]
    [InlineData("Der Umsatz liegt bei 334.408,5 €.")]
    [InlineData("Er fiel um 5,0 % und erreicht 84 % vom Ziel.")]
    [InlineData("Er fiel um 5 Prozent.")]
    [InlineData("Die Veränderung beträgt -5,0 %.")]
    [InlineData("Im Jahr 2026 stand am 24.12.2026 noch nichts fest.")]
    [InlineData("Seit Q1 2026 führt Filiale 12, auch Drei Eichen lief gut.")]
    [InlineData("Insgesamt 1,2 Mio. € oder 1.200.000 €.")]
    [InlineData("Außerhalb und deshalb sind keine Zahlen, eine Region auch nicht.")]
    [InlineData("17.710 Belege.")]
    public void What_stands_in_the_data_may_be_written(string text) => Assert.Empty(SummaryNumbers.Invented(text, German, true));

    [Theory]
    [InlineData("Der Umsatz liegt bei 334.409 €.", "334.409")]
    [InlineData("Rund 334 Tsd. €.", "334 Tsd")]
    [InlineData("Rund 334.000 €.", "334.000")]
    [InlineData("Der Umsatz stieg um 84.", "84")] // that was a share
    [InlineData("Es sind -84 %.", "-84 %")] // a sign nobody gave
    [InlineData("Im Jahr 2025.", "2025")]
    [InlineData("In Q2 2026.", "Q2")]
    [InlineData("Am 25.12.2026.", "25.12.2026")]
    [InlineData("Rund 1,2 Mrd. €.", "1,2 Mrd")]
    [InlineData("Der Umsatz hat sich verdoppelt.", "verdoppelt")]
    [InlineData("Das ist mehr als die Hälfte.", "Hälfte")]
    [InlineData("Zwei Regionen liegen vorn.", "Zwei")]
    [InlineData("Mehrere Millionen Euro.", "Millionen")]
    [InlineData("Fünfundzwanzig Prozent.", "Fünfundzwanzig")]
    [InlineData("Es sind 334,408.50 €.", "334,408.50")] // written for another language it means something else
    public void Everything_else_is_found(string text, string found) => Assert.Equal([found], SummaryNumbers.Invented(text, German, true));

    /// <summary>A real model wrote € behind a number that had no unit, 24.12.2026.</summary>
    [Theory]
    [InlineData("Der Umsatz liegt bei 968.432,50 €.", "€")]
    [InlineData("Der Umsatz liegt bei 968.432,50 Euro.", "Euro")]
    [InlineData("Der Umsatz liegt bei 968.432,50 USD.", "USD")]
    [InlineData("Der Umsatz liegt bei 968.432,50.", null)]
    [InlineData("Europa liegt vorn mit 968.432,50.", null)]
    public void A_currency_nobody_gave_is_found(string text, string? found) => Assert.Equal(found is null ? [] : [found], SummaryNumbers.Invented(text, ["Umsatz", "968.432,50"], true));

    [Theory]
    [InlineData("Euro")]
    [InlineData("EUR")]
    [InlineData("€")]
    public void The_same_currency_may_be_written_another_way(string unit) => Assert.Empty(SummaryNumbers.Invented($"Der Umsatz liegt bei 10,00 {unit}.", ["Umsatz in EUR", "10,00"], true));

    [Theory]
    [InlineData("Revenue is 334,408.50 €, down 5.0 %, in 2026, with 17,710 receipts.", null)]
    [InlineData("Revenue is 1.2 million € or 1,200,000 €.", null)]
    [InlineData("Revenue is 334.408,50 €.", "334.408,50")]
    [InlineData("Revenue doubled.", "doubled")]
    [InlineData("Almost half of it.", "half")]
    [InlineData("A tenfold rise.", "tenfold")]
    [InlineData("Twenty-five percent.", "Twenty-five")]
    public void It_reads_English_the_English_way(string text, string? found) => Assert.Equal(found is null ? [] : [found], SummaryNumbers.Invented(text, English, false));
}
