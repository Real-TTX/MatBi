using MatBi.Core.Accounts;
using MatBi.Infrastructure.Accounts;
using MatBi.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBi.Tests.Accounts;

/// <summary>Signing in and the tries that are allowed.</summary>
public sealed class AccountTests(TestApp app) : IClassFixture<TestApp>
{
    private static readonly ClientInfo Client = new("127.0.0.1", "test");

    [SkippableFact]
    public async Task After_five_wrong_passwords_even_the_right_one_waits()
    {
        TestApp.Need();
        var person = await app.PersonAsync("Guess");
        for (var i = 0; i < 5; i++)
        {
            Assert.Null(await SignInAsync(person.Email, "wrong password"));
        }

        Assert.Null(await SignInAsync(person.Email, TestApp.Password));
        Assert.Null(await SignInAsync("nobody@example.com", TestApp.Password));
    }

    [SkippableFact]
    public async Task A_new_password_signs_out_everywhere_else()
    {
        TestApp.Need();
        var person = await app.PersonAsync("Change");
        var here = await SignInAsync(person.Email, TestApp.Password);
        var there = await SignInAsync(person.Email, TestApp.Password);
        Assert.Equal("Old", (await Assert.ThrowsAsync<RuleException>(() => ChangeAsync(here!, "wrong", "Another-1-Password"))).Field);
        await ChangeAsync(here!, TestApp.Password, "Another-1-Password");
        Assert.NotNull(await app.WithAsync(sp => sp.GetRequiredService<SessionService>().FindAsync(here)));
        Assert.Null(await app.WithAsync(sp => sp.GetRequiredService<SessionService>().FindAsync(there)));
        Assert.NotNull(await SignInAsync(person.Email, "Another-1-Password"));
    }

    /// <summary>One request: finds the session and changes the password.</summary>
    private Task ChangeAsync(string token, string old, string password) => app.WithAsync(async sp =>
        await sp.GetRequiredService<AccountService>().ChangePasswordAsync((await sp.GetRequiredService<SessionService>().FindAsync(token))!, old, password));

    private Task<string?> SignInAsync(string email, string password) => app.WithAsync(sp => sp.GetRequiredService<AccountService>().SignInAsync(email, password, false, Client));
}
