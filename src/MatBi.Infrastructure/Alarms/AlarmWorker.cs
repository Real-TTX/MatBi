using MatBi.Core.Data;
using MatBi.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace MatBi.Infrastructure.Alarms;

/// <summary>Has the alarms look in the background, one after the other: those with new data, those whose time has come and those whose quiet hours are over.</summary>
internal sealed class AlarmWorker(IServiceScopeFactory scopes, TimeProvider clock, ILogger<AlarmWorker> log) : BackgroundService
{
    private readonly SemaphoreSlim _one = new(1);

    public override void Dispose()
    {
        _one.Dispose();
        base.Dispose();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // once after a start, because the last look may have been cut off; without a change nobody notices it
        await TryAsync(() => WithAsync(db => db.Alarms.Where(x => !x.Paused).ExecuteUpdateAsync(x => x.SetProperty(y => y.Due, true), stoppingToken)));
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(10));
        do
        {
            await TryAsync(() => CheckDueAsync(stoppingToken));
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    internal async Task CheckDueAsync(CancellationToken cancel)
    {
        await _one.WaitAsync(cancel); // two looks at the same time could both tell the same news
        try
        {
            var now = clock.GetUtcNow().UtcDateTime;
            foreach (var alarm in await WithAsync(db => db.Alarms.AsNoTracking().Where(x => !x.Paused && (x.Due || x.NextRunAt <= now || x.QuietEndsAt <= now)).OrderBy(x => x.Id).ToListAsync(cancel)))
            {
                // first the marks, then the look: data that arrives in between marks it again
                var next = alarm.NextRunAt <= now ? ScheduleRules.Next(alarm.Plan, now) : alarm.NextRunAt;
                if (await WithAsync(db => db.Alarms.Where(x => x.Id == alarm.Id && x.Version == alarm.Version)
                    .ExecuteUpdateAsync(x => x.SetProperty(y => y.Due, false).SetProperty(y => y.QuietEndsAt, (DateTime?)null).SetProperty(y => y.NextRunAt, next), cancel)) > 0)
                {
                    await TryAsync(() => LookAsync(alarm.Id, cancel));
                }
            }
        }
        finally
        {
            _one.Release();
        }
    }

    private async Task LookAsync(long alarm, CancellationToken cancel)
    {
        await using var scope = scopes.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<AlarmRunner>().CheckAsync(alarm, cancel);
    }

    private async Task<T> WithAsync<T>(Func<MatBiDbContext, Task<T>> work)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await work(scope.ServiceProvider.GetRequiredService<MatBiDbContext>());
    }

    /// <summary>An alarm that breaks does not keep the others from looking.</summary>
    private async Task TryAsync(Func<Task> work)
    {
        try
        {
            await work();
        }
        catch (DbUpdateConcurrencyException)
        {
            // somebody has just changed or deleted it; a changed one looks again by itself
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogError(ex, "An alarm could not be checked.");
        }
    }
}
