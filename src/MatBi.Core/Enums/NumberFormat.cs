namespace MatBi.Core.Enums;

/// <summary>How a numeric value is displayed (KPI, card, gauge, chart axes/tooltips).</summary>
public enum NumberFormat
{
    /// <summary>Grouped integer/decimal, e.g. 1.234,5.</summary>
    Plain = 0,
    /// <summary>Thousands-grouped, e.g. 1.234.567.</summary>
    Thousands = 1,
    /// <summary>Abbreviated, e.g. 1,25 Mio. / 3,4 Tsd.</summary>
    Compact = 2,
    /// <summary>Percentage, e.g. 12,5 %.</summary>
    Percent = 3,
    /// <summary>Currency, e.g. 1.234,50 €.</summary>
    Currency = 4
}
