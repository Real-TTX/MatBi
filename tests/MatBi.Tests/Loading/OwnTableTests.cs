using System.Net;
using MatBi.Core;
using MatBi.Core.Accounts;
using MatBi.Core.Data;
using MatBi.Core.Enums;
using MatBi.Core.Model;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Model;
using MatBi.Infrastructure.Tables;
using MatBi.Infrastructure.Workspaces;
using MatBi.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBi.Tests.Loading;

/// <summary>Tables filled by hand and the calendar.</summary>
public sealed class OwnTableTests(TestApp app) : IClassFixture<TestApp>
{
    [Fact]
    public void A_bridge_day_lies_between_a_holiday_and_a_weekend()
    {
        var bridge = CalendarRows.Of(new CalendarSettings(2026, 2029, "NW", "de")).Where(x => (bool)x[^1]!).Select(x => (DateOnly)x[0]!).ToHashSet();
        Assert.Contains(new DateOnly(2026, 5, 15), bridge); // the Friday after Ascension Day
        Assert.Contains(new DateOnly(2026, 1, 2), bridge);
        Assert.Contains(new DateOnly(2028, 5, 26), bridge);
        Assert.Contains(new DateOnly(2029, 4, 30), bridge); // Monday before the 1st of May
        Assert.DoesNotContain(new DateOnly(2026, 5, 1), bridge); // a holiday itself
        Assert.All(bridge, x => Assert.True(x.DayOfWeek is DayOfWeek.Monday or DayOfWeek.Friday));
    }

    [Fact]
    public void Holidays_follow_the_state_and_the_year()
    {
        Assert.Equal([new DateOnly(2024, 3, 31), new DateOnly(2025, 4, 20), new DateOnly(2026, 4, 5), new DateOnly(2038, 4, 25)], new[] { 2024, 2025, 2026, 2038 }.Select(Holidays.Easter));
        foreach (var (state, count) in new[] { ("", 9), ("BW", 12), ("BY", 12), ("BYK", 13), ("BE", 10), ("BB", 12), ("HB", 10), ("HH", 10), ("HE", 10), ("MV", 11), ("NI", 10), ("NW", 11), ("RP", 11), ("SL", 12), ("SN", 11), ("ST", 11), ("SH", 10), ("TH", 11) })
        {
            Assert.Equal((state, count), (state, Holidays.Of(2026, state).Count));
        }

        var saxony = Holidays.Of(2026, "SN");
        Assert.Equal(["Repentance", "GoodFriday", "Ascension", "WhitMonday"], new DateOnly[] { new(2026, 11, 18), new(2026, 4, 3), new(2026, 5, 14), new(2026, 5, 25) }.Select(x => saxony[x]));
        Assert.Equal("CorpusChristi", Holidays.Of(2026, "NW")[new DateOnly(2026, 6, 4)]);
        Assert.All(Holidays.States, x => Assert.Contains(new DateOnly(2017, 10, 31), Holidays.Of(2017, x).Keys));
        Assert.False(Holidays.Of(2016, "HH").ContainsKey(new DateOnly(2016, 10, 31)));
        Assert.False(Holidays.Of(2018, "BE").ContainsKey(new DateOnly(2018, 3, 8)));
        Assert.True(Holidays.Of(2025, "BE").ContainsKey(new DateOnly(2025, 5, 8)));
        Assert.Equal(9, Holidays.Of(2008, "").Count + (Holidays.Of(2008, "").ContainsKey(new DateOnly(2008, 5, 1)) ? 1 : 0)); // Ascension fell on 1 May
    }

    [SkippableFact]
    public async Task Rows_by_hand_are_written_changed_and_deleted()
    {
        TestApp.Need();
        var (person, workspace) = await MakeAsync();
        var table = await DoAsync(x => x.CreateAsync(person, workspace, "Ziele", null));
        Assert.Equal("Rule.NoColumns", (await Assert.ThrowsAsync<RuleException>(() => DoAsync(x => Nothing(x.SaveRowAsync(person, workspace, table, 0, new Dictionary<long, string?>(), Notation.German, null))))).Key);
        foreach (var (name, type) in new[] { ("Filiale", ColumnType.Text), ("Ziel", ColumnType.Decimal), ("Ab", ColumnType.Date), ("Aktiv", ColumnType.YesNo), ("Bons", ColumnType.Whole) })
        {
            await DoAsync(x => Nothing(x.AddColumnAsync(person, workspace, table, new ColumnForm(name, type, Notation.Automatic, 0))));
        }

        Assert.Equal("Rule.ColumnName", (await Assert.ThrowsAsync<RuleException>(() => DoAsync(x => Nothing(x.AddColumnAsync(person, workspace, table, new ColumnForm("ziel", ColumnType.Text, Notation.Automatic, 0)))))).Key);
        var columns = await LookAsync(x => x.ColumnsAsync(person, workspace, table));
        Dictionary<long, string?> Row(params string?[] texts) => columns.Zip(texts).ToDictionary(x => x.First.Id, x => x.Second);
        await DoAsync(x => Nothing(x.SaveRowAsync(person, workspace, table, 0, Row("Köln", "1.234,50", "2026-10-03", "true", "7"), Notation.German, null)));
        await DoAsync(x => Nothing(x.SaveRowAsync(person, workspace, table, 0, Row("Bonn", "1,234.50", "", "", null), Notation.English, null)));
        var rows = await LookAsync(x => x.RowsAsync(person, workspace, table, 1));
        Assert.Equal((2L, 2), (rows.Total, rows.Keys.Count));
        Assert.Equal(["Köln", 1234.5m, new DateOnly(2026, 10, 3), true, 7L], rows.Rows[0]);
        Assert.Equal(["Bonn", 1234.5m, null, null, null], rows.Rows[1]);

        foreach (var (texts, field, key) in new[] { (Row("x", "viel"), 1, "Rule.Value.Decimal"), (Row("x", "1", "morgen"), 2, "Rule.Value.Date"), (Row("x", null, null, null, "1,5"), 4, "Rule.Value.Whole") })
        {
            var error = await Assert.ThrowsAsync<RuleException>(() => DoAsync(x => Nothing(x.SaveRowAsync(person, workspace, table, 0, texts, Notation.German, null))));
            Assert.Equal((key, "v" + columns[field].Id), (error.Key, error.Field));
        }

        Assert.Equal("Rule.EmptyRow", (await Assert.ThrowsAsync<RuleException>(() => DoAsync(x => Nothing(x.SaveRowAsync(person, workspace, table, 0, Row(" "), Notation.German, null))))).Key);

        var row = await DoAsync(x => x.OpenRowAsync(person, workspace, table, rows.Keys[0]));
        await DoAsync(x => Nothing(x.SaveRowAsync(person, workspace, table, rows.Keys[0], Row("Köln", "2"), Notation.German, row.Version)));
        await Assert.ThrowsAsync<ConflictException>(() => DoAsync(x => Nothing(x.SaveRowAsync(person, workspace, table, rows.Keys[0], Row("Köln", "3"), Notation.German, row.Version))));

        // Another type writes the table anew: the rows keep their numbers, and the next one gets a fresh number.
        await LookAsync(x => Nothing(x.SaveColumnAsync(person, workspace, table, columns[1].Id, new ColumnForm("Ziel", ColumnType.Text, Notation.Automatic, columns[1].Version))));
        await DoAsync(x => Nothing(x.SaveRowAsync(person, workspace, table, 0, Row("Aachen"), Notation.German, null)));
        await DoAsync(x => Nothing(x.DeleteRowAsync(person, workspace, table, rows.Keys[0])));
        await Assert.ThrowsAsync<NotFoundException>(() => DoAsync(x => x.OpenRowAsync(person, workspace, table, rows.Keys[0])));
        await DoAsync(x => Nothing(x.DeleteColumnAsync(person, workspace, table, columns[4].Id)));
        await DoAsync(x => Nothing(x.AddColumnAsync(person, workspace, table, new ColumnForm("Neu", ColumnType.Text, Notation.Automatic, 0))));
        var after = await LookAsync(x => x.RowsAsync(person, workspace, table, 1));
        Assert.Equal((2L, 5), (after.Total, after.Columns.Count));
        Assert.Equal([rows.Keys[1], rows.Keys[1] + 1], after.Keys);
        Assert.Equal(["Bonn", "1234.50"], after.Rows[0].Take(2));
        Assert.All(after.Rows, x => Assert.Null(x[4]));
    }

    [SkippableFact]
    public async Task Rows_added_at_the_same_time_all_count()
    {
        TestApp.Need();
        var (person, workspace) = await MakeAsync();
        var table = await DoAsync(x => x.CreateAsync(person, workspace, "Zugleich", null));
        await DoAsync(x => Nothing(x.AddColumnAsync(person, workspace, table, new ColumnForm("A", ColumnType.Whole, Notation.Automatic, 0))));
        var column = (await LookAsync(x => x.ColumnsAsync(person, workspace, table)))[0].Id;
        await Task.WhenAll(Enumerable.Range(1, 8).Select(i => DoAsync(x => Nothing(x.SaveRowAsync(person, workspace, table, 0, new Dictionary<long, string?> { [column] = $"{i}" }, Notation.German, null)))));
        var rows = await LookAsync(x => x.RowsAsync(person, workspace, table, 1));
        Assert.Equal((8L, 8), (rows.Total, rows.Rows.Count));
    }

    [SkippableFact]
    public async Task A_calendar_has_a_row_a_day_and_keeps_the_names_of_its_columns()
    {
        TestApp.Need();
        var (person, workspace) = await MakeAsync();
        Assert.Equal(("Rule.Years", "ToYear"), await Assert.ThrowsAsync<RuleException>(() => DoAsync(x => x.SaveCalendarAsync(person, workspace, 0, new CalendarForm("K", null, 2026, 2025, "NW", "de", 0)))) is var years ? (years.Key, years.Field) : default);
        var table = await DoAsync(x => x.SaveCalendarAsync(person, workspace, 0, new CalendarForm("Kalender", null, 2024, 2026, "NW", "de", 0)));
        var view = await LookAsync(x => x.OpenAsync(person, workspace, table));
        Assert.Equal((366L + 365 + 365, 15), (view.Rows, view.Columns));
        var columns = await LookAsync(x => x.ColumnsAsync(person, workspace, table));
        Assert.Equal(["Datum", "Jahr", "Quartal"], columns.Take(3).Select(x => x.Name));
        var last = (await LookAsync(x => x.RowsAsync(person, workspace, table, 1, columns[0].Id, true))).Rows;
        Assert.Equal([new DateOnly(2026, 12, 31), 2026L, 4L, 12L, "Dezember", 31L, 4L, "Donnerstag", 53L, 2026L, false, false, null, true, false], last[0]);
        Assert.Equal([true, "1. Weihnachtstag", false, false], last[6].Skip(11));

        await LookAsync(x => Nothing(x.SaveColumnAsync(person, workspace, table, columns[0].Id, new ColumnForm("Tag im Jahr", null, Notation.Automatic, columns[0].Version))));
        await DoAsync(x => x.SaveCalendarAsync(person, workspace, table, new CalendarForm("Kalender", "Bayern", 2026, 2026, "BY", "en", view.Version)));
        await Assert.ThrowsAsync<ConflictException>(() => DoAsync(x => x.SaveCalendarAsync(person, workspace, table, new CalendarForm("Alt", null, 2026, 2026, "BY", "en", view.Version))));
        Assert.Equal((365L, "Tag im Jahr"), ((await LookAsync(x => x.OpenAsync(person, workspace, table))).Rows, (await LookAsync(x => x.ColumnsAsync(person, workspace, table)))[0].Name));
        Assert.Equal("Heilige Drei Könige", (await LookAsync(x => x.RowsAsync(person, workspace, table, 1))).Rows[5][12]);
        await Assert.ThrowsAsync<RuleException>(() => DoAsync(x => Nothing(x.DeleteColumnAsync(person, workspace, table, columns[1].Id))));
    }

    [SkippableFact]
    public async Task One_calendar_knows_the_holidays_of_several_states()
    {
        TestApp.Need();
        var (person, workspace) = await MakeAsync();
        CalendarForm Form(uint version, params string[] more) => new("Kalender", null, 2026, 2026, "NW", "de", version, more);
        Assert.Equal("Rule.Choose", (await Assert.ThrowsAsync<RuleException>(() => DoAsync(x => x.SaveCalendarAsync(person, workspace, 0, Form(0, "XX"))))).Key);
        var table = await DoAsync(x => x.SaveCalendarAsync(person, workspace, 0, Form(0, "BY", "NW", "BE"))); // its own state counts once
        var columns = await LookAsync(x => x.ColumnsAsync(person, workspace, table));
        Assert.Equal((23, "Feiertag (BE)", "Name des Feiertags (BE)", "Arbeitstag (BE)", "Brückentag (BE)", "Feiertag (BY)"), (columns.Count, columns[15].Name, columns[16].Name, columns[17].Name, columns[18].Name, columns[19].Name));

        // one row a day all the same: Epiphany is free in Bavaria, Women's Day in Berlin
        var days = (await LookAsync(x => x.RowsAsync(person, workspace, table, 1))).Rows;
        Assert.Equal([false, null, true, false, false, null, true, false, true, "Heilige Drei Könige", false, false], days[5].Skip(11));
        Assert.Equal(365, (await LookAsync(x => x.OpenAsync(person, workspace, table))).Rows);

        // another state joins and the others keep their columns; one that goes takes its columns along, unless something is made of them
        var kept = columns[19].Id;
        var version = await VersionAsync();
        await DoAsync(x => x.SaveCalendarAsync(person, workspace, table, Form(version, "BY", "SN")));
        columns = await LookAsync(x => x.ColumnsAsync(person, workspace, table));
        Assert.Equal((23, kept, "Feiertag (SN)"), (columns.Count, columns.Single(x => x.Name == "Feiertag (BY)").Id, columns[19].Name));
        await app.WithAsync(sp => sp.GetRequiredService<ModelService>().SaveMeasureAsync(person, workspace, 0, new MeasureForm("Tage in Bayern", null, MeasureKind.Formula, table, null, null, null, "sum(if([Arbeitstag (BY)], 1, 0))", NumberFormat.Plain, 0, null, 0)));
        version = await VersionAsync();
        var used = await Assert.ThrowsAsync<RuleException>(() => DoAsync(x => x.SaveCalendarAsync(person, workspace, table, Form(version, "SN"))));
        Assert.Equal(("Rule.InUse", "More", "Tage in Bayern"), (used.Key, used.Field, used.Values[0]));
        Assert.Equal(true, (await LookAsync(x => x.RowsAsync(person, workspace, table, 1))).Rows[5][15]);

        async Task<uint> VersionAsync() => (await LookAsync(x => x.OpenAsync(person, workspace, table))).Version;
    }

    [SkippableFact]
    public async Task Only_editors_of_the_workspace_change_own_tables()
    {
        TestApp.Need();
        var (owner, workspace) = await MakeAsync();
        var (other, elsewhere) = await MakeAsync();
        var table = await DoAsync(x => x.CreateAsync(owner, workspace, "Meine", null));
        await DoAsync(x => Nothing(x.AddColumnAsync(owner, workspace, table, new ColumnForm("A", ColumnType.Text, Notation.Automatic, 0))));
        var column = (await LookAsync(x => x.ColumnsAsync(owner, workspace, table)))[0].Id;
        var texts = new Dictionary<long, string?> { [column] = "x" };
        await DoAsync(x => Nothing(x.SaveRowAsync(owner, workspace, table, 0, texts, Notation.German, null)));
        var reader = await app.PersonAsync("Reader8");
        await app.WithAsync(sp => sp.GetRequiredService<WorkspaceService>().ShareAsync(owner, workspace, "p" + reader.Id, WorkspaceLevel.View));
        var calendar = new CalendarForm("K", null, 2026, 2026, "", "de", 0);
        await Assert.ThrowsAsync<ForbiddenException>(() => DoAsync(x => x.CreateAsync(reader, workspace, "Y", null)));
        await Assert.ThrowsAsync<ForbiddenException>(() => DoAsync(x => x.SaveCalendarAsync(reader, workspace, 0, calendar)));
        await Assert.ThrowsAsync<ForbiddenException>(() => DoAsync(x => Nothing(x.SaveRowAsync(reader, workspace, table, 0, texts, Notation.German, null))));
        await Assert.ThrowsAsync<ForbiddenException>(() => DoAsync(x => Nothing(x.DeleteRowAsync(reader, workspace, table, 1))));
        await Assert.ThrowsAsync<ForbiddenException>(() => DoAsync(x => Nothing(x.DeleteColumnAsync(reader, workspace, table, column))));
        await Assert.ThrowsAsync<NotFoundException>(() => DoAsync(x => x.OpenRowAsync(other, elsewhere, table, 1)));
        await Assert.ThrowsAsync<NotFoundException>(() => DoAsync(x => Nothing(x.SaveRowAsync(other, elsewhere, table, 0, texts, Notation.German, null))));
        await Assert.ThrowsAsync<NotFoundException>(() => DoAsync(x => Nothing(x.AddColumnAsync(other, elsewhere, table, new ColumnForm("B", ColumnType.Text, Notation.Automatic, 0)))));
        await Assert.ThrowsAsync<NotFoundException>(() => DoAsync(x => x.SaveCalendarAsync(owner, workspace, table, calendar))); // not a calendar

        foreach (var (person, status) in new[] { (owner, HttpStatusCode.OK), (reader, HttpStatusCode.Forbidden) })
        {
            using var browser = await app.SignInAsync(person.Email);
            foreach (var page in (string[])["new", "calendar", $"{table}/rows/new", $"{table}/rows/1", $"{table}/columns/new", $"{table}/columns/{column}"])
            {
                Assert.Equal((page, status), (page, (await browser.GetAsync(new Uri($"/w/{workspace}/tables/{page}", UriKind.Relative))).StatusCode));
            }

            Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync(new Uri($"/w/{workspace}/tables/{table}", UriKind.Relative))).StatusCode);
        }
    }

    private async Task<(Person Person, long Workspace)> MakeAsync()
    {
        var person = await app.PersonAsync("O" + Guid.NewGuid().ToString("N")[..8], AppRole.Creator);
        return (person, await app.WithAsync(sp => sp.GetRequiredService<WorkspaceService>().CreateAsync(person, new WorkspaceForm("Own", null, "#6d5df6", false, 0))));
    }

    private static async Task<int> Nothing(Task work)
    {
        await work;
        return 0;
    }

    private Task<T> DoAsync<T>(Func<OwnTableService, Task<T>> work) => app.WithAsync(sp => work(sp.GetRequiredService<OwnTableService>()));

    private Task<T> LookAsync<T>(Func<TableService, Task<T>> work) => app.WithAsync(sp => work(sp.GetRequiredService<TableService>()));
}
