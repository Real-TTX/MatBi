namespace MatBi.Core.Enums;

/// <summary>Time bucketing for a date dimension (maps to SQL date_trunc units).</summary>
public enum TimeGranularity
{
    /// <summary>No bucketing — group by the raw dimension value.</summary>
    None = 0,
    Day = 1,
    Week = 2,
    Month = 3,
    Quarter = 4,
    Year = 5
}
