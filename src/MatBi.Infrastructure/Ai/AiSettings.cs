using System.Text.Json;
using MatBi.Core.Instance;
using MatBi.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace MatBi.Infrastructure.Ai;

/// <summary>Whether the AI is on, what it should know about the house, and the limits that keep the costs in check. A limit of 0 means none. Kept as JSON in <see cref="SystemSetting.Ai"/>.</summary>
public sealed record AiSettings
{
    public bool Enabled { get; init; } = true;

    /// <summary>What every action gets to know, for example the branch and the words of the house.</summary>
    public string? Instruction { get; init; }

    /// <summary>Tokens one person may use per day.</summary>
    public int PersonDaily { get; init; } = 200_000;

    /// <summary>Tokens one person may use per month.</summary>
    public int PersonMonthly { get; init; } = 2_000_000;

    /// <summary>Tokens all people together may use per month.</summary>
    public int AllMonthly { get; init; } = 20_000_000;

    /// <summary>Calls one person may make per minute.</summary>
    public int PerMinute { get; init; } = 20;

    /// <summary>The longest answer. A model that thinks does it inside of this length, so it is generous.</summary>
    public int MaxTokens { get; init; } = 16_000;

    /// <summary>How long a call may take in seconds.</summary>
    public int Timeout { get; init; } = 280;

    internal static async Task<AiSettings> LoadAsync(MatBiDbContext db, CancellationToken cancel) =>
        await db.SystemSettings.Select(x => x.Ai).FirstOrDefaultAsync(cancel) is { Length: > 0 } json ? JsonSerializer.Deserialize<AiSettings>(json) ?? new AiSettings() : new AiSettings();

    internal async Task SaveAsync(MatBiDbContext db, CancellationToken cancel)
    {
        var row = await db.SystemSettings.FirstOrDefaultAsync(cancel);
        if (row is null)
        {
            db.SystemSettings.Add(row = new SystemSetting());
        }

        row.Ai = JsonSerializer.Serialize(this);
        await db.SaveChangesAsync(cancel);
    }
}
