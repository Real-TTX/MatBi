using System.Net;
using MatBi.Core.Accounts;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Accounts;
using MatBi.Infrastructure.Data;
using MatBi.Tests.Support;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBi.Tests.Accounts;

/// <summary>The first registration, on a database without anybody.</summary>
public sealed class FirstAccountTests(TestApp app) : IClassFixture<TestApp>
{
    private static readonly ClientInfo Client = new("127.0.0.1", "test");

    [SkippableFact]
    public async Task The_first_person_becomes_administrator_and_closes_the_registration()
    {
        TestApp.Need();
        using var first = app.Browser();
        Assert.Equal("/register", (await first.GetAsync(new Uri("/login", UriKind.Relative))).Headers.Location?.ToString());
        var weak = await TestApp.SendAsync(first, "/register", ("Name", "Admin"), ("Email", "Admin@Example.com"), ("Password", "short"));
        Assert.Equal(HttpStatusCode.OK, weak.StatusCode);
        var made = await TestApp.SendAsync(first, "/register", ("Name", "Admin"), ("Email", "Admin@Example.com"), ("Password", TestApp.Password));
        Assert.Equal("/", made.Headers.Location?.ToString());
        Assert.Equal(HttpStatusCode.OK, (await first.GetAsync(new Uri("/", UriKind.Relative))).StatusCode);

        using var second = app.Browser();
        Assert.Equal("/login", (await second.GetAsync(new Uri("/register", UriKind.Relative))).Headers.Location?.ToString());
        await Assert.ThrowsAsync<ForbiddenException>(() => app.WithAsync(sp => sp.GetRequiredService<AccountService>()
            .RegisterFirstAsync("Second", "second@example.com", TestApp.Password, "de", Client)));

        // the address counts without case
        using var again = await app.SignInAsync("ADMIN@example.COM");
        Assert.Equal(HttpStatusCode.OK, (await again.GetAsync(new Uri("/", UriKind.Relative))).StatusCode);
        Assert.StartsWith("/login?returnUrl=", (await second.GetAsync(new Uri("/about", UriKind.Relative))).Headers.Location?.ToString(), StringComparison.Ordinal);
    }
}

/// <summary>An install without a person, as MatOS does it: a generated password makes the administrator.</summary>
public sealed class SeededApp : TestApp
{
    public const string Generated = "k3Jv9-Qm2xT7wZp4";

    protected override IWebHostBuilder Extend(IWebHostBuilder host) => host.UseSetting("MATBI_ADMIN_PASSWORD", Generated);
}

public sealed class SeededAccountTests(SeededApp app) : IClassFixture<SeededApp>
{
    [SkippableFact]
    public async Task A_generated_password_makes_the_administrator_and_nobody_else_can_register()
    {
        TestApp.Need();
        using var stranger = app.Browser();
        Assert.Equal("/login", (await stranger.GetAsync(new Uri("/register", UriKind.Relative))).Headers.Location?.ToString());

        using var browser = app.Browser();
        var answer = await TestApp.SendAsync(browser, "/login", ("Email", AccountService.SeededAddress), ("Password", SeededApp.Generated));
        Assert.Equal("/", answer.Headers.Location?.ToString());
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync(new Uri("/admin/people", UriKind.Relative))).StatusCode);

        // a second start changes nothing, not even with another password
        Assert.False(await app.WithAsync(sp => sp.GetRequiredService<AccountService>().SeedAsync("another-Password-1")));
        Assert.Equal(1, await app.WithAsync(sp => sp.GetRequiredService<MatBiDbContext>().Accounts.CountAsync()));
    }
}

public sealed class FirstThroughMatIdentityTests(TestApp app) : IClassFixture<TestApp>
{
    [SkippableFact]
    public async Task The_first_person_of_MatIdentity_gets_the_role_given_there()
    {
        TestApp.Need();
        Assert.Equal(AppRole.Member, await RoleAsync("sub-member", "member@example.com", "member"));
        Assert.Equal(AppRole.Member, await RoleAsync("sub-other", "other@example.com", "user")); // a role MatBi does not know
        Assert.Equal(AppRole.Administrator, await RoleAsync("sub-admin", "admin@example.com", "admin"));
    }

    private async Task<AppRole> RoleAsync(string subject, string email, string role)
    {
        var (_, token) = await app.WithAsync(sp => sp.GetRequiredService<IdentityService>()
            .SignInAsync(new IdentityPerson(subject, email, true, "Somebody", role, "id-token", "sid-" + subject), "de", new ClientInfo("127.0.0.1", "test")));
        return (await app.WithAsync(sp => sp.GetRequiredService<SessionService>().FindAsync(token)))!.Person.Role;
    }
}
