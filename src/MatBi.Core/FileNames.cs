using System.Globalization;

namespace MatBi.Core;

/// <summary>What a file is called that somebody takes away.</summary>
public static class FileNames
{
    /// <summary>The parts and the day, without signs a disk does not take.</summary>
    /// <param name="ending">Without the dot.</param>
    public static string Of(string ending, DateOnly day, params string[] parts)
    {
        var name = string.Join(" - ", parts.Append(day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Where(x => x.Length > 0));
        return new string([.. name.Select(x => char.IsControl(x) || "\\/:*?\"<>|".Contains(x, StringComparison.Ordinal) ? ' ' : x)]).Trim() + "." + ending;
    }
}
