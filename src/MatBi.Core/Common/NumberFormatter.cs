using System.Globalization;
using MatBi.Core.Enums;

namespace MatBi.Core.Common;

/// <summary>Writes the numbers of measures.</summary>
public static class NumberFormatter
{
    /// <param name="currency">The sign behind an amount; empty stands for the euro.</param>
    public static string Format(decimal value, NumberFormat format, int decimals, string? currency, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(culture);
        decimals = Math.Clamp(decimals, 0, 6);
        return format switch
        {
            NumberFormat.Percent => Write(value * 100, decimals, culture) + PercentSign(culture), // a share of 0.25 stands as 25 %
            NumberFormat.Currency => Write(value, decimals, culture) + " " + (string.IsNullOrWhiteSpace(currency) ? "€" : currency.Trim()),
            NumberFormat.Compact => Compact(value, decimals, culture),
            _ => Write(value, decimals, culture),
        };
    }

    /// <summary>The sign behind a share: 25 % in German, 25% in English.</summary>
    public static string PercentSign(CultureInfo culture) => culture?.TwoLetterISOLanguageName == "en" ? "%" : " %";

    private static string Compact(decimal value, int decimals, CultureInfo culture)
    {
        var german = culture.TwoLetterISOLanguageName == "de";
        return Math.Abs(value) switch
        {
            >= 999_500_000 => Write(value / 1_000_000_000, Math.Max(1, decimals), culture) + (german ? " Mrd." : " bn"),
            >= 999_500 => Write(value / 1_000_000, Math.Max(1, decimals), culture) + (german ? " Mio." : " m"),
            >= 1_000 => Write(value / 1_000, Math.Max(1, decimals), culture) + (german ? " Tsd." : " k"),
            _ => Write(value, decimals, culture),
        };
    }

    private static string Write(decimal value, int decimals, CultureInfo culture) => Math.Round(value, decimals, MidpointRounding.AwayFromZero).ToString("N" + decimals, culture);
}
