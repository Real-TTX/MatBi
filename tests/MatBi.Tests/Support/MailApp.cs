using System.Collections.Concurrent;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Text;
using MatBi.Infrastructure.Mail;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using MimeKit;

namespace MatBi.Tests.Support;

/// <summary>The app with a mail server that lives in the test and passes nothing on, and with a clock that can be put forward.</summary>
public sealed class MailApp : TestApp
{
    internal FakeSmtp Smtp { get; } = new();

    internal MovedClock Clock { get; } = new();

    protected override IWebHostBuilder Extend(IWebHostBuilder host) => host
        .UseSetting("MAT_PUBLIC_URL", "https://bi.example.com")
        .ConfigureServices(services =>
        {
            services.AddSingleton(new MailSettings("127.0.0.1", Smtp.Port, null, null, "MatBi <bi@example.com>", "none"));
            services.AddSingleton<TimeProvider>(Clock);
        });

    /// <summary>Everything that stands in an Excel file, the names of its sheets too.</summary>
    internal static string Book(byte[] file)
    {
        using var zip = new ZipArchive(new MemoryStream(file));
        return string.Join("\n", zip.Entries.Where(x => x.FullName.StartsWith("xl/w", StringComparison.Ordinal)).Select(x =>
        {
            using var text = new StreamReader(x.Open());
            return text.ReadToEnd();
        }));
    }

    public override async Task DisposeAsync()
    {
        await base.DisposeAsync();
        Smtp.Dispose();
    }
}

/// <summary>The real time, moved by what the test says.</summary>
internal sealed class MovedClock : TimeProvider
{
    public TimeSpan Ahead { get; set; }

    public override DateTimeOffset GetUtcNow() => System.GetUtcNow() + Ahead;

    /// <summary>Puts the clock to a moment, given as UTC.</summary>
    public void Set(string utc) => Ahead = DateTimeOffset.Parse(utc, null, global::System.Globalization.DateTimeStyles.AssumeUniversal) - System.GetUtcNow();
}

/// <summary>Speaks as much SMTP as a client needs and keeps every mail.</summary>
internal sealed class FakeSmtp : IDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();
    private readonly ConcurrentQueue<(string To, MimeMessage Mail)> _mails = new();

    public FakeSmtp()
    {
        _listener.Start();
        _ = ListenAsync();
    }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    /// <summary>Addresses it does not know.</summary>
    public HashSet<string> Refused { get; } = [];

    public IReadOnlyList<MimeMessage> To(string email) => [.. _mails.Where(x => x.To == email).Select(x => x.Mail)];

    /// <summary>Waits until somebody has this many mails.</summary>
    public async Task<IReadOnlyList<MimeMessage>> WaitAsync(string email, int count = 1)
    {
        for (var i = 0; i < 300 && To(email).Count < count; i++)
        {
            await Task.Delay(100);
        }

        var mails = To(email);
        Assert.True(mails.Count == count, $"{email} has {mails.Count} mails, not {count}. All: {string.Join(", ", _mails.Select(x => $"{x.To}: {x.Mail.Subject}"))}");
        return mails;
    }

    public void Dispose()
    {
        _stop.Cancel();
        _listener.Dispose();
        _stop.Dispose();
    }

    private async Task ListenAsync()
    {
        try
        {
            while (true)
            {
                var client = await _listener.AcceptTcpClientAsync(_stop.Token);
                _ = TalkAsync(client);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or SocketException or ObjectDisposedException)
        {
            // the test is over
        }
    }

    private async Task TalkAsync(TcpClient client)
    {
        using var _ = client;
        using var stream = client.GetStream();
        using var reader = new StreamReader(stream, Encoding.Latin1);
        async Task SayAsync(string line) => await stream.WriteAsync(Encoding.ASCII.GetBytes(line + "\r\n"));
        await SayAsync("220 test");
        var to = "";
        while (await reader.ReadLineAsync() is { } line)
        {
            var command = line.Split(' ', ':')[0].ToUpperInvariant();
            if (command == "RCPT")
            {
                to = line[(line.IndexOf('<', StringComparison.Ordinal) + 1)..line.IndexOf('>', StringComparison.Ordinal)];
                await SayAsync(Refused.Contains(to) ? "550 nobody here" : "250 ok");
            }
            else if (command == "DATA")
            {
                await SayAsync("354 go on");
                var text = new StringBuilder();
                while (await reader.ReadLineAsync() is { } part && part != ".")
                {
                    text.Append(part.StartsWith('.') ? part[1..] : part).Append("\r\n");
                }

                _mails.Enqueue((to, await MimeMessage.LoadAsync(new MemoryStream(Encoding.Latin1.GetBytes(text.ToString())))));
                await SayAsync("250 ok");
            }
            else if (command == "QUIT")
            {
                await SayAsync("221 bye");
                return;
            }
            else
            {
                await SayAsync("250 ok");
            }
        }
    }
}
