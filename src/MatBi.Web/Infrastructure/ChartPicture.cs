using System.Text.Json;
using System.Text.Json.Serialization;
using MatBi.Core.Enums;
using MatBi.Core.Model;

namespace MatBi.Web.Infrastructure;

/// <summary>What js/charts.js draws. Every word and every number is written here, the script only knows places.</summary>
/// <param name="Type">bar, line, combo, ring or scatter.</param>
/// <param name="Labels">What stands on the axis.</param>
public sealed record ChartPicture(string Type, IReadOnlyList<string> Labels, IReadOnlyList<ChartSeries> Series)
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault };

    /// <summary>For each label what a click on it means (<c>0:Nord</c>); null for "everything else".</summary>
    public IReadOnlyList<string?>? Points { get; init; }

    /// <summary>The places of the labels somebody has clicked.</summary>
    public IReadOnlyList<int>? Chosen { get; init; }

    /// <summary>The label that stands for everything that has none of its own.</summary>
    public int? Other { get; init; }

    /// <summary>The colour that was clicked together with the label.</summary>
    public string? ChosenPart { get; init; }

    /// <summary>Bars from left to right.</summary>
    public bool Lying { get; init; }
    public bool Stacked { get; init; }
    public bool Area { get; init; }

    /// <summary>The values stand beside their marks.</summary>
    public bool Marks { get; init; }

    /// <summary>The axis is time: nothing is skipped and the labels may be thinned out.</summary>
    public bool Time { get; init; }

    /// <summary>Of a ring: what stands in the middle.</summary>
    public string? Total { get; init; }

    /// <summary>Of a scatter chart: the values across, the sizes, and what stands beside the pointer.</summary>
    public IReadOnlyList<decimal?>? Across { get; init; }
    public IReadOnlyList<decimal?>? Sizes { get; init; }
    public IReadOnlyList<string>? Hints { get; init; }

    /// <summary>How the numbers of each axis are written. Two only when the measures cannot share one.</summary>
    public IReadOnlyList<ChartUnit> Units { get; init; } = [];

    public override string ToString() => JsonSerializer.Serialize(this, Json);

    public static ChartUnit Unit(ResultMeasure measure)
    {
        ArgumentNullException.ThrowIfNull(measure);
        return new ChartUnit(measure.Name, measure.Format == NumberFormat.Percent, measure.Format == NumberFormat.Currency ? string.IsNullOrWhiteSpace(measure.Currency) ? "€" : measure.Currency : null);
    }
}

public sealed record ChartUnit(string Name, bool Percent, string? Sign)
{
    public bool Shares(ChartUnit other) => other is not null && Percent == other.Percent && Sign == other.Sign;
}

/// <param name="Texts">The values as people read them.</param>
public sealed record ChartSeries(string Name, IReadOnlyList<decimal?> Values, IReadOnlyList<string> Texts)
{
    /// <summary>Drawn as a line in a combination.</summary>
    public bool Line { get; init; }

    /// <summary>The other period: the same colour as the one before it, but pale.</summary>
    public bool Before { get; init; }

    /// <summary>Everything that has no colour of its own.</summary>
    public bool Rest { get; init; }

    /// <summary>Which of the two axes.</summary>
    public int Axis { get; init; }

    /// <summary>What a click on it means besides the label.</summary>
    public string? Point { get; init; }
}
