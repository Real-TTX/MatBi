using System.Globalization;
using System.Net;
using System.Text;
using MatBi.Core;
using MatBi.Core.Accounts;
using MatBi.Core.Data;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Data;
using MatBi.Infrastructure.Imports;
using MatBi.Infrastructure.Tables;
using MatBi.Infrastructure.Workspaces;
using MatBi.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBi.Tests.Loading;

/// <summary>Looking at tables, changing their columns, and who may do which of it.</summary>
public sealed class TableTests(TestApp app) : IClassFixture<TestApp>
{
    [SkippableFact]
    public async Task Rows_come_in_pages_and_sorted()
    {
        TestApp.Need();
        var (person, workspace, _, table) = await MakeAsync("Nr;Wert\n" + string.Concat(Enumerable.Range(1, 120).Select(x => string.Create(CultureInfo.InvariantCulture, $"{x};{(x == 7 ? "" : 1000 - x)}\n"))));
        var first = await DoAsync(x => x.RowsAsync(person, workspace, table, 1));
        Assert.Equal((50, 120L, 1L), (first.Rows.Count, first.Total, (long)first.Rows[0][0]!));
        var last = await DoAsync(x => x.RowsAsync(person, workspace, table, 99, first.Columns[1].Id));
        Assert.Equal((3, 20), (last.Page, last.Rows.Count));
        Assert.Null(last.Rows[^1][1]); // empty values stand at the end
        Assert.Equal(999L, (await DoAsync(x => x.RowsAsync(person, workspace, table, 1, first.Columns[1].Id, true))).Rows[0][1]);
        Assert.Equal(1L, (await DoAsync(x => x.RowsAsync(person, workspace, table, 1, 987654))).Rows[0][0]); // a column of another table does not count
    }

    [SkippableFact]
    public async Task Another_type_changes_the_rows_or_nothing()
    {
        TestApp.Need();
        var (person, workspace, import, table) = await MakeAsync("Menge;Name\n1.234;a\n5.678;12\n");
        var columns = await ColumnsAsync(person, workspace, table);
        Assert.Equal(ColumnType.Text, columns[0].Type); // thousands or thousandths
        await DoAsync(x => Nothing(x.SaveColumnAsync(person, workspace, table, columns[0].Id, new ColumnForm("Stück", ColumnType.Whole, Notation.German, columns[0].Version))));
        var rows = await DoAsync(x => x.RowsAsync(person, workspace, table, 1));
        Assert.Equal([1234L, 5678L], rows.Rows.Select(x => x[0]));

        var error = await Assert.ThrowsAsync<RuleException>(() => DoAsync(x => Nothing(x.SaveColumnAsync(person, workspace, table, columns[1].Id, new ColumnForm("Name", ColumnType.Whole, Notation.Automatic, columns[1].Version)))));
        Assert.Equal(("Load.DoesNotFit", "Name", 1L, "a"), (error.Key, error.Values[0], error.Values[1], error.Values[2]));
        Assert.Equal(["a", "12"], (await DoAsync(x => x.RowsAsync(person, workspace, table, 1))).Rows.Select(x => x[1]));
        await Assert.ThrowsAsync<ConflictException>(() => DoAsync(x => Nothing(x.SaveColumnAsync(person, workspace, table, columns[0].Id, new ColumnForm("Alt", null, Notation.Automatic, columns[0].Version)))));
        Assert.Equal("Rule.ColumnName", (await Assert.ThrowsAsync<RuleException>(() => DoAsync(x => Nothing(x.SaveColumnAsync(person, workspace, table, columns[1].Id, new ColumnForm("stück", null, Notation.Automatic, columns[1].Version)))))).Key);

        await app.WithAsync(sp => sp.GetRequiredService<ImportService>().StartAsync(person, workspace, import));
        await EndAsync(person, workspace, import);
        var after = (await ColumnsAsync(person, workspace, table))[0];
        Assert.Equal(("Stück", "Menge", ColumnType.Whole, true), (after.Name, after.SourceName, after.Type, after.TypeFixed));
        Assert.Equal(1234L, (await DoAsync(x => x.RowsAsync(person, workspace, table, 1))).Rows[0][0]);
    }

    [SkippableFact]
    public async Task Readers_see_tables_and_change_nothing()
    {
        TestApp.Need();
        var (owner, workspace, import, table) = await MakeAsync("A;B\n1;2\n");
        var (_, foreignWorkspace, _, foreignTable) = await MakeAsync("A\n1\n");
        var (reader, stranger) = (await app.PersonAsync("Reader7"), await app.PersonAsync("Stranger7"));
        await app.WithAsync(sp => sp.GetRequiredService<WorkspaceService>().ShareAsync(owner, workspace, "p" + reader.Id, WorkspaceLevel.View));
        var column = (await ColumnsAsync(reader, workspace, table))[0];
        Assert.Null((await DoAsync(x => x.OpenAsync(reader, workspace, table))).ImportId);

        await Assert.ThrowsAsync<ForbiddenException>(() => DoAsync(x => Nothing(x.SaveColumnAsync(reader, workspace, table, column.Id, new ColumnForm("X", null, Notation.Automatic, column.Version)))));
        await Assert.ThrowsAsync<ForbiddenException>(() => DoAsync(x => Nothing(x.DeleteAsync(reader, workspace, table))));
        await Assert.ThrowsAsync<ForbiddenException>(() => app.WithAsync(sp => sp.GetRequiredService<ImportService>().StartAsync(reader, workspace, import)));
        await Assert.ThrowsAsync<NotFoundException>(() => DoAsync(x => x.RowsAsync(stranger, workspace, table, 1)));
        await Assert.ThrowsAsync<NotFoundException>(() => DoAsync(x => x.RowsAsync(owner, workspace, foreignTable, 1)));
        await Assert.ThrowsAsync<NotFoundException>(() => DoAsync(x => Nothing(x.DeleteAsync(owner, workspace, foreignTable))));

        using var browser = await app.SignInAsync(reader.Email);
        foreach (var (page, status) in ((string, HttpStatusCode)[])[("/tables", HttpStatusCode.OK), ($"/tables/{table}", HttpStatusCode.OK), ($"/tables/{table}/columns", HttpStatusCode.OK), ($"/tables/{foreignTable}", HttpStatusCode.NotFound),
            ($"/tables/{table}/settings", HttpStatusCode.Forbidden), ($"/tables/{table}/columns/{column.Id}", HttpStatusCode.Forbidden), ("/tables/file", HttpStatusCode.Forbidden), ("/sources", HttpStatusCode.Forbidden),
            ("/sources/new", HttpStatusCode.Forbidden), ("/imports", HttpStatusCode.Forbidden), ($"/imports/{import}", HttpStatusCode.Forbidden), ("/imports/new/edit", HttpStatusCode.Forbidden)])
        {
            Assert.Equal((page, status), (page, (await browser.GetAsync(new Uri($"/w/{workspace}{page}", UriKind.Relative))).StatusCode));
        }

        Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync(new Uri($"/w/{foreignWorkspace}/tables/{foreignTable}", UriKind.Relative))).StatusCode);
    }

    [SkippableFact]
    public async Task Deleting_a_table_takes_its_rows_and_its_import()
    {
        TestApp.Need();
        var (person, workspace, _, table) = await MakeAsync("A\n1\n");
        var physical = await app.WithAsync(sp => sp.GetRequiredService<MatBiDbContext>().DataTables.Where(x => x.Id == table).Select(x => x.Physical).SingleAsync());
        await DoAsync(x => Nothing(x.DeleteAsync(person, workspace, table)));
        Assert.Empty(await app.WithAsync(sp => sp.GetRequiredService<ImportService>().ListAsync(person, workspace)));
        Assert.Equal(0, await app.WithAsync(sp => sp.GetRequiredService<MatBiDbContext>().Database.SqlQueryRaw<int>("select count(*)::int as \"Value\" from pg_tables where tablename = {0}", physical!).SingleAsync()));
    }

    private async Task<(Person Person, long Workspace, long Import, long Table)> MakeAsync(string csv)
    {
        var person = await app.PersonAsync("U" + Guid.NewGuid().ToString("N")[..8], AppRole.Creator);
        var workspace = await app.WithAsync(sp => sp.GetRequiredService<WorkspaceService>().CreateAsync(person, new WorkspaceForm("Data", null, "#6d5df6", false, 0)));
        var import = await app.WithAsync(sp => sp.GetRequiredService<ImportService>().FromFileAsync(person, workspace, "Liste.csv", new MemoryStream(Encoding.UTF8.GetBytes(csv))));
        await EndAsync(person, workspace, import);
        return (person, workspace, import, (await app.WithAsync(sp => sp.GetRequiredService<ImportService>().OpenAsync(person, workspace, import))).TableId);
    }

    private async Task EndAsync(Person person, long workspace, long import)
    {
        for (var i = 0; i < 100; i++)
        {
            if ((await app.WithAsync(sp => sp.GetRequiredService<ImportService>().OpenAsync(person, workspace, import))).Last is { State: not RunState.Running } last)
            {
                Assert.Equal((RunState.Done, null), (last.State, last.Error));
                return;
            }

            await Task.Delay(100);
        }

        throw new TimeoutException();
    }

    private Task<IReadOnlyList<ColumnView>> ColumnsAsync(Person person, long workspace, long table) => DoAsync(x => x.ColumnsAsync(person, workspace, table));

    private static async Task<int> Nothing(Task work)
    {
        await work;
        return 0;
    }

    private Task<T> DoAsync<T>(Func<TableService, Task<T>> work) => app.WithAsync(sp => work(sp.GetRequiredService<TableService>()));
}
