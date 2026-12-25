using System.Text;
using MatBi.Core;
using MatBi.Core.Accounts;
using MatBi.Core.Data;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Data;
using MatBi.Infrastructure.Imports;
using MatBi.Infrastructure.Loading;
using MatBi.Infrastructure.Mail;
using MatBi.Infrastructure.Workspaces;
using MatBi.Tests.Support;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBi.Tests.Loading;

/// <summary>When an import runs, that it runs once, and who hears about a failure.</summary>
public sealed class ScheduleTests(TestApp app) : IClassFixture<TestApp>
{
    [Theory]
    [InlineData(Schedule.Daily, "06:30", 0, "2026-07-01T04:29:00Z", "2026-07-01T04:30:00Z")] // summer: two hours ahead of UTC
    [InlineData(Schedule.Daily, "06:30", 0, "2026-07-01T04:30:00Z", "2026-07-02T04:30:00Z")]
    [InlineData(Schedule.Daily, "06:30", 0, "2026-12-24T20:00:00Z", "2026-12-25T05:30:00Z")] // winter: one hour
    [InlineData(Schedule.Daily, "06:30", 0, "2026-10-24T05:00:00Z", "2026-10-25T05:30:00Z")] // the clock changes in between, the time of day stays
    [InlineData(Schedule.Daily, "02:30", 0, "2027-03-28T00:00:00Z", "2027-03-28T01:00:00Z")] // this half past two does not exist
    [InlineData(Schedule.Daily, "02:30", 0, "2026-10-24T23:00:00Z", "2026-10-25T00:30:00Z")] // this one comes twice, the first counts
    [InlineData(Schedule.Daily, "02:30", 0, "2026-10-25T00:30:00Z", "2026-10-26T01:30:00Z")]
    [InlineData(Schedule.Weekly, "08:00", 0b000_0101, "2026-12-24T12:00:00Z", "2026-12-28T07:00:00Z")] // Monday and Wednesday, asked on a Thursday
    [InlineData(Schedule.Weekly, "08:00", 0b000_1000, "2026-12-24T07:00:00Z", "2026-12-31T07:00:00Z")]
    [InlineData(Schedule.Minutes, null, 0, "2026-12-24T12:00:00Z", "2026-12-24T12:15:00Z")]
    [InlineData(Schedule.Monthly, "07:00", 1, "2027-03-01T06:00:00Z", "2027-04-01T05:00:00Z")] // the clock changes in March
    [InlineData(Schedule.Monthly, "07:00", 31, "2027-01-31T07:00:00Z", "2027-02-28T06:00:00Z")] // the last day, however long the month is
    [InlineData(Schedule.Monthly, "07:00", 30, "2028-02-01T07:00:00Z", "2028-02-29T06:00:00Z")]
    public void The_time_of_day_counts(Schedule schedule, string? time, int days, string now, string expected)
    {
        var plan = new Plan(schedule, 15, time is null ? null : TimeOnly.Parse(time, null), days, days);
        Assert.Equal(DateTime.Parse(expected, null, System.Globalization.DateTimeStyles.AdjustToUniversal), ScheduleRules.Next(plan, DateTime.Parse(now, null, System.Globalization.DateTimeStyles.AdjustToUniversal)));
        Assert.Null(ScheduleRules.Next(plan with { Kind = Schedule.ByHand }, DateTime.UtcNow));
    }

    [SkippableFact]
    public async Task What_is_due_runs_once_and_gets_its_next_time()
    {
        TestApp.Need();
        var (person, workspace, id) = await ImportAsync("Tag;Wert\n1.1.2026;5\n");
        var view = await DoAsync(x => x.OpenAsync(person, workspace, id));
        await DoAsync(x => x.SaveAsync(person, workspace, id, Form(view) with { Plan = new Plan(Schedule.Daily, null, new TimeOnly(6, 30)) }));
        var next = (await DoAsync(x => x.OpenAsync(person, workspace, id))).NextRunAt;
        Assert.True(next > DateTime.UtcNow && next <= DateTime.UtcNow.AddHours(25));

        await SetAsync(id, x => x.SetProperty(y => y.NextRunAt, DateTime.UtcNow.AddDays(-3)));
        var worker = app.Factory.Services.GetRequiredService<ImportWorker>();
        await worker.StartDueAsync(CancellationToken.None);
        await worker.StartDueAsync(CancellationToken.None);
        var runs = await EndAsync(person, workspace, id, 2);
        Assert.Equal((RunState.Done, true, 1L), (runs[0].State, runs[0].Scheduled, runs[0].Rows));
        Assert.True((await DoAsync(x => x.OpenAsync(person, workspace, id))).NextRunAt > DateTime.UtcNow);
        Assert.Equal("Rule.TimeOfDay", (await FailsAsync(x => x.SaveAsync(person, workspace, id, Form(view) with { Plan = Plan.ByHand with { Kind = Schedule.Daily }, Version = 1 }))).Key);
        await Assert.ThrowsAsync<ConflictException>(() => DoAsync(x => x.SaveAsync(person, workspace, id, Form(view))));
    }

    [SkippableFact]
    public async Task A_run_left_over_from_a_crash_has_failed()
    {
        TestApp.Need();
        var (person, workspace, id) = await ImportAsync("A\n1\n");
        await app.WithAsync(async sp =>
        {
            await sp.GetRequiredService<ImportRunner>().BeginAsync(id, false, CancellationToken.None);
            await sp.GetRequiredService<MatBiDbContext>().Database.ExecuteSqlRawAsync("create table data.t0_left (c1 text)");
        });
        Assert.Equal("Rule.ImportRuns", (await FailsAsync(x => x.StartAsync(person, workspace, id))).Key);
        Assert.Equal("Rule.ImportRuns", (await FailsAsync(async x =>
        {
            await x.DeleteAsync(person, workspace, id);
            return 0;
        })).Key);

        await app.Factory.Services.GetRequiredService<ImportWorker>().RecoverAsync(CancellationToken.None);
        var runs = await DoAsync(x => x.RunsAsync(person, workspace, id));
        Assert.Equal((RunState.Failed, "MatBi was stopped during the run."), (runs[0].State, runs[0].Error));
        Assert.Equal(0, await app.WithAsync(sp => sp.GetRequiredService<MatBiDbContext>().Database.SqlQueryRaw<int>("select count(*)::int as \"Value\" from pg_tables where tablename = 't0_left'").SingleAsync()));
        await DoAsync(x => x.StartAsync(person, workspace, id));
        Assert.Equal(RunState.Done, (await EndAsync(person, workspace, id, 3))[0].State);
    }

    [SkippableFact]
    public async Task A_failure_sends_one_mail_until_it_works_again()
    {
        TestApp.Need();
        var (person, _, id) = await ImportAsync("A;B\n1;2;3;4\n", wait: false);
        Task<int> MailsAsync() => app.WithAsync(sp => sp.GetRequiredService<MatBiDbContext>().OutgoingMails.CountAsync(x => x.To == person.Email));
        Task RunAsync(bool scheduled) => app.WithAsync(async sp =>
        {
            var mails = new MailQueue(sp.GetRequiredService<MatBiDbContext>(), new MailSettings("smtp.test", 25, null, null, "bi@example.com", "none"), sp.GetRequiredService<IDataProtectionProvider>(), TimeProvider.System);
            var runner = ActivatorUtilities.CreateInstance<ImportRunner>(sp, mails);
            await runner.WorkAsync(await runner.BeginAsync(id, scheduled, CancellationToken.None), CancellationToken.None);
        });
        await RunAsync(false);
        Assert.Equal(0, await MailsAsync()); // who starts a run sees it fail
        await RunAsync(true);
        await RunAsync(true);
        Assert.Equal(1, await MailsAsync());
        await SetAsync(id, x => x.SetProperty(y => y.FailureMailedAt, (DateTime?)null)); // as a run that worked does
        await RunAsync(true);
        Assert.Equal(2, await MailsAsync());
    }

    private static ImportForm Form(ImportView view) => new(view.Name, view.SourceId, null, view.Read, view.Mode, view.NewBy, view.KeyBy, view.Plan, view.Version);

    private async Task<(Person Person, long Workspace, long Import)> ImportAsync(string csv, bool wait = true)
    {
        var person = await app.PersonAsync("T" + Guid.NewGuid().ToString("N")[..8], AppRole.Creator);
        var workspace = await app.WithAsync(sp => sp.GetRequiredService<WorkspaceService>().CreateAsync(person, new WorkspaceForm("Data", null, "#6d5df6", false, 0)));
        var id = await DoAsync(x => x.FromFileAsync(person, workspace, "Umsatz.csv", new MemoryStream(Encoding.UTF8.GetBytes(csv))));
        var runs = await EndAsync(person, workspace, id, 1);
        Assert.Equal(wait ? RunState.Done : RunState.Failed, runs[0].State);
        return (person, workspace, id);
    }

    /// <summary>Waits until no run is going on any more.</summary>
    private async Task<IReadOnlyList<RunView>> EndAsync(Person person, long workspace, long id, int count)
    {
        for (var i = 0; i < 100; i++)
        {
            var runs = await DoAsync(x => x.RunsAsync(person, workspace, id));
            if (runs.All(x => x.State != RunState.Running))
            {
                Assert.Equal(count, runs.Count);
                return runs;
            }

            await Task.Delay(100);
        }

        throw new TimeoutException();
    }

    private Task<int> SetAsync(long id, Action<Microsoft.EntityFrameworkCore.Query.UpdateSettersBuilder<Import>> set) => app.WithAsync(sp => sp.GetRequiredService<MatBiDbContext>().Imports.Where(x => x.Id == id).ExecuteUpdateAsync(set));

    private Task<T> DoAsync<T>(Func<ImportService, Task<T>> work) => app.WithAsync(sp => work(sp.GetRequiredService<ImportService>()));

    private Task<RuleException> FailsAsync<T>(Func<ImportService, Task<T>> work) => Assert.ThrowsAsync<RuleException>(() => DoAsync(work));
}
