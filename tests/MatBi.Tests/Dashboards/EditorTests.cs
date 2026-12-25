using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using MatBi.Core.Dashboards;
using MatBi.Core.Enums;
using MatBi.Core.Model;
using MatBi.Infrastructure.Dashboards;
using MatBi.Infrastructure.Model;
using MatBi.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBi.Tests.Dashboards;

/// <summary>What the editor sends, and what the page answers.</summary>
public sealed partial class EditorTests(TestApp app) : IClassFixture<TestApp>
{
    [SkippableFact]
    public async Task A_draft_is_saved_with_its_revision_and_nobody_overwrites_another()
    {
        TestApp.Need();
        var (world, id, sum, region) = await BoardAsync();
        using var browser = await app.SignInAsync(world.Owner.Email);
        var edit = new Editor(browser, $"/w/{world.Workspace}/dashboards/{id}/edit");
        var (start, revision) = await edit.StartAsync();
        Assert.Equal((1, "Umsatz"), (revision, start.GetProperty("measures").GetProperty($"{sum}").GetProperty("name").GetString()));
        Assert.Equal(3, start.GetProperty("shapes").GetProperty("Number").GetProperty("w").GetInt32());

        var changed = Json(new DashboardTile { Id = "t1", Kind = TileKind.Ring, Measures = [sum], Rows = [new QueryDimension(region)] });
        Assert.Equal((HttpStatusCode.OK, 2), await edit.SaveAsync(changed, 1));
        Assert.Equal((HttpStatusCode.Conflict, 0), await edit.SaveAsync(Json(new DashboardTile { Id = "t2", Kind = TileKind.Text, Text = "Late" }), 1));
        Assert.Equal(TileKind.Ring, (await DraftAsync(world, id)).Pages[0].Tiles[0].Kind);

        // what came too late lives on as a dashboard of its own
        var copy = await edit.PostAsync("Copy", ("document", Json(new DashboardTile { Id = "t2", Kind = TileKind.Text, Text = "Late" })));
        var address = JsonDocument.Parse(await copy.Content.ReadAsStringAsync()).RootElement.GetProperty("address").GetString()!;
        Assert.Equal("Late", (await DraftAsync(world, long.Parse(address.Split('/')[^2], System.Globalization.CultureInfo.InvariantCulture))).Pages[0].Tiles[0].Text);

        foreach (var broken in (string[])["", "{", "[]", "{\"pages\":[{\"id\":\"p1\",\"tiles\":[{\"id\":\"t1\",\"kind\":\"Bomb\"}]}]}", "{\"pages\":[{\"id\":\"p 1\"}]}"])
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await edit.SaveAsync(broken, 2)).Status);
        }

        Assert.Equal(HttpStatusCode.BadRequest, (await browser.PostAsync(new Uri($"{edit.Address}?handler=Save", UriKind.Relative), new FormUrlEncodedContent([new("document", changed), new("revision", "2")]))).StatusCode); // no token
    }

    [SkippableFact]
    public async Task Publishing_names_the_tile_that_is_not_finished()
    {
        TestApp.Need();
        var (world, id, _, _) = await BoardAsync();
        using var browser = await app.SignInAsync(world.Owner.Email);
        var edit = new Editor(browser, $"/w/{world.Workspace}/dashboards/{id}/edit");
        await edit.SaveAsync(Json(new DashboardTile { Id = "t7", Kind = TileKind.Bar }), 1);
        var refused = await edit.PostAsync("Publish", ("revision", "2"));
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal("t7", JsonDocument.Parse(await refused.Content.ReadAsStringAsync()).RootElement.GetProperty("place").GetString());
        await edit.SaveAsync(Json(new DashboardTile { Id = "t7", Kind = TileKind.Text, Text = "Done" }), 2);
        Assert.Equal(HttpStatusCode.Conflict, (await edit.PostAsync("Publish", ("revision", "2"))).StatusCode);
        Assert.Contains($"/dashboards/{id}", await (await edit.PostAsync("Publish", ("revision", "3"))).Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Contains("data-tile=\"t7\"", await browser.GetStringAsync(new Uri($"/w/{world.Workspace}/dashboards/{id}", UriKind.Relative)), StringComparison.Ordinal);
    }

    [SkippableFact]
    public async Task A_preview_asks_with_the_rights_of_the_person_and_stores_nothing()
    {
        TestApp.Need();
        var (world, id, sum, region) = await BoardAsync();
        using var browser = await app.SignInAsync(world.Owner.Email);
        var edit = new Editor(browser, $"/w/{world.Workspace}/dashboards/{id}/edit");
        var tile = new DashboardTile { Id = "t1", Kind = TileKind.Table, Measures = [sum], Rows = [new QueryDimension(region)] };
        var html = await (await edit.PostAsync("Preview", ("document", Json(tile, new DashboardFilter { Id = "f1", Kind = FilterControl.List, Column = region, Start = ["Nord"] })), ("tile", "t1"))).Content.ReadAsStringAsync();
        Assert.True(html.Contains("318", StringComparison.Ordinal) && !html.Contains("97", StringComparison.Ordinal), html); // as it begins for the reader
        Assert.DoesNotContain("data-points", html, StringComparison.Ordinal);
        Assert.Contains("bi-unfinished", await (await edit.PostAsync("Preview", ("document", Json(tile with { Measures = [] , Rows = [] })), ("tile", "t1"))).Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Contains("bi-unfinished", await (await edit.PostAsync("Preview", ("document", Json(tile with { Measures = [999999] })), ("tile", "t1"))).Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.NotFound, (await edit.PostAsync("Preview", ("document", Json(tile)), ("tile", "t9"))).StatusCode);
        Assert.Equal(TileKind.Number, (await DraftAsync(world, id)).Pages[0].Tiles[0].Kind);

        // somebody who only looks gets neither the page nor its answers
        using var reader = await app.SignInAsync((await world.ReaderAsync("Peek")).Email);
        Assert.Equal(HttpStatusCode.Forbidden, (await edit.PostAsync("Preview", reader, ("document", Json(tile)), ("tile", "t1"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await edit.PostAsync("Save", reader, ("document", Json(tile)), ("revision", "1"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.GetAsync(new Uri($"{edit.Address}?handler=Values&column={region}", UriKind.Relative))).StatusCode);
    }

    [SkippableFact]
    public async Task A_number_of_a_table_becomes_a_measure_once()
    {
        TestApp.Need();
        var (world, id, sum, region) = await BoardAsync();
        var (amount, count, sales) = (await world.ColumnAsync("Sales.Betrag"), await world.ColumnAsync("Sales.Menge"), await world.TableAsync("Sales"));
        using var browser = await app.SignInAsync(world.Owner.Email);
        var edit = new Editor(browser, $"/w/{world.Workspace}/dashboards/{id}/edit");
        var page = WebUtility.HtmlDecode(await browser.GetStringAsync(new Uri(edit.Address, UriKind.Relative)));
        Assert.DoesNotContain($"data-value=\"Sum:{amount}\"", page, StringComparison.Ordinal); // there is one already
        Assert.Contains($"data-value=\"Sum:{count}\"", page, StringComparison.Ordinal);

        Assert.Equal((sum, "Umsatz"), await edit.MeasureAsync($"Sum:{amount}"));
        var (made, name) = await edit.MeasureAsync($"Sum:{count}");
        Assert.Equal("Menge", name);
        Assert.Equal((made, name), await edit.MeasureAsync($"Sum:{count}"));
        Assert.Equal("Number of Sales", (await edit.MeasureAsync($"Count:t{sales}")).Name);
        Assert.Equal("Average Betrag", (await edit.MeasureAsync($"Average:{amount}")).Name);
        foreach (var forged in (string[])["Formula:" + amount, "Sum:999999", "Sum", "", "Sum:t" + sales, "Sum:" + region])
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await edit.PostAsync("Measure", ("choice", forged))).StatusCode);
        }

        var all = await app.WithAsync(sp => sp.GetRequiredService<ModelService>().MeasuresAsync(world.Owner, world.Workspace));
        Assert.Equal(4, all.Count);
        Assert.Equal((0, 2), (all.Single(x => x.Name == "Menge").Decimals, all.Single(x => x.Name == "Average Betrag").Decimals));
    }

    [SkippableFact]
    public async Task The_values_of_a_column_and_a_picture_for_the_settings()
    {
        TestApp.Need();
        var (world, id, _, region) = await BoardAsync();
        using var browser = await app.SignInAsync(world.Owner.Email);
        var edit = new Editor(browser, $"/w/{world.Workspace}/dashboards/{id}/edit");
        Task<string> Get(string rest) => browser.GetStringAsync(new Uri($"{edit.Address}?handler={rest}", UriKind.Relative));
        Assert.Equal("""{"items":[{"value":"Nord","name":"Nord"},{"value":"S\u00FCd","name":"S\u00FCd"}],"more":false}""", await Get($"Values&column={region}"));
        Assert.Equal("""{"items":[{"value":"Nord","name":"Nord"}],"more":false}""", await Get($"Values&column={region}&q=no"));
        Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync(new Uri($"{edit.Address}?handler=Values&column=999999", UriKind.Relative))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await edit.UploadAsync("<svg/>"u8.ToArray())).StatusCode);
        var stored = JsonDocument.Parse(await (await edit.UploadAsync(Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg=="))).Content.ReadAsStringAsync());
        Assert.Equal("image/png", (await browser.GetAsync(new Uri($"{edit.Address}?handler=Image&image={stored.RootElement.GetProperty("image").GetInt64()}", UriKind.Relative))).Content.Headers.ContentType!.MediaType);
    }

    [Fact]
    public void The_editor_packs_the_tiles_as_the_server_does()
    {
        // tests/js/grid.test.js runs the same cases through grid.js
        using var file = JsonDocument.Parse(File.ReadAllText(Path.Combine(Structure.Repository.Root, "tests", "js", "layouts.json")));
        foreach (var one in file.RootElement.GetProperty("cases").EnumerateArray())
        {
            static DashboardTile[] Tiles(JsonElement all) => [.. all.EnumerateArray().Select(x => new DashboardTile { Id = x[0].GetString()!, Kind = TileKind.Text, X = x[1].GetInt32(), Y = x[2].GetInt32(), W = x[3].GetInt32(), H = x[4].GetInt32() })];
            Assert.Equal(Tiles(one.GetProperty("out")), DashboardRules.Pack(Tiles(one.GetProperty("in"))));
        }
    }

    private static string Json(DashboardTile tile, params DashboardFilter[] filters) =>
        JsonSerializer.Serialize(new DashboardDocument { Pages = [new DashboardPage { Id = "p1", Tiles = [tile] }], Filters = filters }, DashboardDocument.Json);

    private async Task<DashboardDocument> DraftAsync(SalesWorld world, long id) => (await app.WithAsync(sp => sp.GetRequiredService<DashboardService>().DraftAsync(world.Owner, world.Workspace, id))).Document;

    private async Task<(SalesWorld World, long Id, long Sum, long Region)> BoardAsync()
    {
        var world = await SalesWorld.MakeAsync(app);
        var sum = await world.MeasureAsync("Umsatz", MeasureKind.Sum, "Sales.Betrag");
        return (world, await world.BoardAsync([new DashboardTile { Id = "t1", Kind = TileKind.Number, Measures = [sum] }]), sum, await world.ColumnAsync("Regions.Name"));
    }

    /// <summary>The page as its script uses it.</summary>
    private sealed partial class Editor(HttpClient browser, string address)
    {
        private string? _token;

        public string Address => address;

        public async Task<(JsonElement Start, int Revision)> StartAsync()
        {
            var html = await browser.GetStringAsync(new Uri(address, UriKind.Relative));
            _token = Token().Match(html).Groups[1].Value;
            var start = JsonDocument.Parse(WebUtility.HtmlDecode(Begin().Match(html).Groups[1].Value)).RootElement;
            return (start, start.GetProperty("revision").GetInt32());
        }

        public async Task<HttpResponseMessage> PostAsync(string handler, params (string Name, string Value)[] fields) => await PostAsync(handler, browser, fields);

        public async Task<HttpResponseMessage> PostAsync(string handler, HttpClient who, params (string Name, string Value)[] fields)
        {
            var token = who == browser ? _token ?? "" : Hidden().Match(await who.GetStringAsync(new Uri("/", UriKind.Relative))).Groups[1].Value;
            if (token.Length == 0)
            {
                await StartAsync();
                token = _token!;
            }

            return await who.PostAsync(new Uri($"{address}?handler={handler}", UriKind.Relative), new FormUrlEncodedContent([.. fields.Select(x => KeyValuePair.Create(x.Name, x.Value)), new("__RequestVerificationToken", token)]));
        }

        public async Task<(HttpStatusCode Status, int Revision)> SaveAsync(string document, int revision)
        {
            var answer = await PostAsync("Save", ("document", document), ("revision", $"{revision}"));
            return (answer.StatusCode, answer.IsSuccessStatusCode ? JsonDocument.Parse(await answer.Content.ReadAsStringAsync()).RootElement.GetProperty("revision").GetInt32() : 0);
        }

        public async Task<(long Id, string Name)> MeasureAsync(string choice)
        {
            var made = JsonDocument.Parse(await (await PostAsync("Measure", ("choice", choice))).Content.ReadAsStringAsync()).RootElement;
            return (made.GetProperty("id").GetInt64(), made.GetProperty("name").GetString()!);
        }

        public async Task<HttpResponseMessage> UploadAsync(byte[] bytes)
        {
            _ = _token ?? (await StartAsync()).ToString();
            using var form = new MultipartFormDataContent { { new StringContent(_token!), "__RequestVerificationToken" }, { new ByteArrayContent(bytes), "file", "logo.png" } };
            return await browser.PostAsync(new Uri($"{address}?handler=Image", UriKind.Relative), form);
        }

        [GeneratedRegex("data-token=\"([^\"]+)\"")]
        private static partial Regex Token();

        [GeneratedRegex("name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"")]
        private static partial Regex Hidden();

        [GeneratedRegex("data-start=\"([^\"]+)\"")]
        private static partial Regex Begin();
    }
}
