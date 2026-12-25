using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MatBi.Core;
using MatBi.Core.Accounts;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Accounts;
using MatBi.Infrastructure.Data;
using MatBi.Tests.Support;
using MatBi.Web.Platform;
using MatPlatform;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBi.Tests.Platform;

/// <summary>What MatBi says about itself to MatOS.</summary>
public sealed class DescriptionTests
{
    [Theory]
    [InlineData("de", null)]
    [InlineData("en", "https://bi.example.com")]
    public void The_description_is_valid_with_the_icons_of_the_toolkit(string language, string? publicUrl)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root!.FullName, "MatBi.slnx")))
        {
            root = root.Parent;
        }

        var sprite = MatPlatformValidator.ReadSprite(Path.Combine(root.FullName, "lib/MatUi/wwwroot/img/matui-icons.svg"));
        var definition = MatPlatformBuilder.Build(o => MatBiPlatform.Describe(o, publicUrl), language);
        // the contract names the capability "notify", the validator of the toolkit (2.7.0) wants a point in every name
        Assert.DoesNotContain(MatPlatformValidator.Validate(definition, sprite), x => !x.StartsWith("capability \"notify\" version 1", StringComparison.Ordinal));
        Assert.Equal([MatCapabilities.IdentityOidc, MatCapabilities.MailSmtp, MatCapabilities.AiOpenAi, MatCapabilities.Notify, "ai.tools"], definition.Consumes.Select(x => x.Capability));
        Assert.Equal(publicUrl is not null, definition.Configure.Single().Fixed is true);
    }
}

public sealed class PlatformTests(TestApp app) : IClassFixture<TestApp>
{
    private static readonly ClientInfo Client = new("127.0.0.1", "Test");

    [SkippableFact]
    public async Task The_interface_answers_only_to_the_key()
    {
        TestApp.Need();
        using var browser = app.Browser();
        var health = await browser.GetFromJsonAsync<JsonElement>("/api/health");
        Assert.Equal("ok", health.GetProperty("status").GetString());
        Assert.Equal("matbi", (await browser.GetFromJsonAsync<JsonElement>("/api")).GetProperty("app").GetProperty("id").GetString());
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.GetAsync(new Uri("/api/state", UriKind.Relative))).StatusCode);

        browser.DefaultRequestHeaders.Add("X-Api-Key", TestApp.ApiKey);
        var values = (await browser.GetFromJsonAsync<JsonElement>("/api/state")).GetProperty("values");
        Assert.All(["workspaces", "people", "groups", "invitations", "mails", "lastActivity"], key => Assert.True(values.TryGetProperty(key, out _), key));
        using var wrong = await browser.PutAsJsonAsync("/api/configure", new { values = new { publicUrl = "ftp://x" } });
        Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
    }

    [SkippableFact]
    public async Task Connections_and_System_are_only_for_administrators()
    {
        TestApp.Need();
        await app.PersonAsync("PlatformAdmin", AppRole.Administrator);
        await app.PersonAsync("PlatformMember");
        using var admin = await app.SignInAsync("platformadmin@example.com");
        using var member = await app.SignInAsync("platformmember@example.com");
        foreach (var page in new[] { "/admin/connections", "/admin/system" })
        {
            Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync(new Uri(page, UriKind.Relative))).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await member.GetAsync(new Uri(page, UriKind.Relative))).StatusCode);
        }

        Assert.Contains("data-connections", await admin.GetStringAsync(new Uri("/admin/connections", UriKind.Relative)), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Unauthorized, (await member.GetAsync(new Uri("/api/connections", UriKind.Relative))).StatusCode);
    }

    [SkippableFact]
    public async Task MatIdentity_opens_an_account_only_by_its_own_person_or_a_confirmed_address()
    {
        TestApp.Need();
        var known = await app.PersonAsync("Known", AppRole.Creator);
        Assert.Equal(IdentityOutcome.Unconfirmed, (await SignInAsync("sub-1", known.Email, confirmed: false)).Outcome);
        Assert.Equal(IdentityOutcome.SignedIn, (await SignInAsync("sub-1", known.Email, confirmed: true)).Outcome);
        Assert.Equal(IdentityOutcome.SignedIn, (await SignInAsync("sub-1", "other@example.com", confirmed: false)).Outcome); // now by the sub
        Assert.Equal(IdentityOutcome.OtherPerson, (await SignInAsync("sub-2", known.Email, confirmed: true)).Outcome);

        var (_, token) = await SignInAsync("sub-3", "fresh@example.com", confirmed: true, role: "creator");
        var session = await app.WithAsync(sp => sp.GetRequiredService<SessionService>().FindAsync(token));
        Assert.Equal(AppRole.Creator, session!.Person.Role);
        await app.WithAsync(async sp => { await sp.GetRequiredService<IdentityService>().EndAsync(null, "sid-sub-3"); });
        Assert.Null(await app.WithAsync(sp => sp.GetRequiredService<SessionService>().FindAsync(token)));

        await app.WithAsync(sp => sp.GetRequiredService<MatBiDbContext>().Accounts.Where(x => x.IdentitySubject == "sub-3").ExecuteUpdateAsync(set => set.SetProperty(x => x.Disabled, true)));
        Assert.Equal(IdentityOutcome.Closed, (await SignInAsync("sub-3", "fresh@example.com", confirmed: true)).Outcome);
    }

    [SkippableFact]
    public async Task MatIdentity_without_mail_lets_new_people_in_but_not_with_somebody_elses_invitation()
    {
        TestApp.Need();
        await app.WithAsync(async sp =>
        {
            var db = sp.GetRequiredService<MatBiDbContext>();
            db.Invitations.Add(new Invitation { Email = "invited@example.com", EmailKey = EmailAddress.Normalize("invited@example.com"), Role = AppRole.Creator, TokenHash = [1, 2, 3], ExpiresAt = DateTime.UtcNow.AddDays(1) });
            await db.SaveChangesAsync();
        });

        var (outcome, token) = await SignInAsync("sub-4", "invited@example.com", confirmed: false);
        Assert.Equal(IdentityOutcome.SignedIn, outcome);
        Assert.Equal(AppRole.Member, (await app.WithAsync(sp => sp.GetRequiredService<SessionService>().FindAsync(token)))!.Person.Role);
        Assert.True(await app.WithAsync(sp => sp.GetRequiredService<MatBiDbContext>().Invitations.AnyAsync(x => x.EmailKey == EmailAddress.Normalize("invited@example.com"))));
        Assert.Equal(IdentityOutcome.NoAddress, (await SignInAsync("sub-5", null, confirmed: false)).Outcome);
    }

    private Task<(IdentityOutcome Outcome, string? Token)> SignInAsync(string subject, string? email, bool confirmed, string? role = null) => app.WithAsync(sp =>
        sp.GetRequiredService<IdentityService>().SignInAsync(new IdentityPerson(subject, email, confirmed, "Somebody", role, "id-token", "sid-" + subject), "de", Client));
}
