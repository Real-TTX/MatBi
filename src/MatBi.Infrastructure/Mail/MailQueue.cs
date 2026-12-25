using System.Net;
using System.Text.Json;
using MailKit.Net.Smtp;
using MailKit.Security;
using MatBi.Core;
using MatBi.Core.Instance;
using MatBi.Core.Reports;
using MatBi.Infrastructure.Data;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using MimeKit;
using MimeKit.Text;

namespace MatBi.Infrastructure.Mail;

/// <summary>The mail server. The program reads it from the variables of MatSMTP; without a host MatBi sends no mail.</summary>
public sealed record MailSettings(string? Host, int Port, string? User, string? Password, string? From, string Tls)
{
    public bool CanSend => !string.IsNullOrEmpty(Host) && !string.IsNullOrEmpty(From);
}

/// <summary>Puts mails into the queue. The row is written together with its cause; the worker sends it.</summary>
public sealed class MailQueue(MatBiDbContext db, MailSettings settings, IDataProtectionProvider protection, TimeProvider clock)
{
    internal const string Purpose = "MatBi.Mail";

    public bool CanSend => settings.CanSend;

    /// <summary>A mail that goes out at once and not through the queue, so that whoever asks sees what is wrong.</summary>
    internal OutgoingMail Now(string to, MailContent content) => new()
    {
        To = to, Content = protection.CreateProtector(Purpose).Protect(JsonSerializer.Serialize(content)), CreateDate = clock.GetUtcNow().UtcDateTime,
    };

    /// <summary>Queues a mail with one button. The texts are <c>Mail.{name}.Subject</c>, <c>.Text</c> and <c>.Button</c>. The caller saves.</summary>
    internal void Add(string to, string language, string name, string link, params object[] values)
    {
        Add(to, new MailContent(TextCatalog.Get(language, $"Mail.{name}.Subject", values), TextCatalog.Get(language, $"Mail.{name}.Text", values), TextCatalog.Get(language, $"Mail.{name}.Button"), link));
    }

    /// <summary>Queues a mail that somebody else has written. The caller saves.</summary>
    /// <param name="files">What hangs on it.</param>
    internal OutgoingMail Add(string to, MailContent content, IReadOnlyList<MailFile>? files = null)
    {
        var (now, protector) = (clock.GetUtcNow().UtcDateTime, protection.CreateProtector(Purpose));
        var mail = new OutgoingMail { To = to, Content = protector.Protect(JsonSerializer.Serialize(content)), File = files is { Count: > 0 } ? protector.Protect(JsonSerializer.SerializeToUtf8Bytes(files)) : null, CreateDate = now, NextAt = now };
        db.OutgoingMails.Add(mail);
        return mail;
    }
}

/// <param name="Name">With its ending, which says what it is.</param>
internal sealed record MailFile(string Name, byte[] Bytes);

/// <param name="Link">Where the button leads. Empty: there is none.</param>
internal sealed record MailContent(string Subject, string Text, string Button, string Link)
{
    /// <summary>What stands between the text and the button, for programs without HTML and for the others.</summary>
    public string? MorePlain { get; init; }

    /// <summary>Whoever writes it has made every value in it safe.</summary>
    public string? MoreHtml { get; init; }

    public string Plain => string.Join("\n\n", new[] { Text, MorePlain, Link }.Where(x => !string.IsNullOrEmpty(x))) + "\n";

    public string Html => $"""
        <!DOCTYPE html><html><body style="font-family:sans-serif;color:#222;line-height:1.5"><p>{WebUtility.HtmlEncode(Text)}</p>{MoreHtml}{ButtonHtml}</body></html>
        """;

    /// <summary>Without a public address there is nothing to link to.</summary>
    private string ButtonHtml => Link.Length == 0 ? "" : $"""
        <p><a href="{WebUtility.HtmlEncode(Link)}" style="display:inline-block;padding:10px 18px;border-radius:8px;background:#6d5df6;color:#fff;text-decoration:none">{WebUtility.HtmlEncode(Button)}</a></p>
        """;
}

/// <summary>Sends what lies in the queue, tries again when the server does not answer, and gives up after a day.</summary>
public sealed class MailWorker(IServiceScopeFactory scopes, MailSettings settings, TimeProvider clock, ILogger<MailWorker> log) : BackgroundService
{
    private const int MostAttempts = 10;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!settings.CanSend)
        {
            return;
        }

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
                log.LogWarning("The mail queue could not be read: {Message}", ex.Message);
            }
        }
    }

    /// <returns>Whether there was one.</returns>
    internal async Task<bool> SendNextAsync(CancellationToken cancel)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<MatBiDbContext>();
        var now = clock.GetUtcNow().UtcDateTime;
        var mail = await db.OutgoingMails.Where(x => x.Error == null && x.NextAt <= now).OrderBy(x => x.NextAt).FirstOrDefaultAsync(cancel);
        if (mail is null)
        {
            return false;
        }

        try
        {
            await scope.ServiceProvider.GetRequiredService<MailSender>().SendAsync(mail, cancel);
            db.OutgoingMails.Remove(mail);
            await TellAsync(DeliveryState.Sent, null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancel.IsCancellationRequested)
        {
            mail.Attempts++;
            mail.NextAt = now.AddMinutes(Math.Pow(2, mail.Attempts));
            if (mail.Attempts >= MostAttempts || ex is SmtpCommandException { ErrorCode: SmtpErrorCode.RecipientNotAccepted, StatusCode: >= (SmtpStatusCode)500 })
            {
                (mail.Error, mail.Content, mail.File) = (ex.GetType().Name, null, null);
                await TellAsync(DeliveryState.Failed, "Report.NotDelivered");
            }

            log.LogWarning("Mail {Id} was not sent, attempt {Attempt}: {Message}", mail.Id, mail.Attempts, ex.Message);
        }

        await db.SaveChangesAsync(CancellationToken.None); // sent is sent, also when MatBi is just being stopped
        return true;

        Task TellAsync(DeliveryState state, string? error) => mail.ReportDeliveryId is not { } line ? Task.CompletedTask
            : db.ReportDeliveries.IgnoreQueryFilters().Where(x => x.Id == line).ExecuteUpdateAsync(x => x.SetProperty(y => y.State, state).SetProperty(y => y.Error, y => error ?? y.Error).SetProperty(y => y.At, now), CancellationToken.None);
    }
}

/// <summary>Hands one mail to the mail server.</summary>
public sealed class MailSender(MailSettings settings, IDataProtectionProvider protection)
{
    internal async Task SendAsync(OutgoingMail mail, CancellationToken cancel)
    {
        var protector = protection.CreateProtector(MailQueue.Purpose);
        var content = JsonSerializer.Deserialize<MailContent>(protector.Unprotect(mail.Content!))!;
        MimeEntity body = new MultipartAlternative { new TextPart(TextFormat.Plain) { Text = content.Plain }, new TextPart(TextFormat.Html) { Text = content.Html } };
        if (mail.File is not null)
        {
            var parts = new Multipart("mixed") { body };
            foreach (var file in JsonSerializer.Deserialize<IReadOnlyList<MailFile>>(protector.Unprotect(mail.File))!)
            {
                parts.Add(new MimePart("application", file.Name.EndsWith(".pdf", StringComparison.Ordinal) ? "pdf" : "vnd.openxmlformats-officedocument.spreadsheetml.sheet")
                {
                    Content = new MimeContent(new MemoryStream(file.Bytes)),
                    ContentDisposition = new ContentDisposition(ContentDisposition.Attachment),
                    ContentTransferEncoding = ContentEncoding.Base64,
                    FileName = file.Name,
                });
            }

            body = parts;
        }

        var from = MailboxAddress.Parse(settings.From!);
        using var message = new MimeMessage
        {
            Subject = content.Subject,
            MessageId = $"matbi-{mail.Id}-{mail.CreateDate.Ticks}@{from.Domain}", // the same for every attempt, so that a server can notice it
            Body = body,
        };
        message.From.Add(new MailboxAddress(string.IsNullOrEmpty(from.Name) ? "MatBi" : from.Name, from.Address));
        message.To.Add(MailboxAddress.Parse(mail.To));
        message.Headers.Add(HeaderId.AutoSubmitted, "auto-generated");
        using var client = new SmtpClient { Timeout = 20_000, CheckCertificateRevocation = false };
        await client.ConnectAsync(settings.Host!, settings.Port, settings.Tls switch { "tls" => SecureSocketOptions.SslOnConnect, "starttls" => SecureSocketOptions.StartTls, _ => SecureSocketOptions.None }, cancel);
        if (settings.User is not null)
        {
            await client.AuthenticateAsync(settings.User, settings.Password ?? "", cancel);
        }

        await client.SendAsync(message, cancel);
        await client.DisconnectAsync(true, cancel);
    }
}
