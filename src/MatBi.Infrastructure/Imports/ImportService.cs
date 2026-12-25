using MatBi.Core;
using MatBi.Core.Accounts;
using MatBi.Core.Data;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Accounts;
using MatBi.Infrastructure.Data;
using MatBi.Infrastructure.Sources;
using MatBi.Infrastructure.Workspaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace MatBi.Infrastructure.Imports;

/// <summary>A line of the history. <see cref="Error"/> is a text in the language of the person.</summary>
public sealed record RunView(long Id, RunState State, bool Scheduled, DateTime StartedAt, DateTime? EndedAt, long Rows, string? Error);

public sealed record ImportView(long Id, string Name, long SourceId, string SourceName, SourceKind SourceKind, long TableId, string TableName, string? Owner, ReadSettings Read, LoadMode Mode, string? NewBy,
    string? KeyBy, Plan Plan, DateTime? NextRunAt, uint Version, RunView? Last);

/// <summary>What the form of an import sends. The name of the table only counts for a new one.</summary>
public sealed record ImportForm(string? Name, long SourceId, string? TableName, ReadSettings Read, LoadMode Mode, string? NewBy, string? KeyBy, Plan Plan, uint Version);

/// <summary>Imports: what is read, when, and how it went. Only for those who may change the workspace.</summary>
public sealed class ImportService(MatBiDbContext db, WorkspaceService workspaces, DataSourceService sources, TimeProvider clock, IServiceProvider services)
{
    private readonly ImportWorker _worker = services.GetRequiredService<ImportWorker>();

    public async Task<IReadOnlyList<ImportView>> ListAsync(Person person, long workspace, CancellationToken cancel = default)
    {
        await workspaces.OpenAsync(person, workspace, WorkspaceLevel.Edit, cancel);
        return await ViewAsync(person, db.Imports.Where(x => x.WorkspaceId == workspace), cancel);
    }

    public async Task<ImportView> OpenAsync(Person person, long workspace, long id, CancellationToken cancel = default)
    {
        await workspaces.OpenAsync(person, workspace, WorkspaceLevel.Edit, cancel);
        return (await ViewAsync(person, db.Imports.Where(x => x.WorkspaceId == workspace && x.Id == id), cancel)).SingleOrDefault() ?? throw new NotFoundException();
    }

    /// <summary>Makes an import with its table (id 0) or changes one. The table of an import never changes.</summary>
    public async Task<long> SaveAsync(Person person, long workspace, long id, ImportForm form, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(person);
        ArgumentNullException.ThrowIfNull(form);
        await workspaces.OpenAsync(person, workspace, WorkspaceLevel.Edit, cancel);
        var import = id == 0 ? new Import { WorkspaceId = workspace } : await FindAsync(person, workspace, id, cancel);
        import.Name = AccountService.ReadName(form.Name, most: Limits.Name);
        import.OwnerId ??= person.Id;
        var kind = await db.DataSources.Where(x => x.WorkspaceId == workspace && x.Id == form.SourceId).Select(x => (SourceKind?)x.Kind).SingleOrDefaultAsync(cancel)
            ?? throw new RuleException("Rule.Choose", "SourceId");
        FillSchedule(import, form);
        if (import.DataSourceId != form.SourceId || kind == SourceKind.Drive)
        {
            import.State = null; // whatever has changed here, the next run reads everything
        }

        (import.DataSourceId, import.Read) = (form.SourceId, Check(kind, form.Read));
        import.Mode = kind == SourceKind.App ? LoadMode.All : Enum.IsDefined(form.Mode) ? form.Mode : throw new RuleException("Rule.Choose", "Mode"); // an app knows itself what has changed
        import.NewBy = import.Mode == LoadMode.All ? null : AccountService.ReadText(form.NewBy, "NewBy", Limits.ColumnName) ?? throw new RuleException("Rule.NewBy", "NewBy");
        import.KeyBy = import.Mode == LoadMode.All ? null : AccountService.ReadText(form.KeyBy, "KeyBy", Limits.ColumnName);
        if (id == 0)
        {
            import.DataTable = new DataTable { WorkspaceId = workspace, Name = AccountService.ReadName(string.IsNullOrWhiteSpace(form.TableName) ? form.Name : form.TableName, "TableName", Limits.Name), Kind = TableKind.Imported };
            db.Imports.Add(import);
        }
        else
        {
            db.Entry(import).Property(x => x.Version).OriginalValue = form.Version;
            import.Version = form.Version + 1;
        }

        await SaveTableNameAsync(db, "TableName", cancel);
        return import.Id;
    }

    /// <summary>The short way: a file comes in, and its rows are a table. Makes source, import and table and starts the first run.</summary>
    /// <returns>The import.</returns>
    public async Task<long> FromFileAsync(Person person, long workspace, string? fileName, Stream? file, CancellationToken cancel = default)
    {
        await workspaces.OpenAsync(person, workspace, WorkspaceLevel.Edit, cancel);
        var name = Path.GetFileNameWithoutExtension(fileName ?? "").Trim();
        name = name.Length == 0 ? "Import" : name.Length > Limits.Name - 6 ? name[..(Limits.Name - 6)] : name;
        var taken = await db.DataTables.Where(x => x.WorkspaceId == workspace).Select(x => x.Name).ToListAsync(cancel);
        name = Loading.RowReader.Free(name, taken.ToHashSet(StringComparer.OrdinalIgnoreCase));
        var source = await sources.SaveAsync(person, workspace, 0, new SourceForm(name, SourceKind.File, new SourceSettings(), null, 0, fileName, file), cancel);
        var id = await SaveAsync(person, workspace, 0, new ImportForm(name, source, name, new ReadSettings(), LoadMode.All, null, null, Plan.ByHand, 0), cancel);
        await _worker.StartAsync(id, false, cancel);
        return id;
    }

    /// <summary>Deletes the import. Its table stays with its rows.</summary>
    public async Task DeleteAsync(Person person, long workspace, long id, CancellationToken cancel = default)
    {
        var import = await FindAsync(person, workspace, id, cancel);
        if (await db.ImportRuns.AnyAsync(x => x.ImportId == id && x.State == RunState.Running, cancel))
        {
            throw new RuleException("Rule.ImportRuns");
        }

        db.Imports.Remove(import);
        await db.SaveAsync(cancel);
    }

    /// <summary>Starts a run in the background.</summary>
    public async Task<long> StartAsync(Person person, long workspace, long id, CancellationToken cancel = default)
    {
        await FindAsync(person, workspace, id, cancel);
        return await _worker.StartAsync(id, false, cancel);
    }

    /// <summary>Stops the run that is going on, if there is one.</summary>
    public async Task CancelAsync(Person person, long workspace, long id, CancellationToken cancel = default)
    {
        await FindAsync(person, workspace, id, cancel);
        if (await db.ImportRuns.Where(x => x.ImportId == id && x.State == RunState.Running).Select(x => (long?)x.Id).SingleOrDefaultAsync(cancel) is { } run)
        {
            _worker.Cancel(run);
        }
    }

    /// <summary>The last runs, the newest first.</summary>
    public async Task<IReadOnlyList<RunView>> RunsAsync(Person person, long workspace, long id, int most = 50, CancellationToken cancel = default)
    {
        await FindAsync(person, workspace, id, cancel);
        return [.. (await db.ImportRuns.AsNoTracking().Where(x => x.ImportId == id).OrderByDescending(x => x.Id).Take(most).ToListAsync(cancel)).Select(x => View(x, person.Language))];
    }

    internal static RunView View(ImportRun run, string language) => new(run.Id, run.State, run.Scheduled, run.StartedAt, run.EndedAt, run.Rows,
        run.Error is null ? null : TextCatalog.Get(language, run.Error, [.. run.ErrorValues]));

    /// <summary>Saves, and says it at the field when the workspace has a table with this name already.</summary>
    internal static async Task SaveTableNameAsync(MatBiDbContext db, string field, CancellationToken cancel)
    {
        try
        {
            await db.SaveAsync(cancel);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation, TableName: "DataTable" })
        {
            throw new RuleException("Rule.TableName", field);
        }
    }

    private async Task<Import> FindAsync(Person person, long workspace, long id, CancellationToken cancel)
    {
        await workspaces.OpenAsync(person, workspace, WorkspaceLevel.Edit, cancel);
        return await db.Imports.SingleOrDefaultAsync(x => x.WorkspaceId == workspace && x.Id == id, cancel) ?? throw new NotFoundException();
    }

    private async Task<IReadOnlyList<ImportView>> ViewAsync(Person person, IQueryable<Import> query, CancellationToken cancel)
    {
        var rows = await query.AsNoTracking().OrderBy(x => x.Name).ThenBy(x => x.Id)
            .Select(x => new { Import = x, Source = x.DataSource!.Name, x.DataSource.Kind, Table = x.DataTable!.Name, Owner = x.Owner!.Name, Last = x.Runs.OrderByDescending(r => r.Id).FirstOrDefault() })
            .ToListAsync(cancel);
        return [.. rows.Select(x => new ImportView(x.Import.Id, x.Import.Name, x.Import.DataSourceId, x.Source, x.Kind, x.Import.DataTableId, x.Table, x.Owner, x.Import.Read, x.Import.Mode, x.Import.NewBy,
            x.Import.KeyBy, x.Import.Plan, x.Import.NextRunAt, x.Import.Version, x.Last is null ? null : View(x.Last, person.Language)))];
    }

    private static ReadSettings Check(SourceKind kind, ReadSettings read)
    {
        static string? Text(string? value, string field, int most) => AccountService.ReadText(value, field, most);
        switch (kind)
        {
            case SourceKind.File or SourceKind.Drive:
                return new ReadSettings
                {
                    Sheet = Text(read.Sheet, "Sheet", 100),
                    Separator = string.IsNullOrEmpty(read.Separator) ? null : read.Separator is ";" or "," or "\t" or "|" ? read.Separator : throw new RuleException("Rule.Choose", "Separator"),
                    NoHeader = read.NoHeader,
                };
            case SourceKind.Web:
                return new ReadSettings { Path = Text(read.Path, "Path", 500) };
            case SourceKind.App:
                return new ReadSettings { Table = Text(read.Table, "Table", 60) ?? throw new RuleException("Load.NoTable", "Table") };
            default:
                var (table, query) = (Text(read.Table, "Table", 300), Text(read.Query, "Query", 20_000));
                return table is null && query is null ? throw new RuleException("Load.NoTable", "Table") : query is null ? new ReadSettings { Table = table } : new ReadSettings { Query = query };
        }
    }

    private void FillSchedule(Import import, ImportForm form)
    {
        var plan = ScheduleRules.Check(form.Plan, Schedule.ByHand, Schedule.Minutes, Schedule.Daily, Schedule.Weekly);
        (import.Schedule, import.EveryMinutes, import.TimeOfDay, import.Weekdays, import.TimeZone) = (plan.Kind, plan.EveryMinutes, plan.TimeOfDay, plan.Weekdays, plan.TimeZone);
        import.NextRunAt = ScheduleRules.Next(plan, clock.GetUtcNow().UtcDateTime);
    }
}
