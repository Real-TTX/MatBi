using MatBi.Core;
using MatBi.Core.Accounts;
using MatBi.Core.Data;
using MatBi.Core.Enums;
using MatBi.Core.Model;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Data;
using MatBi.Infrastructure.Model;
using MatBi.Infrastructure.Tables;
using MatBi.Infrastructure.Workspaces;
using MatBi.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBi.Tests.Model;

/// <summary>Whoever is limited to "Region = Nord" never gets a number of another region. The numbers of Nord and Süd are in <see cref="SalesWorld"/>.</summary>
public sealed class RightsTests(TestApp app) : IClassFixture<TestApp>
{
    [SkippableFact]
    public async Task A_rule_on_a_region_reaches_every_number()
    {
        TestApp.Need();
        var world = await SalesWorld.MakeAsync(app);
        var (north, nobody) = (await world.ReaderAsync("North"), await world.ReaderAsync("Nobody"));
        var ids = new[]
        {
            await world.MeasureAsync("Umsatz", MeasureKind.Sum, "Sales.Betrag"), await world.MeasureAsync("Verkäufe", MeasureKind.Count, table: "Sales"), await world.MeasureAsync("Kunden", MeasureKind.DistinctCount, "Sales.KundeNr"),
            await world.MeasureAsync("Ziel", MeasureKind.Sum, "Targets.Betrag"), await world.MeasureAsync("Kundschaft", MeasureKind.Count, table: "Customers"), await world.MeasureAsync("Regionen", MeasureKind.Count, table: "Regions"),
            await world.MeasureAsync("Kleinster", MeasureKind.Minimum, "Sales.Betrag"), await world.MeasureAsync("Schnitt", MeasureKind.Average, "Sales.Betrag"),
            await world.MeasureAsync("Preis", MeasureKind.Formula, table: "Sales", formula: "sum([Betrag]) / sum([Menge])"),
        };
        var share = await world.MeasureAsync("Erreichung", MeasureKind.Ratio, above: ids[0], below: ids[3]);
        var (region, customer, amount, date) = (await world.ColumnAsync("Regions.Name"), await world.ColumnAsync("Customers.Kunde"), await world.ColumnAsync("Sales.Betrag"), await world.ColumnAsync("Calendar.Date"));
        var month = new QueryDimension(date, TimeGranularity.Month);
        var queries = new List<DataQuery>
        {
            new() { Measures = ids }, new() { Measures = [ids[0], share], Dimensions = [new(region)], Total = true }, new() { Measures = [ids[0]], Dimensions = [new(customer)], Sort = new QuerySort(1, true), Limit = 1 },
            new() { Measures = [ids[0]], Dimensions = [new(customer)], Sort = new QuerySort(1, false) }, new() { Dimensions = [new(region)] }, new() { Dimensions = [new(customer)] }, new() { Dimensions = [new(amount)] },
            new() { Measures = [ids[0], ids[3]], Dimensions = [month] }, new() { Measures = [ids[1]], Filters = [new(customer, FilterKind.In, ["Bert"])] }, new() { Measures = [ids[0]], Filters = [new(region, FilterKind.In, ["Süd"])] },
            new() { Measures = [ids[0]], Filters = [new(region, FilterKind.NotIn, ["Nord"])] }, new() { Measures = [ids[1]], Filters = [new(amount, FilterKind.In, ["55", "22", "20"])] }, new() { Dimensions = [new(await world.ColumnAsync("Targets.Betrag"))] },
            new() { Measures = [ids[0]], Dimensions = [month], Period = new(date, PeriodKind.ThisYear), Compare = Compare.YearToDate, Total = true }, new() { Measures = [ids[0], ids[2]], Dimensions = [month], Compare = Compare.PreviousPeriod },
            new() { Measures = [ids[0]], Dimensions = [month], Period = new(date, PeriodKind.ThisYear), Compare = Compare.PreviousYear, Total = true }, new() { Measures = [ids[0]], Period = new(date, PeriodKind.ThisMonth), Compare = Compare.PreviousPeriod },
        };
        var before = await AllAsync(queries, north);
        Assert.Equal("415|10|3|650|3|2|10|41.5|19.7619", before[0]); // without a rule everybody sees everything

        // the rule lies two relationships away from the sales, and most of the queries do not name the region
        var rule = await RuleAsync(world, "Regions.Name", north, "Nord");
        Assert.Equal(["Customers", "Sales", "Targets"], (await app.WithAsync(sp => sp.GetRequiredService<RowRuleService>().OpenAsync(world.Owner, world.Workspace, rule))).Reaches);
        await CheckAsync();
        Assert.Equal(before, await AllAsync(queries, world.Owner)); // who edits sees all rows

        // the same with the rule in the middle, and with one on the sales themselves: the tables on the side of "one" are limited too
        await DeleteAsync(world, rule);
        rule = await RuleAsync(world, "Customers.Region", north, "1");
        await CheckAsync();
        await DeleteAsync(world, rule);
        await RuleAsync(world, "Sales.KundeNr", north, "10", "12");
        await CheckAsync();
        return;

        async Task CheckAsync()
        {
            var seen = await AllAsync(queries, north);
            Assert.Equal(
            [
                "318|7|2|150|2|1|10|45.4286|24.4615", "Nord|318|2.12;318|2.12", "Anna|205", "Cara|113;Anna|205", "Nord", "Anna;Cara", "10;11;33;40;44;80;100",
                "2024-02-01|100|-;2024-03-01|-|-", "0", "-", "-", "0", "50;100",
                "2026-01-01|11|11;2026-02-01|-|11;2026-03-01|77|88;88|88", "2024-02-01|100|1|-|-;2024-03-01|-|-|100|1",
                "2026-01-01|11|10;2026-02-01|-|40;2026-03-01|77|-;88|50", "77|-",
            ], seen.Select((x, i) => i is 7 or 14 ? string.Join(";", x.Split(';')[..2]) : x));
            Assert.All(await AllAsync(queries, nobody), x => Assert.Matches("^[0|;.-]*(2026-0[1-3]-01[-|0;]*)*$", x));

            var tables = await app.WithAsync(sp => sp.GetRequiredService<TableService>().ListAsync(north, world.Workspace));
            Assert.Equal([1096, 2, 1, 7, 2], tables.Select(x => x.Rows));
            var rows = await app.WithAsync(sp => sp.GetRequiredService<TableService>().RowsAsync(north, world.Workspace, tables[3].Id, 1, amount, true));
            Assert.Equal((7L, [100L, 80L, 44L, 40L, 33L, 11L, 10L]), (rows.Total, rows.Rows.Select(x => (long)x[2]!)), (x, y) => x.Item1 == y.Item1 && x.Item2.SequenceEqual(y.Item2));
            Assert.Equal((0L, 0), await app.WithAsync(async sp => await sp.GetRequiredService<TableService>().RowsAsync(nobody, world.Workspace, tables[3].Id, 1) is var none ? (none.Total, none.Rows.Count) : default));
            Assert.Equal(["Anna", "Cara"], await app.WithAsync(sp => sp.GetRequiredService<QueryService>().ValuesAsync(north, world.Workspace, customer)));
        }

        async Task<List<string>> AllAsync(List<DataQuery> all, Person who)
        {
            var lines = new List<string>();
            foreach (var query in all)
            {
                var result = await world.AskAsync(query, person: who);
                lines.Add(string.Join(";", SalesWorld.Lines(result).Concat(result.Total is { } total ? [SalesWorld.Line(total)] : [])));
            }

            return lines;
        }
    }

    [SkippableFact]
    public async Task Rules_add_up_and_never_open_a_table_by_accident()
    {
        TestApp.Need();
        var world = await SalesWorld.MakeAsync(app);
        var (reader, colleague, editor) = (await world.ReaderAsync("Reader"), await world.ReaderAsync("Colleague"), await world.ReaderAsync("Editor"));
        await app.WithAsync(async sp =>
        {
            var service = sp.GetRequiredService<WorkspaceService>();
            var line = (await service.AccessAsync(world.Owner, world.Workspace)).Single(x => x.Name == editor.Name);
            await service.ChangeAccessAsync(world.Owner, world.Workspace, line.Id, WorkspaceLevel.Edit, line.Version);
        });
        var group = await app.WithAsync(async sp =>
        {
            var db = sp.GetRequiredService<MatBiDbContext>();
            var made = new Group { Name = "G" + Guid.NewGuid().ToString("N")[..8], Members = [new GroupMember { AccountId = reader.Id }] };
            db.Groups.Add(made);
            await db.SaveChangesAsync();
            await sp.GetRequiredService<WorkspaceService>().ShareAsync(world.Owner, world.Workspace, "g" + made.Id, WorkspaceLevel.View);
            return made.Id;
        });
        var query = new DataQuery { Measures = [await world.MeasureAsync("Umsatz", MeasureKind.Sum, "Sales.Betrag")] };
        var first = await RuleAsync(world, "Regions.Name", reader, "Nord");
        var second = await RuleAsync(world, "Regions.Nr", "g" + group, "2");
        Assert.Equal(["415"], SalesWorld.Lines(await world.AskAsync(query, person: reader))); // Nord for the person, Süd for the group
        Assert.Equal(["-"], SalesWorld.Lines(await world.AskAsync(query, person: colleague)));
        await DeleteAsync(world, first);
        Assert.Equal(["97"], SalesWorld.Lines(await world.AskAsync(query, person: reader)));

        // the group goes, the rule stays and is met by nobody
        await app.WithAsync(sp => sp.GetRequiredService<MatBiDbContext>().Groups.Where(x => x.Id == group).ExecuteDeleteAsync());
        Assert.Equal(["-"], SalesWorld.Lines(await world.AskAsync(query, person: reader)));
        Assert.Null((await app.WithAsync(sp => sp.GetRequiredService<RowRuleService>().OpenAsync(world.Owner, world.Workspace, second))).Who);

        // nobody but those who manage takes away what the rights depend on
        var relationship = (await app.WithAsync(sp => sp.GetRequiredService<ModelService>().RelationshipsAsync(editor, world.Workspace))).Single(x => x.FromTable == "Sales" && x.ToTable == "Customers");
        await Assert.ThrowsAsync<ForbiddenException>(() => app.WithAsync(sp => sp.GetRequiredService<ModelService>().DeleteRelationshipAsync(editor, world.Workspace, relationship.Id)));
        var customers = await world.TableAsync("Customers");
        await Assert.ThrowsAsync<ForbiddenException>(() => app.WithAsync(sp => sp.GetRequiredService<TableService>().DeleteAsync(editor, world.Workspace, customers)));
        await Assert.ThrowsAsync<ForbiddenException>(() => app.WithAsync(sp => sp.GetRequiredService<RowRuleService>().ListAsync(editor, world.Workspace)));

        // a relationship that no longer works takes the answer with it
        await RuleAsync(world, "Regions.Name", reader, "Nord");
        await world.ReloadAsync("Customers", SalesWorld.Customers + "11;Bert;1\n");
        Assert.Equal("Query.Rights", (await Assert.ThrowsAsync<RuleException>(() => world.AskAsync(query, person: reader))).Key);
        var sales = await world.TableAsync("Sales");
        var page = await app.WithAsync(sp => sp.GetRequiredService<TableService>().RowsAsync(reader, world.Workspace, sales, 1));
        Assert.Equal(("Query.Rights", 0L, 0), (page.Problem, page.Total, page.Rows.Count));
        Assert.Equal(0, (await app.WithAsync(sp => sp.GetRequiredService<TableService>().OpenAsync(reader, world.Workspace, sales))).Rows);

        // the column of the rule comes back as another type
        await world.ReloadAsync("Customers", SalesWorld.Customers);
        await world.ReloadAsync("Regions", "Nr;Name\n1;5\n2;6\n");
        Assert.Equal(["-"], SalesWorld.Lines(await world.AskAsync(query, person: reader)));
    }

    [SkippableFact]
    public async Task Hidden_columns_and_calculated_tables_stay_closed()
    {
        TestApp.Need();
        var world = await SalesWorld.MakeAsync(app);
        var north = await world.ReaderAsync("North");
        var (sales, region, kunde) = (await world.MeasureAsync("Umsatz", MeasureKind.Sum, "Sales.Betrag"), await world.ColumnAsync("Regions.Name"), await world.ColumnAsync("Customers.Kunde"));
        var years = new DataQuery { Measures = [sales], Dimensions = [new(await world.ColumnAsync("Sales.Datum"), TimeGranularity.Year), new(kunde)] };
        var table = await app.WithAsync(sp => sp.GetRequiredService<CalculatedTableService>().SaveAsync(world.Owner, world.Workspace, 0, new CalculatedForm("Jahre", null, years, 0)));
        var best = await world.MeasureAsync("Bestes", MeasureKind.Maximum, "Jahre.Umsatz");
        var name = await world.ColumnAsync("Jahre.Kunde");
        Assert.Equal(["100"], SalesWorld.Lines(await world.AskAsync(new DataQuery { Measures = [best] }, person: north)));

        // the first rule closes it, although neither the region nor its table is named anywhere in it
        await RuleAsync(world, "Regions.Name", north, "Nord");
        await ClosedAsync();
        await app.WithAsync(sp => sp.GetRequiredService<CalculatedTableService>().ReleaseAsync(world.Owner, world.Workspace, table, true));
        Assert.Equal(["100"], SalesWorld.Lines(await world.AskAsync(new DataQuery { Measures = [best] }, person: north)));

        // a rule on one more table closes it again
        await RuleAsync(world, "Customers.Kunde", north, "Anna", "Bert");
        await ClosedAsync();
        await app.WithAsync(sp => sp.GetRequiredService<CalculatedTableService>().ReleaseAsync(world.Owner, world.Workspace, table, true));
        Assert.Equal(["205"], SalesWorld.Lines(await world.AskAsync(new DataQuery { Measures = [sales] }, person: north))); // only Anna is in Nord and in the second rule

        var customers = await world.TableAsync("Customers");
        // a hidden column is not there: no dimension, no filter, no period, no sorting, no name, and not in the table made of it either
        var view = (await app.WithAsync(sp => sp.GetRequiredService<TableService>().ColumnsAsync(world.Owner, world.Workspace, customers))).Single(x => x.Id == kunde);
        await app.WithAsync(sp => sp.GetRequiredService<TableService>().SaveColumnAsync(world.Owner, world.Workspace, customers, kunde, new ColumnForm("Geheim", null, Notation.Automatic, view.Version, true)));
        foreach (var query in new DataQuery[]
        {
            new() { Dimensions = [new(kunde)] }, new() { Measures = [sales], Filters = [new(kunde, FilterKind.In, ["Bert"])] }, new() { Measures = [sales], Period = new(kunde, PeriodKind.ThisYear) }, new() { Dimensions = [new(name)] },
        })
        {
            var error = await Assert.ThrowsAsync<RuleException>(() => world.AskAsync(query, person: north));
            Assert.Equal(("Query.Unknown", 0), (error.Key, error.Values.Count));
        }

        Assert.Equal(["Nr", "Region"], (await app.WithAsync(sp => sp.GetRequiredService<TableService>().ColumnsAsync(north, world.Workspace, customers))).Select(x => x.Name));
        Assert.Equal(2, (await app.WithAsync(sp => sp.GetRequiredService<TableService>().RowsAsync(north, world.Workspace, customers, 1, kunde))).Rows[0].Count);
        var catalog = await app.WithAsync(sp => sp.GetRequiredService<ModelService>().CatalogAsync(north, world.Workspace));
        Assert.DoesNotContain(catalog.Tables.SelectMany(x => x.Columns), x => x.Id == kunde || x.Id == name);
        Assert.All(catalog.Measures, x => Assert.Null(x.Formula));

        async Task ClosedAsync()
        {
            Assert.Equal("Query.Unknown", (await Assert.ThrowsAsync<RuleException>(() => world.AskAsync(new DataQuery { Measures = [best] }, person: north))).Key);
            await Assert.ThrowsAsync<NotFoundException>(() => app.WithAsync(sp => sp.GetRequiredService<TableService>().OpenAsync(north, world.Workspace, table)));
            await Assert.ThrowsAsync<NotFoundException>(() => app.WithAsync(sp => sp.GetRequiredService<TableService>().RowsAsync(north, world.Workspace, table, 1)));
            Assert.DoesNotContain(await app.WithAsync(sp => sp.GetRequiredService<TableService>().ListAsync(north, world.Workspace)), x => x.Id == table);
            Assert.DoesNotContain((await app.WithAsync(sp => sp.GetRequiredService<ModelService>().CatalogAsync(north, world.Workspace))).Measures, x => x.Id == best);
            Assert.True(region > 0);
        }
    }

    private Task<long> RuleAsync(SalesWorld world, string column, Person who, params string[] values) => RuleAsync(world, column, "p" + who.Id, values);

    private async Task<long> RuleAsync(SalesWorld world, string column, string who, params string[] values)
    {
        var form = new RowRuleForm(await world.ColumnAsync(column), who, values, 0);
        return await app.WithAsync(sp => sp.GetRequiredService<RowRuleService>().SaveAsync(world.Owner, world.Workspace, 0, form));
    }

    private Task DeleteAsync(SalesWorld world, long rule) => app.WithAsync(sp => sp.GetRequiredService<RowRuleService>().DeleteAsync(world.Owner, world.Workspace, rule));
}
