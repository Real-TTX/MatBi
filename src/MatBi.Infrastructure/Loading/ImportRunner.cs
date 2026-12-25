using System.Data.Common;
using MatBi.Core;
using MatBi.Core.Data;
using MatBi.Infrastructure.Data;
using MatBi.Infrastructure.Data.Configurations;
using MatBi.Infrastructure.Imports;
using MatBi.Infrastructure.Instance;
using MatBi.Infrastructure.Mail;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace MatBi.Infrastructure.Loading;

/// <summary>One run of an import, from the line in the history to its end.</summary>
internal sealed class ImportRunner(MatBiDbContext db, TableLoader loader, SourceOpener sources, MailQueue mails, InstanceService instance, TimeProvider clock, ILogger<ImportRunner> log)
{
    /// <summary>No run lasts longer.</summary>
    private static readonly TimeSpan Longest = TimeSpan.FromHours(2);

    /// <summary>Writes the run into the history. While it stands there as running, no second one can begin.</summary>
    /// <exception cref="RuleException">The import is running already.</exception>
    public async Task<long> BeginAsync(long import, bool scheduled, CancellationToken cancel)
    {
        var run = new ImportRun { ImportId = import, State = RunState.Running, Scheduled = scheduled, StartedAt = clock.GetUtcNow().UtcDateTime };
        db.ImportRuns.Add(run);
        try
        {
            await db.SaveChangesAsync(cancel);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { ConstraintName: ImportRunConfiguration.OneAtATime })
        {
            db.Entry(run).State = EntityState.Detached;
            throw new RuleException("Rule.ImportRuns");
        }

        return run.Id;
    }

    /// <summary>Does the work and writes down how it ended. Nothing it meets leaves this method.</summary>
    public async Task<ImportRun> WorkAsync(long id, CancellationToken cancel)
    {
        var (state, rows, error) = (RunState.Done, 0L, default(RuleException));
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(Longest);
        try
        {
            var import = await db.ImportRuns.AsNoTracking().Where(x => x.Id == id).Select(x => new { x.Scheduled, Import = x.Import!, Source = x.Import!.DataSource!, Loaded = x.Import!.DataTable!.Physical != null }).SingleAsync(limit.Token);
            await using var source = await sources.OpenAsync(import.Source, import.Import.Read, limit.Token);
            var stamp = (source as IStampedSource)?.Stamp;
            if (import is { Scheduled: true, Loaded: true } && stamp is not null && stamp == import.Import.State)
            {
                // the plan only looks whether the file is a new one: a look without a find is no line in the history
                await db.ImportRuns.Where(x => x.Id == id).ExecuteDeleteAsync(CancellationToken.None);
                return new ImportRun { Id = id, State = RunState.Done };
            }

            rows = await loader.LoadAsync(import.Import.DataTableId, source, import.Import is { Mode: LoadMode.OnlyNew, NewBy: { } newBy } ? new Growth(newBy, import.Import.KeyBy) : null, TimeZoneInfo.FindSystemTimeZoneById(import.Import.TimeZone), limit.Token);
            if (stamp is not null)
            {
                await db.Imports.Where(x => x.Id == import.Import.Id).ExecuteUpdateAsync(x => x.SetProperty(y => y.State, stamp), CancellationToken.None);
            }
        }
        catch (Exception) when (cancel.IsCancellationRequested)
        {
            state = RunState.Cancelled;
        }
        catch (Exception ex)
        {
            (state, error) = (RunState.Failed, limit.IsCancellationRequested ? new RuleException("Load.TooLong") : Explain(ex));
            // no message of a driver and no value goes into the log
            log.LogWarning("Run {Run} of an import failed: {Error} {Type}{Where}", id, error.Key, ex.GetType().Name, error.Key == "Load.Unexpected" ? "\n" + ex.StackTrace : "");
        }

        return await EndAsync(id, state, rows, error);
    }

    /// <summary>Writes the end into the history. The first failure of a scheduled import sends one mail to its owner, the next ones none until a run succeeds again.</summary>
    public async Task<ImportRun> EndAsync(long id, RunState state, long rows, RuleException? error)
    {
        db.ChangeTracker.Clear();
        var run = await db.ImportRuns.IgnoreQueryFilters().Include(x => x.Import!.Owner).Include(x => x.Import!.Workspace).SingleOrDefaultAsync(x => x.Id == id, CancellationToken.None);
        if (run is null)
        {
            return new ImportRun { Id = id, State = state }; // the import was deleted meanwhile
        }

        (run.State, run.Rows, run.EndedAt, run.Error) = (state, rows, clock.GetUtcNow().UtcDateTime, error?.Key);
        run.ErrorValues = [.. error?.Values.Select(x => Convert.ToString(x, System.Globalization.CultureInfo.InvariantCulture) ?? "") ?? []];
        var import = run.Import!;
        if (state == RunState.Done)
        {
            import.FailureMailedAt = null;
        }
        else if (state == RunState.Failed && run.Scheduled && import.FailureMailedAt is null && mails.CanSend && import.Owner is { Disabled: false } owner)
        {
            import.FailureMailedAt = run.EndedAt;
            var address = await instance.PublicUrlAsync();
            mails.Add(owner.Email, owner.Language, "ImportFailed", address is null ? "" : $"{address}/w/{import.WorkspaceId}/imports/{import.Id}", import.Name, import.Workspace!.Name,
                ImportService.View(run, owner.Language).Error ?? "");
        }

        await db.SaveChangesAsync(CancellationToken.None);
        return run;
    }

    internal static RuleException Explain(Exception ex) => ex switch
    {
        RuleException rule => rule,
        { InnerException: RuleException inner } => inner, // from the check of a web address, wrapped by the client
        PostgresException { SqlState: "55P03" } => new RuleException("Load.Busy"),
        PostgresException postgres => new RuleException("Load.Database", null, postgres.MessageText),
        Microsoft.Data.SqlClient.SqlException { Class: < 20, Number: > 0 } server => new RuleException("Load.Database", null, server.Message),
        MySqlConnector.MySqlException { ErrorCode: not MySqlConnector.MySqlErrorCode.UnableToConnectToHost } mysql => new RuleException("Load.Database", null, mysql.Message),
        DbException or HttpRequestException or IOException or TimeoutException => new RuleException("Load.NoAnswer"),
        _ => new RuleException("Load.Unexpected"),
    };
}
