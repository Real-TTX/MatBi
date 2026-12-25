using MatBi.Core;
using MatBi.Core.Accounts;
using MatBi.Core.Ai;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Data;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace MatBi.Infrastructure.Ai;

/// <summary>The addresses of the known providers.</summary>
public static class AiPresets
{
    public const string Custom = "custom";

    public static IReadOnlyList<(string Id, string Name, string Url)> All { get; } =
    [
        ("openai", "OpenAI", "https://api.openai.com/v1"),
        ("mistral", "Mistral", "https://api.mistral.ai/v1"),
        ("openrouter", "OpenRouter", "https://openrouter.ai/api/v1"),
        ("deepseek", "DeepSeek", "https://api.deepseek.com"),
    ];

    /// <summary>The name for the log and the pages. An own server goes by its host: the log is read in every language.</summary>
    public static string Name(string preset, string url) =>
        All.FirstOrDefault(x => x.Id == preset).Name ?? (Uri.TryCreate(url, UriKind.Absolute, out var address) ? address.Host : url);
}

/// <param name="Provider">Who answers now, or null when nobody is connected.</param>
/// <param name="Relay">Whether MatAi is connected.</param>
/// <param name="Own">Whether an own provider is set up.</param>
public sealed record AiOverview(AiSettings Settings, string? Provider, string? Model, bool Relay, bool Own, long TokensThisMonth);

public sealed record AiProfileView(string Preset, string? Url, bool HasKey, string? Model, uint Version);

/// <param name="Key">Empty keeps the stored one.</param>
public sealed record AiProfileForm(string? Preset, string? Url, string? Key, bool RemoveKey, string? Model, uint Version);

public sealed record AiRunLine(long Id, AiAction Action, AiRunStatus Status, string? Person, string Provider, string Model, long Tokens, bool Estimated, DateTime StartDate)
{
    /// <summary>MatAi asked, and nobody here is the person it asked for.</summary>
    public bool Stranger => Person is null && Action == AiAction.Tool && Status == AiRunStatus.Refused;
}

public sealed record AiRunDetail(AiRunLine Line, string? Workspace, DateTime EndDate, string? Error, IReadOnlyList<string> Steps);

/// <summary>The administration of the AI: limits, the own provider, the log. The key never comes back out.</summary>
public sealed class AiAdminService(MatBiDbContext db, AiService ai, IAiRelay relay, IDataProtectionProvider protection, IHttpClientFactory http, TimeProvider clock)
{
    public async Task<AiOverview> OpenAsync(Person actor, CancellationToken cancel = default)
    {
        Check(actor);
        var now = clock.GetUtcNow().UtcDateTime;
        var month = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        var endpoint = await ai.EndpointAsync(cancel);
        return new AiOverview(await AiSettings.LoadAsync(db, cancel), endpoint?.Name, endpoint?.Model, await relay.FindAsync(cancel) is not null, await db.AiProfiles.AnyAsync(cancel),
            await AiService.TokensAsync(db.AiRuns.Where(x => x.StartDate >= month), cancel));
    }

    public Task SaveSettingsAsync(Person actor, AiSettings settings, CancellationToken cancel = default)
    {
        Check(actor);
        ArgumentNullException.ThrowIfNull(settings);
        var instruction = settings.Instruction?.Trim();
        if (instruction is { Length: > 4000 })
        {
            throw new RuleException("Rule.TooLong", "Instruction", 4000);
        }

        return (settings with
        {
            Instruction = string.IsNullOrEmpty(instruction) ? null : instruction,
            PersonDaily = Math.Max(0, settings.PersonDaily),
            PersonMonthly = Math.Max(0, settings.PersonMonthly),
            AllMonthly = Math.Max(0, settings.AllMonthly),
            PerMinute = Math.Max(0, settings.PerMinute),
            MaxTokens = Math.Clamp(settings.MaxTokens, 1000, 128_000),
            Timeout = Math.Clamp(settings.Timeout, 20, 900),
        }).SaveAsync(db, cancel);
    }

    public async Task<AiProfileView?> ProfileAsync(Person actor, CancellationToken cancel = default)
    {
        Check(actor);
        return await db.AiProfiles.Select(x => new AiProfileView(x.Preset, x.Preset == AiPresets.Custom ? x.Url : null, x.ProtectedKey != null, x.Model, x.Version)).FirstOrDefaultAsync(cancel);
    }

    /// <summary>Saves the own provider. A stored key belongs to its address: with another address it has to be typed again, so that it never goes to a server that somebody names later.</summary>
    public async Task SaveProfileAsync(Person actor, AiProfileForm form, CancellationToken cancel = default)
    {
        Check(actor);
        ArgumentNullException.ThrowIfNull(form);
        var known = AiPresets.All.FirstOrDefault(x => x.Id == form.Preset);
        var url = known.Url ?? form.Url?.Trim().TrimEnd('/');
        if (known.Id is null && form.Preset != AiPresets.Custom)
        {
            throw new RuleException("Rule.Choose", "Preset");
        }

        if (string.IsNullOrEmpty(url) || url.Length > 300 || !Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
        {
            throw new RuleException("Rule.Url", "Address");
        }

        var profile = await db.AiProfiles.FirstOrDefaultAsync(cancel);
        if (profile is null)
        {
            db.AiProfiles.Add(profile = new AiProfile());
        }
        else
        {
            db.Entry(profile).Property(x => x.Version).OriginalValue = form.Version;
        }

        var key = form.Key?.Trim();
        if (!string.IsNullOrEmpty(key))
        {
            profile.ProtectedKey = protection.CreateProtector(AiService.Purpose).Protect(key);
        }
        else if (form.RemoveKey)
        {
            profile.ProtectedKey = null;
        }
        else if (profile.ProtectedKey is not null && !string.Equals(profile.Url, url, StringComparison.OrdinalIgnoreCase))
        {
            throw new RuleException("Rule.AiKeyAgain", "Key");
        }

        var model = form.Model?.Trim();
        profile.Preset = form.Preset!;
        profile.Url = url;
        profile.Model = string.IsNullOrEmpty(model) ? null : model[..Math.Min(model.Length, 200)];
        await db.SaveAsync(cancel);
    }

    public Task RemoveProfileAsync(Person actor, CancellationToken cancel = default)
    {
        Check(actor);
        return db.AiProfiles.ExecuteDeleteAsync(cancel);
    }

    /// <summary>What the own provider offers, asked with the stored address and key.</summary>
    /// <exception cref="RuleException">The provider did not say.</exception>
    public async Task<IReadOnlyList<string>> ModelsAsync(Person actor, CancellationToken cancel = default)
    {
        Check(actor);
        var profile = await db.AiProfiles.AsNoTracking().FirstOrDefaultAsync(cancel) ?? throw new NotFoundException();
        var (models, error) = await ChatCompletionsClient.ListModelsAsync(http.CreateClient(AiService.Client), profile.Url, ai.Open(profile.ProtectedKey), cancel);
        return models is null ? throw new RuleException("Rule.AiModels", "Model", error ?? "") : [.. models.Select(x => x.Id)];
    }

    /// <summary>Asks whoever answers now a short question.</summary>
    public Task<AiOutcome> TestAsync(Person actor, CancellationToken cancel = default)
    {
        Check(actor);
        return ai.AskAsync(actor, new AiCall(AiAction.Test,
            [AiMessage.System("You test a connection. Answer with one JSON object {\"message\": \"...\"} that says in a few words that you can be reached."), AiMessage.User("Are you there?")], "message"), cancel);
    }

    /// <summary>The last thousand calls.</summary>
    public async Task<IReadOnlyList<AiRunLine>> RunsAsync(Person actor, CancellationToken cancel = default)
    {
        Check(actor);
        return await Lines(db.AiRuns.OrderByDescending(x => x.StartDate).Take(1000)).ToListAsync(cancel);
    }

    public async Task<AiRunDetail> RunAsync(Person actor, long id, CancellationToken cancel = default)
    {
        Check(actor);
        var run = await db.AiRuns.AsNoTracking().Include(x => x.Steps).SingleOrDefaultAsync(x => x.Id == id, cancel) ?? throw new NotFoundException();
        return new AiRunDetail(await Lines(db.AiRuns.Where(x => x.Id == id)).SingleAsync(cancel), await db.Workspaces.Where(x => x.Id == run.WorkspaceId).Select(x => x.Name).SingleOrDefaultAsync(cancel),
            run.EndDate, run.Error, [.. run.Steps.OrderBy(x => x.Number).Select(x => x.Text)]);
    }

    private IQueryable<AiRunLine> Lines(IQueryable<AiRun> runs) => runs.Select(x => new AiRunLine(x.Id, x.Action, x.Status, db.Accounts.Where(a => a.Id == x.AccountId).Select(a => a.Name).FirstOrDefault(),
        x.Provider, x.Model, (long)x.PromptTokens + x.CompletionTokens, x.Estimated, x.StartDate));

    private static void Check(Person actor)
    {
        ArgumentNullException.ThrowIfNull(actor);
        actor.Demand(Right.ManageAi);
    }
}
