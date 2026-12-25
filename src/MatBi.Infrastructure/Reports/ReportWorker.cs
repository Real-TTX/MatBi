using System.Threading.Channels;
using MatBi.Core;
using MatBi.Core.Data;
using MatBi.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace MatBi.Infrastructure.Reports;

/// <summary>Writes the reports in the background, one after the other: those whose time has come and those somebody wants to have now.</summary>
internal sealed class ReportWorker(IServiceScopeFactory scopes, TimeProvider clock, ILogger<ReportWorker> log) : BackgroundService
{
    private readonly Channel<long> _waiting = Channel.CreateUnbounded<long>();

    /// <summary>Clears up before the first page answers, so that no new run is taken for an old one.</summary>
    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        await TryAsync(() => RecoverAsync(cancellationToken));
        await base.StartAsync(cancellationToken);
    }

    /// <summary>Puts a run into the history and starts it as soon as those before it are through.</summary>
    /// <param name="onlyTo">Null: everybody on the list.</param>
    /// <param name="onlyDrive">Only the files in MatDrive, no mail.</param>
    public async Task<long> StartAsync(long report, long? onlyTo, CancellationToken cancel, bool onlyDrive = false)
    {
        await using var scope = scopes.CreateAsyncScope();
        var run = await scope.ServiceProvider.GetRequiredService<ReportRunner>().BeginAsync(report, onlyTo, onlyDrive, cancel);
        _waiting.Writer.TryWrite(run);
        return run;
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.WhenAll(WatchAsync(stoppingToken), WriteAsync(stoppingToken));

    /// <summary>Starts every report whose time has come. What was missed while MatBi was off goes out once.</summary>
    internal async Task StartDueAsync(CancellationToken cancel)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<MatBiDbContext>();
        var now = clock.GetUtcNow().UtcDateTime;
        foreach (var report in await db.Reports.AsNoTracking().Where(x => x.NextRunAt <= now && !x.Paused).OrderBy(x => x.NextRunAt).ToListAsync(cancel))
        {
            // the next time is written first: whatever happens to this run, nobody gets the mail twice
            var next = ScheduleRules.Next(report.Plan, now);
            if (await db.Reports.Where(x => x.Id == report.Id && x.NextRunAt == report.NextRunAt).ExecuteUpdateAsync(x => x.SetProperty(y => y.NextRunAt, next), cancel) > 0)
            {
                await StartAsync(report.Id, null, cancel);
            }
        }
    }

    /// <summary>One run from its beginning to its end.</summary>
    internal async Task RunAsync(long run, CancellationToken cancel)
    {
        string? error = null;
        var summaries = new Dictionary<string, string?>();
        try
        {
            foreach (var reader in await WithAsync(x => x.ReadersAsync(run, cancel)))
            {
                await WithAsync(async x =>
                {
                    await x.SendAsync(run, reader, summaries, cancel);
                    return true;
                });
            }

            await WithAsync(async x =>
            {
                await x.StoreAsync(run, cancel);
                return true;
            });
        }
        catch (RuleException ex)
        {
            error = ex.Kept;
        }
        catch (OperationCanceledException)
        {
            error = "Load.Interrupted";
        }
        catch (Exception ex)
        {
            log.LogError(ex, "The report run {Run} failed.", run);
            error = "Load.Unexpected";
        }

        await WithAsync(async x =>
        {
            await x.EndAsync(run, error);
            return true;
        });
    }

    private async Task<T> WithAsync<T>(Func<ReportRunner, Task<T>> work)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await work(scope.ServiceProvider.GetRequiredService<ReportRunner>());
    }

    private async Task WatchAsync(CancellationToken cancel)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(10));
        while (await timer.WaitForNextTickAsync(cancel))
        {
            await TryAsync(() => StartDueAsync(cancel));
        }
    }

    private async Task WriteAsync(CancellationToken cancel)
    {
        await foreach (var run in _waiting.Reader.ReadAllAsync(cancel))
        {
            await TryAsync(() => RunAsync(run, cancel));
        }
    }

    /// <summary>After a crash: runs that never ended have failed. They are not sent again, because some have the mail already.</summary>
    private async Task RecoverAsync(CancellationToken cancel)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<MatBiDbContext>();
        foreach (var run in await db.ReportRuns.IgnoreQueryFilters().Where(x => x.State == RunState.Running).Select(x => x.Id).ToListAsync(cancel))
        {
            await WithAsync(async x =>
            {
                await x.EndAsync(run, "Load.Interrupted");
                return true;
            });
        }
    }

    private async Task TryAsync(Func<Task> work)
    {
        try
        {
            await work();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning("The reports stopped for a moment: {Type}", ex.GetType().Name);
        }
    }
}
