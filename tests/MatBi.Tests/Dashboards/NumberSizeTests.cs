using System.Globalization;
using MatBi.Core.Common;
using MatBi.Core.Enums;
using MatBi.Web.Infrastructure;

namespace MatBi.Tests.Dashboards;

/// <summary>A key figure must stand in its tile with all digits: the longer the text, the smaller its letters.</summary>
public sealed class NumberSizeTests
{
    [Theory]
    [InlineData("0", "")]
    [InlineData("98,4 %", "")]
    [InlineData("1.234,50 €", "")]
    [InlineData("222.498,00 €", "is-long")] // was cut off on a tablet, 24.12.2026
    [InlineData("-334.408,50 €", "is-longer")]
    [InlineData("1.234.567,89 €", "is-longer")]
    [InlineData("12.345.678,90 €", "is-longer")]
    [InlineData("1.234.567.890,12 €", "is-wide")]
    [InlineData("1.234.567.890,12 Kilowattstunden", "is-wider")]
    public void A_long_number_gets_smaller_letters(string text, string size) => Assert.Equal(size, TileView.SizeOf(text));

    [Theory]
    [InlineData(0.60221, 0.60239, true, 0)] // it said "0 points less" in red, 25.12.2026
    [InlineData(0.6022, 0.6034, true, -1)]
    [InlineData(1000.4, 1000, false, 0)]
    [InlineData(1001, 1000, false, 1)]
    [InlineData(-5, -10, false, 1)]
    [InlineData(5, 0, false, 1)]
    [InlineData(0, 0, false, 0)]
    public void A_change_that_would_be_written_as_zero_is_none(decimal now, decimal before, bool share, int direction) => Assert.Equal(direction, TileView.DirectionOf(now, before, share));

    [Theory]
    [InlineData("de", "60,2 %")]
    [InlineData("en", "60.2%")]
    public void A_share_is_written_like_people_of_the_language_do(string language, string text) =>
        Assert.Equal(text, NumberFormatter.Format(0.602m, NumberFormat.Percent, 1, null, CultureInfo.GetCultureInfo(language)));
}
