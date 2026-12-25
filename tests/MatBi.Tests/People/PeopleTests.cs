using System.Net;
using MatBi.Core.Accounts;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Accounts;
using MatBi.Infrastructure.People;
using MatBi.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBi.Tests.People;

/// <summary>Invitations, roles, closing accounts and the second factor.</summary>
public sealed class PeopleTests(TestApp app) : IClassFixture<TestApp>
{
    private static readonly ClientInfo Client = new("127.0.0.1", "test");

    [SkippableFact]
    public async Task An_invitation_works_once_and_gives_its_role()
    {
        TestApp.Need();
        var admin = await app.PersonAsync("Admin1", AppRole.Administrator);
        var member = await app.PersonAsync("Member1");
        await Assert.ThrowsAsync<ForbiddenException>(() => DoAsync(x => x.InviteAsync(member, "New", "new1@example.com", AppRole.Administrator, "http://bi")));
        var old = (await DoAsync(x => x.InviteAsync(admin, "New", "New1@Example.com", AppRole.Member, "http://bi"))).Link.Split('/')[^1];
        var token = (await DoAsync(x => x.InviteAsync(admin, "New", "new1@example.com", AppRole.Creator, "http://bi"))).Link.Split('/')[^1];
        Assert.Null(await DoAsync(x => x.FindInvitationAsync(old)));

        using var browser = app.Browser();
        var made = await TestApp.SendAsync(browser, "/invitation/" + token, ("Name", "New One"), ("Password", TestApp.Password));
        Assert.Equal("/", made.Headers.Location?.ToString());
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync(new Uri("/workspaces/new", UriKind.Relative))).StatusCode);
        Assert.Null(await DoAsync(x => x.FindInvitationAsync(token)));
        Assert.Equal("Email", (await Assert.ThrowsAsync<RuleException>(() => DoAsync(x => x.InviteAsync(admin, "Again", "NEW1@example.com", AppRole.Member, "http://bi")))).Field);
    }

    [SkippableFact]
    public async Task A_closed_account_is_out_at_once_and_nobody_closes_the_own_one()
    {
        TestApp.Need();
        var admin = await app.PersonAsync("Admin2", AppRole.Administrator);
        var person = await app.PersonAsync("Person2");
        using var browser = await app.SignInAsync(person.Email);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync(new Uri("/", UriKind.Relative))).StatusCode);

        var detail = await DoAsync(x => x.OpenAsync(admin, person.Id));
        await DoAsync(x => x.SaveAsync(admin, person.Id, new PersonForm(person.Name, person.Email, AppRole.Member, true, detail.Version)));
        Assert.Equal(HttpStatusCode.Redirect, (await browser.GetAsync(new Uri("/", UriKind.Relative))).StatusCode);
        Assert.Null(await app.WithAsync(sp => sp.GetRequiredService<AccountService>().SignInAsync(person.Email, TestApp.Password, false, Client)));

        var own = await DoAsync(x => x.OpenAsync(admin, admin.Id));
        await Assert.ThrowsAsync<RuleException>(() => DoAsync(x => x.SaveAsync(admin, admin.Id, new PersonForm(admin.Name, admin.Email, AppRole.Member, false, own.Version))));
        await Assert.ThrowsAsync<RuleException>(() => DoAsync(x => x.DeleteAsync(admin, admin.Id)));
    }

    [SkippableFact]
    public async Task With_two_factor_the_password_alone_opens_nothing()
    {
        TestApp.Need();
        var person = await app.PersonAsync("Factor3");
        var token = await SignInAsync(person);
        var codes = await app.WithAsync(async sp =>
        {
            var session = (await sp.GetRequiredService<SessionService>().FindAsync(token))!;
            var service = sp.GetRequiredService<TwoFactorService>();
            var key = (await service.BeginAsync(session)).Key;
            await Assert.ThrowsAsync<RuleException>(() => service.FinishAsync(session, TestApp.Password, "000000"));
            return await service.FinishAsync(session, TestApp.Password, Totp.CodeAt(key, DateTimeOffset.UtcNow));
        });
        Assert.Equal(10, codes.Count);

        using var browser = await app.SignInAsync(person.Email);
        Assert.StartsWith("/login/code", (await browser.GetAsync(new Uri("/account", UriKind.Relative))).Headers.Location?.ToString(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, (await TestApp.SendAsync(browser, "/login/code?recovery=true", ("Code", "wrong-code1"))).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await TestApp.SendAsync(browser, "/login/code?recovery=true", ("Code", codes[0]))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync(new Uri("/account", UriKind.Relative))).StatusCode);

        // the same code does not work a second time
        using var again = await app.SignInAsync(person.Email);
        Assert.Equal(HttpStatusCode.OK, (await TestApp.SendAsync(again, "/login/code?recovery=true", ("Code", codes[0]))).StatusCode);
    }

    private async Task<string> SignInAsync(Person person) =>
        await app.WithAsync(sp => sp.GetRequiredService<AccountService>().SignInAsync(person.Email, TestApp.Password, false, Client)) ?? throw new InvalidOperationException("The sign-in failed.");

    private Task<T> DoAsync<T>(Func<PeopleService, Task<T>> work) => app.WithAsync(sp => work(sp.GetRequiredService<PeopleService>()));

    private Task DoAsync(Func<PeopleService, Task> work) => app.WithAsync(sp => work(sp.GetRequiredService<PeopleService>()));
}
