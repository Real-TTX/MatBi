using System.Collections.Concurrent;
using MatBi.Core;
using MatBi.Core.Configuration;
using MatBi.Core.Data;
using MatBi.Infrastructure.Data;
using MatBi.Infrastructure.Loading;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;

namespace MatBi.Infrastructure.Imports;

/// <summary>Runs the imports in the background: those somebody started and those whose time has come, two at the same moment.</summary>
internal sealed class ImportWorker(IServiceScopeFactory scopes, IOptions<MatBiOptions> options, TimeProvider clock, ILogger<ImportWorker> log) : BackgroundService
{
    private readonly ConcurrentDictionary<long, (CancellationTokenSource Stop, Task Work)> _running = new();
    private readonly SemaphoreSlim _places = new(2);

    /// <summary>Clears up before the first page answers, so that no new run is taken for an old one.</summary>
    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        await TryAsync(() => RecoverAsync(cancellationToken));
        await base.StartAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(10));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            await TryAsync(() => StartDueAsync(stoppingToken));
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);
        var running = _running.Values.ToList();
        running.ForEach(x => x.Stop.Cancel());
        await Task.WhenAll(running.Select(x => x.Work)).WaitAsync(cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }

    /// <summary>Starts a run in the background. It stands in the history at once.</summary>
    /// <exception cref="RuleException">The import is running already.</exception>
    public async Task<long> StartAsync(long import, bool scheduled, CancellationToken cancel)
    {
        await using var scope = scopes.CreateAsyncScope();
        var run = await scope.ServiceProvider.GetRequiredService<ImportRunner>().BeginAsync(import, scheduled, cancel);
        var stop = new CancellationTokenSource();
        var begin = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _running[run] = (stop, WorkAsync(run, begin.Task, stop.Token));
        begin.SetResult();
        return run;
    }

    public void Cancel(long run)
    {
        if (_running.TryGetValue(run, out var running))
        {
            running.Stop.Cancel();
        }
    }

    /// <summary>Starts every import whose time has come. What was missed while MatBi was off runs once.</summary>
    internal async Task StartDueAsync(CancellationToken cancel)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<MatBiDbContext>();
        var now = clock.GetUtcNow().UtcDateTime;
        foreach (var import in await db.Imports.AsNoTracking().Where(x => x.NextRunAt <= now).OrderBy(x => x.NextRunAt).ToListAsync(cancel))
        {
            // the next time is written first: whatever happens to this run, it does not start over and over
            var next = ScheduleRules.Next(import.Plan, now);
            if (await db.Imports.Where(x => x.Id == import.Id && x.NextRunAt == import.NextRunAt).ExecuteUpdateAsync(x => x.SetProperty(y => y.NextRunAt, next), cancel) == 0)
            {
                continue;
            }

            try
            {
                await StartAsync(import.Id, true, cancel);
            }
            catch (RuleException)
            {
                // the last run is not through yet, so this one is left out
            }
        }
    }

    /// <summary>After a crash: runs that never ended have failed, and what they had begun to write goes, with files nobody knows any more.</summary>
    internal async Task RecoverAsync(CancellationToken cancel)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<MatBiDbContext>();
        var runner = scope.ServiceProvider.GetRequiredService<ImportRunner>();
        foreach (var run in await db.ImportRuns.IgnoreQueryFilters().Where(x => x.State == RunState.Running).Select(x => x.Id).ToListAsync(cancel))
        {
            if (!_running.ContainsKey(run))
            {
                await runner.EndAsync(run, RunState.Failed, 0, new RuleException("Load.Interrupted"));
            }
        }

        if (!_running.IsEmpty)
        {
            return;
        }

        var known = (await db.DataTables.IgnoreQueryFilters().Where(x => x.Physical != null).Select(x => x.Physical!).ToListAsync(cancel)).ToHashSet();
        await using var connection = new NpgsqlConnection(db.Database.GetConnectionString());
        await connection.OpenAsync(cancel);
        foreach (var left in (await TableStore.AllAsync(connection, cancel)).Where(x => !known.Contains(x)))
        {
            await TableStore.RunAsync(connection, "drop table if exists " + TableStore.Table(left), cancel);
        }

        var files = (await db.DataSources.IgnoreQueryFilters().Where(x => x.Kind == SourceKind.File).Select(x => x.Settings).ToListAsync(cancel)).Select(x => x.StoredFile).ToHashSet();
        foreach (var file in Directory.Exists(options.Value.FilesPath) ? Directory.GetFiles(options.Value.FilesPath) : [])
        {
            if (!files.Contains(Path.GetFileName(file)) && File.GetLastWriteTimeUtc(file) < clock.GetUtcNow().UtcDateTime.AddDays(-1))
            {
                File.Delete(file);
            }
        }
    }

    private async Task WorkAsync(long run, Task begin, CancellationToken cancel)
    {
        await begin;
        await _places.WaitAsync(CancellationToken.None); // a cancelled run still needs its place for a moment, to write down its end
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<ImportRunner>().WorkAsync(run, cancel);
        }
        catch (Exception ex)
        {
            log.LogError("Run {Run} could not be ended: {Type}", run, ex.GetType().Name);
        }
        finally
        {
            _places.Release();
            _running.TryRemove(run, out _);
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
            log.LogWarning("The schedule of the imports stopped for a moment: {Type}", ex.GetType().Name);
        }
    }
}
