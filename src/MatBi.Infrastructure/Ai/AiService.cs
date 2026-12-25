using System.Globalization;
using System.Text.Json;
using MatBi.Core;
using MatBi.Core.Accounts;
using MatBi.Core.Ai;
using MatBi.Infrastructure.Data;
using MatBi.Infrastructure.Workspaces;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace MatBi.Infrastructure.Ai;

/// <summary>A place that answers like OpenAI: address, key and the model to ask.</summary>
public sealed record AiEndpoint(string Name, string Url, string Key, string Model);

/// <summary>The relay MatAi, when MatOS or the variables <c>MATAI_*</c> have connected it.</summary>
public interface IAiRelay
{
    Task<AiEndpoint?> FindAsync(CancellationToken cancel);
}

/// <param name="Field">The field that the JSON object of the answer has to have.</param>
/// <param name="Workspace">Where the question belongs. The person has to see the workspace.</param>
public sealed record AiCall(AiAction Action, IReadOnlyList<AiMessage> Messages, string Field, long? Workspace = null)
{
    /// <summary>The caller has checked the access already: somebody may see one dashboard and nothing else of the workspace.</summary>
    public bool Checked { get; init; }
}

/// <param name="Result">The JSON object, or null with a reason in <paramref name="Error"/>.</param>
public sealed record AiOutcome(long Run, AiRunStatus Status, JsonElement? Result, string? Error, string Provider, string Model);

/// <summary>
/// One call of the AI with the boundary around it: switched on, the limits (all checked before anything is sent), one JSON object as the answer, read leniently, at most two
/// reminders when it has another shape. Each call stands in the log, with its size and never with its content.
/// </summary>
public sealed class AiService(MatBiDbContext db, WorkspaceService workspaces, IAiRelay relay, IDataProtectionProvider protection, IHttpClientFactory http, TimeProvider clock, ILogger<AiService> log)
{
    internal const string Purpose = "MatBi.AiKey";
    internal const string Client = "ai";
    private const int Reminders = 2;

    /// <summary>Whether a page may offer the AI at all.</summary>
    public async Task<bool> IsAvailableAsync(CancellationToken cancel = default) => (await AiSettings.LoadAsync(db, cancel)).Enabled && await EndpointAsync(cancel) is not null;

    /// <summary>The own provider when it is complete, else the relay, else null.</summary>
    internal async Task<AiEndpoint?> EndpointAsync(CancellationToken cancel) =>
        await db.AiProfiles.AsNoTracking().FirstOrDefaultAsync(cancel) is { Model.Length: > 0 } own
            ? new AiEndpoint(AiPresets.Name(own.Preset, own.Url), own.Url, Open(own.ProtectedKey), own.Model)
            : await relay.FindAsync(cancel);

    public async Task<AiOutcome> AskAsync(Person person, AiCall call, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(person);
        ArgumentNullException.ThrowIfNull(call);
        if (call is { Workspace: { } workspace, Checked: false })
        {
            await workspaces.OpenAsync(person, workspace, cancel: cancel);
        }

        var settings = await AiSettings.LoadAsync(db, cancel);
        var run = new AiRun { Action = call.Action, AccountId = person.Id, WorkspaceId = call.Workspace, StartDate = clock.GetUtcNow().UtcDateTime };
        if (!settings.Enabled)
        {
            return await EndAsync(run, AiRunStatus.Refused, T("Ai.Off"));
        }

        if (await LimitAsync(settings, person.Id, run.StartDate, cancel) is { } limit)
        {
            return await EndAsync(run, AiRunStatus.Refused, limit);
        }

        if (await EndpointAsync(cancel) is not { } endpoint)
        {
            return await EndAsync(run, AiRunStatus.Refused, T("Ai.NotConnected"));
        }

        (run.Provider, run.Model) = (endpoint.Name, endpoint.Model);
        try
        {
            return await TalkAsync(run, endpoint, settings, call, cancel);
        }
        catch (OperationCanceledException)
        {
            return await EndAsync(run, AiRunStatus.Cancelled, T("Ai.Cancelled"));
        }
    }

    /// <summary>
    /// A question MatAi's agents have for MatBi: the other way round, with the same switch, the same limits and the same log. MatBi asks no model for it; what counts is the answer that the model
    /// over there has to read.
    /// </summary>
    /// <param name="workspace">Stands in the log when there was an answer.</param>
    /// <returns>The answer, or a sentence that says why there is none.</returns>
    public async Task<(bool Ok, string Text)> ToolAsync(Person person, string tool, long? workspace, Func<Task<string>> answer, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(person);
        ArgumentNullException.ThrowIfNull(answer);
        var settings = await AiSettings.LoadAsync(db, cancel);
        var run = new AiRun { Action = AiAction.Tool, AccountId = person.Id, Provider = "MatAi", Model = tool, StartDate = clock.GetUtcNow().UtcDateTime, Estimated = true };
        if ((settings.Enabled ? await LimitAsync(settings, person.Id, run.StartDate, cancel) : T("Ai.Off")) is { } refused)
        {
            await EndAsync(run, AiRunStatus.Refused, refused);
            return (false, refused);
        }

        try
        {
            var text = await answer();
            (run.PromptTokens, run.WorkspaceId) = (TokenEstimate.Of(text), workspace);
            Step(run, "← " + Size(text));
            await EndAsync(run, AiRunStatus.Done, null);
            return (true, text);
        }
        catch (Exception ex) when (ex is RuleException or NotFoundException or ForbiddenException)
        {
            var rule = ex as RuleException ?? new RuleException("Tool.NoWorkspace", null, workspace ?? 0);
            await EndAsync(run, AiRunStatus.Error, T(rule.Kept));
            return (false, T(rule.Key, [.. rule.Values]));
        }
        catch (OperationCanceledException)
        {
            await EndAsync(run, AiRunStatus.Cancelled, T("Ai.Cancelled"));
            throw;
        }
    }

    /// <summary>Somebody nobody knows has asked. That stands in the log too.</summary>
    public Task StrangerAsync(string tool, string why) =>
        EndAsync(new AiRun { Action = AiAction.Tool, Provider = "MatAi", Model = tool, StartDate = clock.GetUtcNow().UtcDateTime }, AiRunStatus.Refused, why);

    private async Task<AiOutcome> TalkAsync(AiRun run, AiEndpoint endpoint, AiSettings settings, AiCall call, CancellationToken cancel)
    {
        var messages = Prepare(call.Messages, settings.Instruction);
        Step(run, "→ " + string.Join(", ", messages.Select(x => $"{x.Role} {Size(x.Content)}")));
        for (var attempt = 0; ; attempt++)
        {
            var answer = await ChatCompletionsClient.CompleteAsync(http.CreateClient(Client), endpoint.Url, endpoint.Key, endpoint.Model,
                new AiRequest { Messages = messages, Json = true, MaxTokens = settings.MaxTokens }, settings.MaxTokens, message => log.LogWarning("{Message}", Hide(message, endpoint.Key)), cancel, settings.Timeout);
            var estimated = answer.PromptTokens == 0 && answer.CompletionTokens == 0;
            run.PromptTokens += estimated ? TokenEstimate.Of(messages) : answer.PromptTokens;
            run.CompletionTokens += estimated ? TokenEstimate.Of(answer.Text) : answer.CompletionTokens;
            run.Estimated |= estimated;
            run.Model = answer.Model ?? run.Model;
            if (!answer.Ok)
            {
                return await EndAsync(run, AiRunStatus.Error, Hide(answer.Error ?? T("Ai.NoAnswer"), endpoint.Key));
            }

            Step(run, "← " + Size(answer.Text) + (answer.Note is { Length: > 0 } note ? ", " + note : ""));
            // a model may put a small object into a sentence before the real one
            if (LenientJson.Objects(answer.Text).Take(4).Select(x => (JsonElement?)x).FirstOrDefault(x => x!.Value.TryGetProperty(call.Field, out _)) is { } found)
            {
                return await EndAsync(run, AiRunStatus.Done, null, found);
            }

            if (answer.Truncated || attempt >= Reminders)
            {
                return await EndAsync(run, AiRunStatus.Stuck, T(answer.Truncated ? "Ai.Truncated" : "Ai.WrongShape"));
            }

            messages.Add(AiMessage.Assistant(answer.Text ?? ""));
            messages.Add(AiMessage.User($"Answer with exactly ONE JSON object that has the field \"{call.Field}\", no other text, no Markdown."));
        }
    }

    /// <summary>The instruction of the house goes in front, and the wish for JSON into the last question: some models refuse JSON when only the instruction asks for it.</summary>
    internal static List<AiMessage> Prepare(IReadOnlyList<AiMessage> messages, string? instruction)
    {
        var list = messages.ToList();
        if (!string.IsNullOrWhiteSpace(instruction))
        {
            list.Insert(0, AiMessage.System(instruction));
        }

        var last = list.FindLastIndex(x => x.Role == "user");
        if (last >= 0)
        {
            list[last] = new AiMessage { Role = "user", Content = list[last].Content + "\n\n(Answer with one JSON object, as described.)", Attachments = list[last].Attachments };
        }

        return list;
    }

    private async Task<string?> LimitAsync(AiSettings settings, long person, DateTime now, CancellationToken cancel)
    {
        var month = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        var own = db.AiRuns.Where(x => x.AccountId == person);
        if (settings.PerMinute > 0 && await own.CountAsync(x => x.StartDate > now.AddMinutes(-1) && x.Status != AiRunStatus.Refused, cancel) >= settings.PerMinute)
        {
            return T("Ai.Limit.Minute");
        }

        if (settings.PersonDaily > 0 && await TokensAsync(own.Where(x => x.StartDate >= now.Date), cancel) >= settings.PersonDaily)
        {
            return T("Ai.Limit.Day");
        }

        if (settings.PersonMonthly > 0 && await TokensAsync(own.Where(x => x.StartDate >= month), cancel) >= settings.PersonMonthly)
        {
            return T("Ai.Limit.Month");
        }

        return settings.AllMonthly > 0 && await TokensAsync(db.AiRuns.Where(x => x.StartDate >= month), cancel) >= settings.AllMonthly ? T("Ai.Limit.All") : null;
    }

    internal static Task<long> TokensAsync(IQueryable<AiRun> runs, CancellationToken cancel) => runs.SumAsync(x => (long)x.PromptTokens + x.CompletionTokens, cancel);

    private async Task<AiOutcome> EndAsync(AiRun run, AiRunStatus status, string? error, JsonElement? result = null)
    {
        run.Status = status;
        run.Error = error is { Length: > 2000 } ? error[..2000] : error;
        run.EndDate = clock.GetUtcNow().UtcDateTime;
        db.AiRuns.Add(run);
        await db.SaveChangesAsync(CancellationToken.None); // what was used counts, even when the person has gone
        return new AiOutcome(run.Id, status, result, error, run.Provider, run.Model);
    }

    private static void Step(AiRun run, string text) => run.Steps.Add(new AiRunStep { Number = run.Steps.Count + 1, Text = text });

    private static string Size(string? text) => (text ?? "").Length.ToString("N0", CultureInfo.InvariantCulture) + " chars";

    private static string Hide(string text, string key) => key.Length == 0 ? text : text.Replace(key, "***", StringComparison.Ordinal);

    internal string Open(string? key) => key is null ? "" : protection.CreateProtector(Purpose).Unprotect(key);

    private static string T(string key, params object?[] values) => AiTexts.Get(key, values);
}

/// <summary>Reasons go to the page as a sentence in the language of the request.</summary>
internal static class AiTexts
{
    public static string Get(string key, params object?[] values) => TextCatalog.Get(Languages.Read(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName), key, values);
}
