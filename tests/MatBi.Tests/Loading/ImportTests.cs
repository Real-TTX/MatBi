using System.Globalization;
using System.Text;
using MatBi.Core;
using MatBi.Core.Configuration;
using MatBi.Core.Data;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Data;
using MatBi.Infrastructure.Loading;
using MatBi.Infrastructure.Workspaces;
using MatBi.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Npgsql;

namespace MatBi.Tests.Loading;

/// <summary>Every fault the old import had, and what a run promises: the new rows completely, or the old ones untouched.</summary>
public sealed class ImportTests(TestApp app) : IClassFixture<TestApp>
{
    [SkippableFact]
    public async Task A_second_and_a_third_run_replace_the_rows_and_keep_formulas_and_fixed_types()
    {
        TestApp.Need();
        var import = await ImportAsync("Stadt;Umsatz;Tag;Nummer\nKöln;1.234,56;31.12.2026;1\nBonn;7;1.1.2027;2\n");
        await RunAsync(import, RunState.Done, 2);
        Assert.Equal(1241.56m, await ScalarAsync<decimal>(import, "sum({Umsatz})"));
        Assert.Equal(new DateOnly(2027, 1, 1), await ScalarAsync<DateOnly>(import, "max({Tag})"));

        await app.WithAsync(async sp =>
        {
            var db = sp.GetRequiredService<MatBiDbContext>();
            var table = await db.DataTables.Include(x => x.Columns).SingleAsync(x => x.Id == import.Table);
            table.Columns.Add(new DataColumn { SourceName = "", Name = "Doppelt", Number = 50, Position = 50, Type = ColumnType.Decimal, Formula = "[Umsatz] * 2" });
            var number = table.Columns.Single(x => x.Name == "Nummer");
            (number.Type, number.TypeFixed, number.Name) = (ColumnType.Text, true, "Beleg");
            await db.SaveChangesAsync();
        });

        await WriteAsync(import, "Stadt;Umsatz;Tag;Nummer;Neu\nKöln;10,5;31.12.2026;1;ja\nBonn;7;1.1.2027;2;nein\nJena;1;2.1.2027;3;ja\n");
        await RunAsync(import, RunState.Done, 3);
        await RunAsync(import, RunState.Done, 3);

        var columns = await ColumnsAsync(import);
        Assert.Equal(["Stadt", "Umsatz", "Tag", "Beleg", "Doppelt", "Neu"], columns.Select(x => x.Name));
        Assert.Equal("[Umsatz] * 2", columns.Single(x => x.Name == "Doppelt").Formula);
        Assert.Equal(ColumnType.Text, columns.Single(x => x.Name == "Beleg").Type);
        Assert.Equal(ColumnType.YesNo, columns.Single(x => x.Name == "Neu").Type);
        Assert.Equal(18.5m, await ScalarAsync<decimal>(import, "sum({Umsatz})"));
        Assert.Equal("3", await ScalarAsync<string>(import, "max({Beleg})"));
        Assert.Equal(1, await PhysicalTablesAsync(import));
    }

    [SkippableFact]
    public async Task A_failed_run_keeps_the_rows_and_names_column_and_row()
    {
        TestApp.Need();
        var import = await ImportAsync("Name;Zahl\nA;1\nB;2\n");
        await RunAsync(import, RunState.Done, 2);
        await app.WithAsync(async sp =>
        {
            var db = sp.GetRequiredService<MatBiDbContext>();
            (await db.DataColumns.SingleAsync(x => x.DataTableId == import.Table && x.Name == "Zahl")).TypeFixed = true;
            await db.SaveChangesAsync();
        });

        await WriteAsync(import, "Name;Zahl;Extra\nA;5\nB;viel\n");
        var run = await RunAsync(import, RunState.Failed, 0);
        Assert.Equal("Load.DoesNotFit", run.Error);
        Assert.Equal(["Zahl", "3", "viel"], run.ErrorValues);
        Assert.Equal(["Name", "Zahl"], (await ColumnsAsync(import)).Select(x => x.Name));
        Assert.Equal(3m, await ScalarAsync<decimal>(import, "sum({Zahl})"));
        Assert.Equal(1, await PhysicalTablesAsync(import));

        await WriteAsync(import, "Name;Zahl\nA;1;2;3\n");
        Assert.Equal("Load.TooManyValues", (await RunAsync(import, RunState.Failed, 0)).Error);
        Assert.Equal(2L, await ScalarAsync<long>(import, "count(*)"));
    }

    [SkippableFact]
    public async Task A_cancelled_run_keeps_the_rows()
    {
        TestApp.Need();
        var import = await ImportAsync("Zahl\n1\n");
        await RunAsync(import, RunState.Done, 1);
        await WriteAsync(import, "Zahl\n" + string.Concat(Enumerable.Range(0, 50_000).Select(x => x + "\n")));
        using var stop = new CancellationTokenSource(TimeSpan.FromMilliseconds(5));
        var run = await app.WithAsync(async sp =>
        {
            var runner = sp.GetRequiredService<ImportRunner>();
            return await runner.WorkAsync(await runner.BeginAsync(import.Id, false, CancellationToken.None), stop.Token);
        });
        Assert.Equal(RunState.Cancelled, run.State);
        Assert.Equal(1L, await ScalarAsync<long>(import, "count(*)"));
        Assert.Equal(1, await PhysicalTablesAsync(import));
    }

    [SkippableFact]
    public async Task Two_hundred_columns_and_fifty_thousand_rows()
    {
        TestApp.Need();
        var wide = await ImportAsync(string.Join(';', Enumerable.Range(1, 200).Select(x => "S" + x)) + "\n" + string.Join(';', Enumerable.Range(1, 200)) + "\n");
        await RunAsync(wide, RunState.Done, 1);
        Assert.Equal(200, (await ColumnsAsync(wide)).Count);
        Assert.Equal(200L, await ScalarAsync<long>(wide, "max({S200})"));

        var text = new StringBuilder("Nr,Betrag,Text\n");
        for (var i = 1; i <= 50_000; i++)
        {
            text.Append(CultureInfo.InvariantCulture, $"{i},{i}.25,\"Zeile, {i}\"\n");
        }

        var tall = await ImportAsync(text.ToString());
        await RunAsync(tall, RunState.Done, 50_000);
        await RunAsync(tall, RunState.Done, 50_000);
        Assert.Equal(1_250_037_500m, await ScalarAsync<decimal>(tall, "sum({Betrag})"));
    }

    [SkippableFact]
    public async Task Only_new_rows_come_in_above_the_highest_value()
    {
        TestApp.Need();
        var import = await ImportAsync("Id;Wert\n1;10\n2;20\n", "Id");
        await RunAsync(import, RunState.Done, 2);
        await WriteAsync(import, "Id;Wert;Art\n1;99\n2;99\n3;30;x\n4;40;y\n");
        await RunAsync(import, RunState.Done, 2);
        await RunAsync(import, RunState.Done, 0);
        Assert.Equal(100m, await ScalarAsync<decimal>(import, "sum({Wert})"));
        Assert.Equal(2L, await ScalarAsync<long>(import, "count({Art})"));

        await WriteAsync(import, "Id;Wert;Art\n5;50;z\n6;kaputt;z\n");
        Assert.Equal("Load.DoesNotFit", (await RunAsync(import, RunState.Failed, 0)).Error);
        Assert.Equal(4L, await ScalarAsync<long>(import, "count(*)"));
        await WriteAsync(import, "Nr;Wert\n5;50\n");
        Assert.Equal("Load.NewByMissing", (await RunAsync(import, RunState.Failed, 0)).Error);
    }

    [SkippableFact]
    public async Task With_a_key_a_changed_row_replaces_the_one_before()
    {
        TestApp.Need();
        var import = await ImportAsync("Id;Stand;Wert\n1;01.01.2026;10\n2;01.01.2026;20\n2;02.01.2026;21\n;02.01.2026;5\n", "Stand", key: "Id");
        await RunAsync(import, RunState.Done, 3); // of two rows with one key the newer one stays
        Assert.Equal(36m, await ScalarAsync<decimal>(import, "sum({Wert})"));
        await WriteAsync(import, "Id;Stand;Wert\n1;01.01.2026;99\n2;03.01.2026;22\n3;03.01.2026;30\n;03.01.2026;6\n");
        await RunAsync(import, RunState.Done, 3);
        Assert.Equal(10m + 22 + 30 + 5 + 6, await ScalarAsync<decimal>(import, "sum({Wert})")); // rows without a key are only added
        Assert.Equal(5L, await app.WithAsync(sp => sp.GetRequiredService<MatBiDbContext>().DataTables.Where(x => x.Id == import.Table).Select(x => x.Rows).SingleAsync()));

        await WriteAsync(import, "Stand;Wert\n04.01.2026;1\n");
        Assert.Equal("Load.KeyMissing", (await RunAsync(import, RunState.Failed, 0)).Error);
        Assert.Equal(5L, await ScalarAsync<long>(import, "count(*)"));
    }

    [SkippableFact]
    public async Task A_column_that_is_gone_stays_empty_and_old_windows_files_are_read()
    {
        TestApp.Need();
        var import = await ImportAsync("Ort;Preis\nKöln;5\n", encoding: CodePagesEncodingProvider.Instance.GetEncoding(1252));
        await RunAsync(import, RunState.Done, 1);
        Assert.Equal("Köln", await ScalarAsync<string>(import, "max({Ort})"));
        await WriteAsync(import, "Ort;;ort\nBonn;1;2\n");
        await RunAsync(import, RunState.Done, 1);
        var columns = await ColumnsAsync(import);
        Assert.Equal(["Ort", "Preis", "B", "ort (2)"], columns.Select(x => x.Name));
        Assert.True(columns[1].Missing);
        Assert.Equal(0L, await ScalarAsync<long>(import, "count({Preis})"));
    }

    [SkippableFact]
    public async Task One_import_has_one_run_at_a_time()
    {
        TestApp.Need();
        var import = await ImportAsync("A\n1\n");
        await app.WithAsync(sp => sp.GetRequiredService<ImportRunner>().BeginAsync(import.Id, false, CancellationToken.None));
        var error = await Assert.ThrowsAsync<RuleException>(() => app.WithAsync(sp => sp.GetRequiredService<ImportRunner>().BeginAsync(import.Id, true, CancellationToken.None)));
        Assert.Equal("Rule.ImportRuns", error.Key);
    }

    private sealed record Made(long Id, long Table, string File);

    private Task<Made> ImportAsync(string csv, string? newBy = null, Encoding? encoding = null, string? key = null) => app.WithAsync(async sp =>
    {
        var person = await app.PersonAsync("P" + Guid.NewGuid().ToString("N")[..8], AppRole.Creator);
        var workspace = await sp.GetRequiredService<WorkspaceService>().CreateAsync(person, new WorkspaceForm("Data", null, "#6d5df6", false, 0));
        var folder = Directory.CreateDirectory(sp.GetRequiredService<IOptions<MatBiOptions>>().Value.FilesPath).FullName;
        var file = Path.Combine(folder, Guid.NewGuid().ToString("N"));
        await File.WriteAllTextAsync(file, csv, encoding ?? Encoding.UTF8);
        var db = sp.GetRequiredService<MatBiDbContext>();
        var import = new Import
        {
            WorkspaceId = workspace,
            Name = "Import",
            Mode = newBy is null ? LoadMode.All : LoadMode.OnlyNew,
            NewBy = newBy,
            KeyBy = key,
            DataSource = new DataSource { WorkspaceId = workspace, Name = "File", Kind = SourceKind.File, Settings = new SourceSettings { FileName = "a.csv", StoredFile = Path.GetFileName(file) } },
            DataTable = new DataTable { WorkspaceId = workspace, Name = "Table", Kind = TableKind.Imported },
        };
        db.Imports.Add(import);
        await db.SaveChangesAsync();
        return new Made(import.Id, import.DataTableId, file);
    });

    private static Task WriteAsync(Made import, string csv) => File.WriteAllTextAsync(import.File, csv);

    private async Task<ImportRun> RunAsync(Made import, RunState state, long rows)
    {
        var run = await app.WithAsync(async sp =>
        {
            var runner = sp.GetRequiredService<ImportRunner>();
            return await runner.WorkAsync(await runner.BeginAsync(import.Id, false, CancellationToken.None), CancellationToken.None);
        });
        Assert.True((state, rows) == (run.State, run.Rows), $"{run.State} {run.Rows} {run.Error} {string.Join(", ", run.ErrorValues)}");
        return run;
    }

    private Task<List<DataColumn>> ColumnsAsync(Made import) => app.WithAsync(sp =>
        sp.GetRequiredService<MatBiDbContext>().DataColumns.AsNoTracking().Where(x => x.DataTableId == import.Table).OrderBy(x => x.Position).ToListAsync());

    private Task<T> ScalarAsync<T>(Made import, string expression) => app.WithAsync(async sp =>
    {
        var db = sp.GetRequiredService<MatBiDbContext>();
        var table = await db.DataTables.AsNoTracking().Include(x => x.Columns).SingleAsync(x => x.Id == import.Table);
        var sql = table.Columns.Aggregate(expression, (x, column) => x.Replace("{" + column.Name + "}", TableStore.Column(column.Number), StringComparison.Ordinal));
        await using var connection = new NpgsqlConnection(db.Database.GetConnectionString());
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand($"select {sql} from {TableStore.Table(table.Physical!)}", connection);
        await using var reader = await command.ExecuteReaderAsync();
        await reader.ReadAsync();
        return reader.GetFieldValue<T>(0);
    });

    private Task<int> PhysicalTablesAsync(Made import) => app.WithAsync(sp =>
        sp.GetRequiredService<MatBiDbContext>().Database.SqlQueryRaw<int>("select count(*)::int as \"Value\" from pg_tables where schemaname = 'data' and tablename like {0}", $"t{import.Table}\\_%").SingleAsync());
}
