using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using MatBi.Core.Accounts;
using MatBi.Core.Instance;
using MatBi.Infrastructure.Data;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace MatBi.Infrastructure.Notices;

/// <summary>Where notifications go.</summary>
public sealed record NoticeTarget(Uri Url, string Token);

/// <summary>Finds the notification centre MatBi is connected with (the capability <c>notify</c>). Null: there is none, and nothing is kept for one.</summary>
public interface INoticeTargets
{
    Task<NoticeTarget?> FindAsync(CancellationToken cancel);
}

/// <summary>What is told, in the words of the capability <c>notify</c>.</summary>
internal sealed record NoticeBody(string? Title, string? Text, string? Severity, string? Link, string Key, string? Audience, string? To);

/// <summary>Puts notifications for one person into the queue. The row is written together with its cause; the worker hands it over.</summary>
public sealed class NoticeQueue(MatBiDbContext db, INoticeTargets targets, IDataProtectionProvider protection, TimeProvider clock)
{
    internal const string Purpose = "MatBi.Notice";
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    /// <summary>Something has begun for this person. The caller saves.</summary>
    /// <param name="key">The same thing has the same key, so it stands in the centre once.</param>
    /// <param name="link">An address people can open, or nothing.</param>
    internal Task BeginAsync(Person person, string key, string title, string text, string? link, CancellationToken cancel) =>
        AddAsync(new NoticeBody(Cut(title, 200), Cut(text, 2000), "warning", string.IsNullOrEmpty(link) ? null : link, key, "person", person.Email), cancel);

    /// <summary>It is over. The caller saves.</summary>
    internal Task EndAsync(string key, CancellationToken cancel) => AddAsync(new NoticeBody(null, null, null, null, key, null, null), cancel);

    private async Task AddAsync(NoticeBody body, CancellationToken cancel)
    {
        if (await targets.FindAsync(cancel) is null)
        {
            return;
        }

        var now = clock.GetUtcNow().UtcDateTime;
        db.Notices.RemoveRange(await db.Notices.Where(x => x.Key == body.Key).ToListAsync(cancel)); // what was not told yet is old news
        db.Notices.Add(new Notice { Key = body.Key, Over = body.Title is null, Content = protection.CreateProtector(Purpose).Protect(JsonSerializer.Serialize(body, Json)), CreateDate = now, NextAt = now });
    }

    private static string Cut(string text, int most) => text.Length > most ? text[..most] : text;
}

/// <summary>Hands over what lies in the queue, tries again when the centre does not answer, and gives up after a day.</summary>
public sealed class NoticeWorker(IServiceScopeFactory scopes, IHttpClientFactory http, INoticeTargets targets, IDataProtectionProvider protection, TimeProvider clock, ILogger<NoticeWorker> log) : BackgroundService
{
    internal const string Client = "matbi.notice";
    private const int MostAttempts = 10;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                while (await SendNextAsync(stoppingToken))
                {
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogWarning("The notifications could not be read: {Message}", ex.Message);
            }
        }
    }

    /// <returns>Whether there was one that could be handed over.</returns>
    internal async Task<bool> SendNextAsync(CancellationToken cancel)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<MatBiDbContext>();
        var now = clock.GetUtcNow().UtcDateTime;
        if (await db.Notices.Where(x => x.NextAt <= now).OrderBy(x => x.Id).FirstOrDefaultAsync(cancel) is not { } notice)
        {
            return false;
        }

        if (await targets.FindAsync(cancel) is not { } target)
        {
            await db.Notices.ExecuteDeleteAsync(cancel); // disconnected: nobody waits for them any more
            return false;
        }

        HttpStatusCode? status = null;
        try
        {
            var body = JsonSerializer.Deserialize<NoticeBody>(protection.CreateProtector(NoticeQueue.Purpose).Unprotect(notice.Content), NoticeQueue.Json)!;
            using var request = new HttpRequestMessage(HttpMethod.Post, notice.Over ? target.Url.AbsoluteUri.TrimEnd('/') + "/resolve" : target.Url.AbsoluteUri) { Content = JsonContent.Create(body, options: NoticeQueue.Json) };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", target.Token);
            using var response = await http.CreateClient(Client).SendAsync(request, cancel);
            status = response.StatusCode;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !cancel.IsCancellationRequested)
        {
            log.LogWarning("Notification {Id} was not handed over: {Message}", notice.Id, ex.Message);
        }

        var good = status is { } code && (int)code is >= 200 and < 300;
        if (good || status is HttpStatusCode.BadRequest or HttpStatusCode.NotFound || ++notice.Attempts >= MostAttempts)
        {
            db.Notices.Remove(notice);
            if (!good)
            {
                log.LogWarning("Notification {Id} was given up, the answer was {Status}.", notice.Id, status);
            }
        }
        else
        {
            notice.NextAt = now.AddMinutes(Math.Pow(2, notice.Attempts - 1));
        }

        try
        {
            await db.SaveChangesAsync(CancellationToken.None);
        }
        catch (DbUpdateConcurrencyException)
        {
            // newer news has replaced it in the meantime
        }

        return good || status is HttpStatusCode.BadRequest or HttpStatusCode.NotFound;
    }
}
