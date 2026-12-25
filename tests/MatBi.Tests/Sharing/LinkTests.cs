using System.Net;
using System.Text.RegularExpressions;
using MatBi.Core;
using MatBi.Core.Accounts;
using MatBi.Core.Dashboards;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Dashboards;
using MatBi.Infrastructure.Data;
using MatBi.Infrastructure.Instance;
using MatBi.Tests.Support;
using MatBi.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace MatBi.Tests.Sharing;

/// <summary>A dashboard for whoever has an address: what it shows, what it never shows, and when it stops.</summary>
public sealed class LinkTests(TestApp app) : IClassFixture<TestApp>
{
    [SkippableFact]
    public async Task Without_the_switch_of_the_administrator_no_link_works()
    {
        TestApp.Need();
        var board = await SharedBoard.MakeAsync(app);
        var admin = await SwitchAsync(false);
        Assert.Equal("Link.Off", (await Assert.ThrowsAsync<RuleException>(() => MakeAsync(board))).Key);

        await app.WithAsync(sp => sp.GetRequiredService<InstanceService>().SaveLinksAsync(admin, true));
        var token = await MakeAsync(board);
        using var guest = app.Browser();
        Assert.Equal(HttpStatusCode.OK, (await guest.GetAsync(At(token))).StatusCode);

        // off means off, at once and for the links that are there
        await app.WithAsync(sp => sp.GetRequiredService<InstanceService>().SaveLinksAsync(admin, false));
        foreach (var address in (string[])["", "/data?handler=Tile&tile=t1", "/data?handler=Bar", "/data?handler=Values&filter=f1", "/data?handler=Rows&tile=t2&v=0%3ANord"])
        {
            var answer = await guest.GetAsync(At(token, address));
            Assert.Equal(HttpStatusCode.NotFound, answer.StatusCode);
            Assert.DoesNotContain("415", await answer.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }

        await Assert.ThrowsAsync<ForbiddenException>(() => app.WithAsync(sp => sp.GetRequiredService<InstanceService>().SaveLinksAsync(board.Owner, true)));
    }

    [SkippableFact]
    public async Task A_link_shows_the_published_version_and_nothing_else()
    {
        TestApp.Need();
        await SwitchAsync(true);
        var board = await SharedBoard.MakeAsync(app);
        await app.WithAsync(sp => sp.GetRequiredService<DashboardService>().SaveDraftAsync(board.Owner, board.Workspace, board.Id, new DashboardDocument { Pages = [new DashboardPage { Id = "p1", Tiles = [new DashboardTile { Id = "secret", Kind = TileKind.Text, Text = "Not yet", W = 4, H = 2 }] }] }, 1));
        var token = await MakeAsync(board);
        using var guest = app.Browser();
        var answer = await guest.GetAsync(At(token));
        var page = await answer.Content.ReadAsStringAsync();
        Assert.Contains("data-tile=\"t1\"", page, StringComparison.Ordinal);
        foreach (var name in (string[])["secret", "Sales", "Customers", "Regions", "Targets", "Calendar", "Marge", "Verborgen", $"/w/{board.Workspace}", "manifest"])
        {
            Assert.False(page.Contains(name, StringComparison.Ordinal), name);
        }

        Assert.Contains("415", await TextAsync(guest, At(token, "/data?handler=Tile&version=1&tile=t1")), StringComparison.Ordinal);
        Assert.Contains("318", await TextAsync(guest, At(token, "/data?handler=Tile&version=1&tile=t1&f.f1=Nord")), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.ResetContent, (await guest.GetAsync(At(token, "/data?handler=Tile&version=draft&tile=secret"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await guest.GetAsync(At(token, "/data?handler=Tile&version=1&tile=secret"))).StatusCode);
        foreach (var forged in (string[])["&f.f9=Nord", $"&f.{board.Region}=Nord", "&x=t2:1:Nord", "&x=t9:0:Nord", "&d=t2:Nord"])
        {
            var html = await TextAsync(guest, At(token, "/data?handler=Tile&version=1&tile=t1" + forged));
            Assert.True(html.Contains("data-retry", StringComparison.Ordinal) && !html.Contains("415", StringComparison.Ordinal), forged);
        }

        // no rows unless they were allowed for this link, neither the button nor the answer
        Assert.DoesNotContain("data-all-rows", await TextAsync(guest, At(token, "/data?handler=Tile&version=1&tile=t2")), StringComparison.Ordinal);
        Assert.DoesNotContain("<td", await TextAsync(guest, At(token, "/data?handler=Rows&version=1&tile=t2&v=0%3ANord&m=0")), StringComparison.Ordinal);
        var open = await MakeAsync(board, rows: true);
        Assert.Contains("data-all-rows", await TextAsync(guest, At(open, "/data?handler=Tile&version=1&tile=t2")), StringComparison.Ordinal);
        Assert.Contains("<td", await TextAsync(guest, At(open, "/data?handler=Rows&version=1&tile=t2&v=0%3ANord&m=0")), StringComparison.Ordinal);

        // who is signed in does not matter: the owner sees through the link what everybody sees
        await board.LimitAsync(await board.Sales.ReaderAsync("Rule"), "Nord");
        using var owner = await app.SignInAsync(board.Owner.Email);
        Assert.DoesNotContain("415", await TextAsync(owner, At(token, "/data?handler=Tile&version=1&tile=t1")), StringComparison.Ordinal);
    }

    [SkippableFact]
    public async Task From_a_table_with_rules_a_link_gets_only_what_was_opened_for_it()
    {
        TestApp.Need();
        await SwitchAsync(true);
        var board = await SharedBoard.MakeAsync(app);
        using var guest = app.Browser();
        var before = await MakeAsync(board, open: [new OpenValues(board.Region, ["Nord"])]);
        Assert.Contains("318", await TileAsync(before, "t1"), StringComparison.Ordinal); // opened values count although nobody has a rule yet

        await board.LimitAsync(await board.Sales.ReaderAsync("Rule"), "Süd");
        var (closed, north) = (await MakeAsync(board), await MakeAsync(board, open: [new OpenValues(board.Region, ["Nord"])]));
        Assert.DoesNotContain("415", await TileAsync(closed, "t1"), StringComparison.Ordinal);
        Assert.DoesNotContain("data-chart", await TileAsync(closed, "t2"), StringComparison.Ordinal);
        Assert.Contains("318", await TileAsync(north, "t1"), StringComparison.Ordinal);
        Assert.DoesNotContain("318", await TileAsync(north, "t1", "&f.f1=S%C3%BCd"), StringComparison.Ordinal);
        Assert.DoesNotContain("97", await TileAsync(north, "t1", "&f.f1=S%C3%BCd"), StringComparison.Ordinal);
        var values = await TextAsync(guest, At(north, "/data?handler=Values&filter=f1"));
        Assert.True(values.Contains("Nord", StringComparison.Ordinal) && !values.Contains("S", StringComparison.Ordinal), values);

        // the sentence says the same
        async Task<LinkScope> Scope(params OpenValues[] open) => await app.WithAsync(sp => sp.GetRequiredService<LinkService>().ScopeAsync(board.Owner, board.Workspace, board.Id, new LinkRights(open), true));
        var nothing = await Scope();
        Assert.False(nothing.Any);
        Assert.Equal(["Nord", "Süd"], Assert.Single(nothing.Columns).Values);
        Assert.Equal("Der Link zeigt keine Zahlen, weil hier Rechte auf Zeilen gelten.", BoardTexts.Shows(nothing));
        Assert.Equal("Der Link zeigt nur Zeilen mit Name: Nord.", BoardTexts.Shows(await Scope(new OpenValues(board.Region, ["Nord"]))));

        // the rule of the reader goes: what was opened by hand still limits the link, and the other one shows everything
        await app.WithAsync(sp => sp.GetRequiredService<MatBiDbContext>().RowRules.Where(x => x.DataTable!.WorkspaceId == board.Workspace).ExecuteDeleteAsync());
        Assert.Contains("318", await TileAsync(north, "t1"), StringComparison.Ordinal);
        Assert.Contains("415", await TileAsync(closed, "t1"), StringComparison.Ordinal);
        Assert.Equal("Der Link zeigt alle Zahlen dieses Dashboards.", BoardTexts.Shows(await Scope()));

        // only who manages the workspace makes links
        var editor = await board.StrangerAsync("Editor");
        await app.WithAsync(sp => sp.GetRequiredService<Infrastructure.Workspaces.WorkspaceService>().ShareAsync(board.Owner, board.Workspace, "p" + editor.Id, WorkspaceLevel.Edit));
        await Assert.ThrowsAsync<ForbiddenException>(() => MakeAsync(board, person: editor));
        await Assert.ThrowsAsync<ForbiddenException>(() => app.WithAsync(sp => sp.GetRequiredService<LinkService>().ListAsync(editor, board.Workspace, board.Id)));

        Task<string> TileAsync(string token, string tile, string more = "") => TextAsync(guest, At(token, $"/data?handler=Tile&version=1&tile={tile}{more}"));
    }

    [SkippableFact]
    public async Task A_link_stops_when_it_is_over_withdrawn_or_has_another_address()
    {
        TestApp.Need();
        await SwitchAsync(true);
        var board = await SharedBoard.MakeAsync(app);
        using var guest = app.Browser();
        var token = await MakeAsync(board);
        var line = Assert.Single(await ListAsync(board));
        Assert.Null(line.LastUsedAt);
        Assert.Equal(HttpStatusCode.OK, (await guest.GetAsync(At(token))).StatusCode);
        line = Assert.Single(await ListAsync(board));
        Assert.NotNull(line.LastUsedAt);

        // the database knows only a hash
        var stored = await app.WithAsync(sp => sp.GetRequiredService<MatBiDbContext>().DashboardLinks.AsNoTracking().SingleAsync(x => x.Id == line.Id));
        Assert.Equal(32, stored.TokenHash.Length);
        Assert.True(token.Length >= 40);

        await Change(x => x.ExpiresAt = DateTime.UtcNow.AddSeconds(-1));
        await Dead(token);
        Assert.True(Assert.Single(await ListAsync(board)).Expired);
        await Change(x => x.ExpiresAt = DateTime.UtcNow.AddDays(1));
        Assert.Equal(HttpStatusCode.OK, (await guest.GetAsync(At(token))).StatusCode);

        var next = await app.WithAsync(sp => sp.GetRequiredService<LinkService>().RenewAsync(board.Owner, board.Workspace, board.Id, line.Id));
        await Dead(token);
        Assert.Equal(HttpStatusCode.OK, (await guest.GetAsync(At(next))).StatusCode);
        await app.WithAsync(sp => sp.GetRequiredService<LinkService>().WithdrawAsync(board.Owner, board.Workspace, board.Id, line.Id));
        await Dead(next);
        await Dead(new string('a', 43));
        await Dead("x");

        async Task Dead(string dead)
        {
            foreach (var address in (string[])["", "/data?handler=Tile&version=1&tile=t1"])
            {
                var answer = await guest.GetAsync(At(dead, address));
                Assert.Equal(HttpStatusCode.NotFound, answer.StatusCode);
                Assert.Contains("Dieser Link gilt nicht mehr", await answer.Content.ReadAsStringAsync(), StringComparison.Ordinal);
            }
        }

        Task Change(Action<DashboardLink> change) => app.WithAsync(async sp =>
        {
            var db = sp.GetRequiredService<MatBiDbContext>();
            change(await db.DashboardLinks.SingleAsync(x => x.Id == line.Id));
            await db.SaveChangesAsync();
        });
    }

    [SkippableFact]
    public async Task A_password_is_asked_for_and_the_tries_are_limited()
    {
        TestApp.Need();
        await SwitchAsync(true);
        var board = await SharedBoard.MakeAsync(app);
        var token = await MakeAsync(board, password: "Vorstand-2026");
        using var guest = app.Browser();
        var page = await TextAsync(guest, At(token));
        Assert.Contains("type=\"password\"", page, StringComparison.Ordinal);
        Assert.DoesNotContain("Board", page, StringComparison.Ordinal); // not even the name
        Assert.Equal(HttpStatusCode.Forbidden, (await guest.GetAsync(At(token, "/data?handler=Tile&version=1&tile=t1"))).StatusCode);
        Assert.Null(Assert.Single(await ListAsync(board)).LastUsedAt);

        var wrong = await SendAsync(guest, token, "vorstand-2026");
        Assert.Equal(HttpStatusCode.OK, wrong.StatusCode);
        Assert.Contains("Das Passwort stimmt nicht", await wrong.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Redirect, (await SendAsync(guest, token, "Vorstand-2026")).StatusCode);
        Assert.Contains("415", await TextAsync(guest, At(token, "/data?handler=Tile&version=1&tile=t1")), StringComparison.Ordinal);

        // the proof belongs to this browser, this link and this password
        using var other = app.Browser();
        Assert.Equal(HttpStatusCode.Forbidden, (await other.GetAsync(At(token, "/data?handler=Tile&version=1&tile=t1"))).StatusCode);
        var line = Assert.Single(await ListAsync(board));
        await app.WithAsync(sp => sp.GetRequiredService<LinkService>().SaveAsync(board.Owner, board.Workspace, board.Id, line.Id, new LinkForm("Board", UiToday.AddDays(3), true, "Another-2026", false, null, [], line.Version)));
        Assert.Equal(HttpStatusCode.Forbidden, (await guest.GetAsync(At(token, "/data?handler=Tile&version=1&tile=t1"))).StatusCode);

        for (var i = 0; i < 5; i++)
        {
            await SendAsync(other, token, "wrong-" + i);
        }

        Assert.Equal(HttpStatusCode.OK, (await SendAsync(other, token, "Another-2026")).StatusCode); // locked: also the right one waits
        await app.WithAsync(sp => sp.GetRequiredService<MatBiDbContext>().DashboardLinks.ExecuteUpdateAsync(x => x.SetProperty(y => y.LockedUntil, DateTime.UtcNow.AddSeconds(-1))));
        Assert.Equal(HttpStatusCode.Redirect, (await SendAsync(other, token, "Another-2026")).StatusCode);

        // saved without touching the password: it stays
        line = Assert.Single(await ListAsync(board));
        await app.WithAsync(sp => sp.GetRequiredService<LinkService>().SaveAsync(board.Owner, board.Workspace, board.Id, line.Id, new LinkForm("Board", UiToday.AddDays(3), true, "", false, null, [], line.Version)));
        Assert.Equal(HttpStatusCode.OK, (await other.GetAsync(At(token, "/data?handler=Tile&version=1&tile=t1"))).StatusCode);
        Assert.Equal("Rule.PasswordShort", (await Assert.ThrowsAsync<RuleException>(() => MakeAsync(board, password: "short"))).Key);
    }

    [SkippableFact]
    public async Task Only_the_entered_sites_may_frame_it_and_nobody_learns_the_address()
    {
        TestApp.Need();
        await SwitchAsync(true);
        var board = await SharedBoard.MakeAsync(app);
        using var guest = app.Browser();
        var (plain, embedded) = (await MakeAsync(board), await MakeAsync(board, sites: "https://www.example.com/page?x=1\nintranet.example.com:8443\nhttp://münchen.example"));
        foreach (var address in (string[])["", "/data?handler=Tile&version=1&tile=t1"])
        {
            var answer = await guest.GetAsync(At(plain, address));
            Assert.Contains("frame-ancestors 'none'", Header(answer, "Content-Security-Policy"), StringComparison.Ordinal);
            Assert.Equal("DENY", Header(answer, "X-Frame-Options"));
            Assert.Equal(("no-referrer", "noindex, nofollow, noarchive", "no-store, no-cache"), (Header(answer, "Referrer-Policy"), Header(answer, "X-Robots-Tag"), string.Join(", ", Header(answer, "Cache-Control").Split(", ").OrderDescending())));

            answer = await guest.GetAsync(At(embedded, address));
            Assert.Contains("frame-ancestors https://www.example.com https://intranet.example.com:8443 http://xn--mnchen-3ya.example;", Header(answer, "Content-Security-Policy"), StringComparison.Ordinal);
            Assert.False(answer.Headers.Contains("X-Frame-Options"));
        }

        // every other page stays out of frames, also for the same browser
        using var owner = await app.SignInAsync(board.Owner.Email);
        Assert.Equal("DENY", Header(await owner.GetAsync(new Uri(board.At, UriKind.Relative)), "X-Frame-Options"));

        foreach (var bad in (string[])["https://*.example.com", "https://example.com; script-src *", "javascript:alert(1)", "https://user@example.com", "ftp://example.com", "https://example.com 'self'"])
        {
            Assert.Equal("Link.Site", (await Assert.ThrowsAsync<RuleException>(() => MakeAsync(board, sites: bad))).Key);
        }
    }

    [SkippableFact]
    public async Task The_address_stands_in_no_log()
    {
        TestApp.Need();
        await SwitchAsync(true);
        var board = await SharedBoard.MakeAsync(app);
        var token = await MakeAsync(board);
        var lines = new List<string>();
        using var log = new Listener(lines);
        app.Factory.Services.GetRequiredService<ILoggerFactory>().AddProvider(log);
        using var guest = app.Browser();
        await guest.GetAsync(At(token));
        await guest.GetAsync(At(token, "/data?handler=Tile&version=1&tile=t1"));
        await guest.GetAsync(At(token, "/data?handler=Tile&version=1&tile=t9"));
        await SendAsync(guest, token, "x");
        await guest.GetAsync(At(new string('b', 43)));
        lock (lines)
        {
            Assert.DoesNotContain(lines, x => x.Contains(token, StringComparison.Ordinal));
        }
    }

    [SkippableFact]
    public async Task The_page_makes_a_link_and_shows_its_address_once()
    {
        TestApp.Need();
        await SwitchAsync(true);
        var board = await SharedBoard.MakeAsync(app);
        using var owner = await app.SignInAsync(board.Owner.Email);
        var made = await TestApp.SendAsync(owner, board.At + "/share/links/new", ("Name", "Vorstand"), ("Until", UiToday.AddDays(10).ToString("yyyy-MM-dd")), ("Sites", "https://www.example.com"));
        var html = WebUtility.HtmlDecode(await made.Content.ReadAsStringAsync());
        var token = Regex.Match(html, "/s/([A-Za-z0-9_-]{40,})").Groups[1].Value;
        Assert.Contains("<iframe src=\"http://localhost/s/" + token, html, StringComparison.Ordinal);
        using var guest = app.Browser();
        Assert.Equal(HttpStatusCode.OK, (await guest.GetAsync(At(token))).StatusCode);
        var line = Assert.Single(await ListAsync(board));
        foreach (var page in (string[])["/share", $"/share/links/{line.Id}"])
        {
            var text = await TextAsync(owner, new Uri(board.At + page, UriKind.Relative));
            Assert.Contains("Vorstand", text, StringComparison.Ordinal);
            Assert.DoesNotContain(token, text, StringComparison.Ordinal);
        }

        Assert.Equal("Link.Until", (await Assert.ThrowsAsync<RuleException>(() => MakeAsync(board, until: UiToday.AddDays(-1)))).Key);
        Assert.Equal("Link.Until", (await Assert.ThrowsAsync<RuleException>(() => MakeAsync(board, until: UiToday.AddDays(1000)))).Key);
    }

    private static DateOnly UiToday => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, Core.Data.LocalTime.Zone));

    private async Task<Person> SwitchAsync(bool on)
    {
        var admin = await app.PersonAsync("Admin" + Guid.NewGuid().ToString("N")[..8], AppRole.Administrator);
        await app.WithAsync(sp => sp.GetRequiredService<InstanceService>().SaveLinksAsync(admin, on));
        return admin;
    }

    private Task<string> MakeAsync(SharedBoard board, string? password = null, bool rows = false, string? sites = null, OpenValues[]? open = null, DateOnly? until = null, Person? person = null) => app.WithAsync(sp =>
        sp.GetRequiredService<LinkService>().CreateAsync(person ?? board.Owner, board.Workspace, board.Id, new LinkForm("Link", until ?? UiToday.AddDays(5), password is not null, password, rows, sites, open ?? [], 0)));

    private Task<IReadOnlyList<LinkView>> ListAsync(SharedBoard board) => app.WithAsync(sp => sp.GetRequiredService<LinkService>().ListAsync(board.Owner, board.Workspace, board.Id));

    private static Uri At(string token, string more = "") => new($"/s/{token}{more}", UriKind.Relative);

    private static async Task<HttpResponseMessage> SendAsync(HttpClient browser, string token, string password)
    {
        using var fields = new FormUrlEncodedContent([new("Password", password)]);
        return await browser.PostAsync(At(token), fields);
    }

    private static async Task<string> TextAsync(HttpClient browser, Uri page) => WebUtility.HtmlDecode(await (await browser.GetAsync(page)).Content.ReadAsStringAsync());

    private static string Header(HttpResponseMessage answer, string name) => answer.Headers.TryGetValues(name, out var values) ? string.Join(", ", values) : "";

    private sealed class Listener(List<string> lines) : ILoggerProvider, ILogger
    {
        public ILogger CreateLogger(string categoryName) => this;

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (lines)
            {
                lines.Add(formatter(state, exception) + exception);
            }
        }

        public void Dispose()
        {
        }
    }
}
