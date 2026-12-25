using System.Text.Json;
using MatBi.Core;
using MatBi.Core.Accounts;
using MatBi.Core.Ai;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Ai;
using MatBi.Infrastructure.Data;
using MatBi.Infrastructure.Workspaces;
using MatBi.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBi.Tests.Ai;

public sealed class AiTests(TestApp app) : IClassFixture<TestApp>, IAsyncLifetime
{
    private static readonly AiCall Question = new(AiAction.Question, [AiMessage.User("SECRET-QUESTION")], "answer");
    private readonly List<(string Host, string? Key)> _asked = [];

    public Task InitializeAsync() => Skipped ? Task.CompletedTask : app.WithAsync(async sp =>
    {
        var db = sp.GetRequiredService<MatBiDbContext>();
        await db.AiRuns.ExecuteDeleteAsync();
        await db.AiProfiles.ExecuteDeleteAsync();
        await db.SystemSettings.ExecuteDeleteAsync();
    });

    public Task DisposeAsync() => Task.CompletedTask;

    [SkippableFact]
    public async Task The_relay_answers_and_the_log_keeps_the_size_but_not_the_content()
    {
        TestApp.Need();
        Answer("Sure: {\"answer\": \"SECRET-ANSWER\"}");
        var person = await app.PersonAsync("AiAsker");
        var outcome = await AskAsync(person, Question);
        Assert.Equal((AiRunStatus.Done, "SECRET-ANSWER"), (outcome.Status, outcome.Result!.Value.GetProperty("answer").GetString()));
        Assert.Equal(("matai.test", "relay-key"), Assert.Single(_asked));

        var admin = await app.PersonAsync("AiReader", AppRole.Administrator);
        var run = await AdminAsync(x => x.RunAsync(admin, outcome.Run));
        Assert.Equal(("AiAsker", 30L), (run.Line.Person, run.Line.Tokens));
        Assert.DoesNotContain("SECRET", JsonSerializer.Serialize(run), StringComparison.Ordinal);
    }

    [SkippableFact]
    public async Task An_answer_of_the_wrong_shape_is_asked_for_again_twice()
    {
        TestApp.Need();
        Answer("I cannot do that.");
        Assert.Equal(AiRunStatus.Stuck, (await AskAsync(await app.PersonAsync("AiShape"), Question)).Status);
        Assert.Equal(3, _asked.Count);
    }

    [SkippableFact]
    public async Task A_used_up_quota_and_a_switched_off_AI_send_nothing()
    {
        TestApp.Need();
        Answer("{\"answer\": 1}");
        var admin = await app.PersonAsync("AiLimit", AppRole.Administrator);
        await AdminAsync(x => x.SaveSettingsAsync(admin, new AiSettings { PersonDaily = 30 }));
        Assert.Equal(AiRunStatus.Done, (await AskAsync(admin, Question)).Status);
        Assert.Equal(AiRunStatus.Refused, (await AskAsync(admin, Question)).Status);
        await AdminAsync(x => x.SaveSettingsAsync(admin, new AiSettings { Enabled = false }));
        Assert.Equal(AiRunStatus.Refused, (await AskAsync(admin, Question)).Status);
        Assert.Single(_asked);
    }

    [SkippableFact]
    public async Task The_own_provider_goes_first_and_its_key_only_to_its_address()
    {
        TestApp.Need();
        Answer("{\"answer\": 1}");
        var admin = await app.PersonAsync("AiOwn", AppRole.Administrator);
        await AdminAsync(x => x.SaveProfileAsync(admin, new AiProfileForm("custom", "http://own.test/v1", "own-key", false, "small", 0)));
        await AskAsync(admin, Question);
        Assert.Equal(("own.test", "own-key"), Assert.Single(_asked));

        var profile = (await AdminAsync(x => x.ProfileAsync(admin)))!;
        Assert.True(profile.HasKey);
        var broken = await Assert.ThrowsAsync<RuleException>(() => AdminAsync(x => x.SaveProfileAsync(admin, new AiProfileForm("custom", "http://evil.test/v1", null, false, "small", profile.Version))));
        Assert.Equal("Key", broken.Field);
        Assert.DoesNotContain("own-key", await app.WithAsync(async sp => (await sp.GetRequiredService<MatBiDbContext>().AiProfiles.SingleAsync()).ProtectedKey!), StringComparison.Ordinal);
    }

    [SkippableFact]
    public async Task Only_administrators_manage_it_and_nobody_asks_in_a_strange_workspace()
    {
        TestApp.Need();
        var creator = await app.PersonAsync("AiCreator", AppRole.Creator);
        await Assert.ThrowsAsync<ForbiddenException>(() => AdminAsync(x => x.OpenAsync(creator)));
        await Assert.ThrowsAsync<ForbiddenException>(() => AdminAsync(x => x.RunsAsync(creator)));
        var workspace = await app.WithAsync(sp => sp.GetRequiredService<WorkspaceService>().CreateAsync(creator, new WorkspaceForm("Ai", null, "#6d5df6", false, 0)));
        var stranger = await app.PersonAsync("AiStranger");
        await Assert.ThrowsAsync<NotFoundException>(() => AskAsync(stranger, Question with { Workspace = workspace }));
        Assert.Empty(_asked);
    }

    private static bool Skipped => string.IsNullOrEmpty(Environment.GetEnvironmentVariable("MATBI_TEST_DB"));

    private void Answer(string text) => app.Ai = request =>
    {
        _asked.Add((request.RequestUri!.Host, request.Headers.Authorization?.Parameter));
        return JsonSerializer.Serialize(new { model = "m", choices = new[] { new { message = new { content = text }, finish_reason = "stop" } }, usage = new { prompt_tokens = 20, completion_tokens = 10 } });
    };

    private Task<AiOutcome> AskAsync(Person person, AiCall call) => app.WithAsync(sp => sp.GetRequiredService<AiService>().AskAsync(person, call));

    private Task<T> AdminAsync<T>(Func<AiAdminService, Task<T>> work) => app.WithAsync(sp => work(sp.GetRequiredService<AiAdminService>()));

    private Task AdminAsync(Func<AiAdminService, Task> work) => app.WithAsync(sp => work(sp.GetRequiredService<AiAdminService>()));
}
