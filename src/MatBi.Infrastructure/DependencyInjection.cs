using MatBi.Core.Abstractions;
using MatBi.Infrastructure.Accounts;
using MatBi.Infrastructure.Data;
using MatBi.Infrastructure.Data.Interceptors;
using MatBi.Infrastructure.Instance;
using MatBi.Infrastructure.Mail;
using MatBi.Infrastructure.People;
using MatBi.Infrastructure.Workspaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace MatBi.Infrastructure;

public static class DependencyInjection
{
    /// <summary>The business layer.</summary>
    public static IServiceCollection AddMatBi(this IServiceCollection services, string connectionString, MailSettings mail, InstanceLimits limits)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<CurrentAccount>();
        services.AddScoped<ICurrentUser>(sp => sp.GetRequiredService<CurrentAccount>());
        services.AddScoped<AuditSaveChangesInterceptor>();
        services.AddDbContext<MatBiDbContext>((sp, options) => options
            .UseNpgsql(connectionString, npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", "public"))
            // the tables of the settings and of the own AI provider have one row, so "the first" needs no order
            .ConfigureWarnings(w => w.Ignore(CoreEventId.PossibleIncorrectRequiredNavigationWithQueryFilterInteractionWarning, CoreEventId.FirstWithoutOrderByAndFilterWarning))
            .AddInterceptors(sp.GetRequiredService<AuditSaveChangesInterceptor>()));
        services.AddScoped<DatabaseStarter>();
        services.AddScoped<SessionService>();
        services.AddScoped<AccountService>();
        services.AddScoped<TwoFactorService>();
        services.AddScoped<IdentityService>();
        services.AddSingleton(mail);
        services.AddSingleton(limits);
        services.AddScoped<MailQueue>();
        services.AddScoped<MailSender>();
        services.AddScoped<InstanceService>();
        services.AddHttpClient(Ai.AiService.Client, client => client.Timeout = Timeout.InfiniteTimeSpan); // the client sets the limit of each call
        services.AddScoped<Ai.AiService>();
        services.AddScoped<Ai.AiAdminService>();
        services.AddScoped<Ai.ModelAi>();
        services.AddHostedService<MailWorker>();
        services.AddHostedService<HousekeepingWorker>();
        services.AddScoped<Notices.NoticeQueue>();
        services.AddScoped<Accounts.ToolLinkService>();
        services.AddScoped<Ai.ToolService>();
        services.AddHttpClient(Notices.NoticeWorker.Client, client => client.Timeout = TimeSpan.FromSeconds(10)).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false }); // the token goes nowhere else
        services.AddSingleton<Notices.NoticeWorker>();
        services.AddHostedService(sp => sp.GetRequiredService<Notices.NoticeWorker>());
        services.AddScoped<PeopleService>();
        services.AddScoped<GroupService>();
        services.AddScoped<WorkspaceService>();
        services.AddScoped<Loading.TableLoader>();
        services.AddScoped<Loading.SourceOpener>();
        services.AddHttpClient(Loading.SourceOpener.Client, client => client.Timeout = Timeout.InfiniteTimeSpan).ConfigurePrimaryHttpMessageHandler(sp => Loading.WebFile.Handler(() => sp.GetRequiredService<Instance.LocalSources>().Allowed)).RemoveAllLoggers(); // an address may hold a key
        services.AddSingleton<Instance.LocalSources>();
        services.AddSingleton<Loading.MatAppClient>();
        services.AddScoped<Loading.DriveClient>();
        services.AddScoped<Sources.DriveService>();
        services.AddScoped<Sources.DataSourceService>();
        services.AddScoped<Sources.AppSourceService>();
        services.AddScoped<Loading.TableRewriter>();
        services.AddScoped<Tables.TableService>();
        services.AddScoped<Tables.OwnTableService>();
        services.AddScoped<Model.QueryService>();
        services.AddScoped<Model.ModelService>();
        services.AddScoped<Model.RowRuleService>();
        services.AddScoped<Model.CalculatedTableService>();
        services.AddScoped<Dashboards.DashboardService>();
        services.AddScoped<Dashboards.DashboardAccessService>();
        services.AddScoped<Dashboards.LinkService>();
        services.AddScoped<Dashboards.DraftService>();
        services.AddScoped<Dashboards.TileService>();
        services.AddScoped<Dashboards.PrintService>();
        services.AddScoped<Dashboards.HomeService>();
        services.AddSingleton<Dashboards.HomeNumbers>();
        services.AddSingleton<Dashboards.QueryGate>();
        services.AddHostedService<Model.CalculationWorker>();
        services.AddSingleton<Imports.ImportWorker>();
        services.AddHostedService(sp => sp.GetRequiredService<Imports.ImportWorker>());
        services.AddScoped<Imports.ImportService>();
        services.AddScoped<Loading.ImportRunner>();
        services.AddScoped<Reports.AudienceService>();
        services.AddScoped<Reports.ReportService>();
        services.AddScoped<Reports.ReportRunner>();
        services.AddSingleton<Reports.ReportWorker>();
        services.AddHostedService(sp => sp.GetRequiredService<Reports.ReportWorker>());
        services.AddScoped<Alarms.AlarmService>();
        services.AddScoped<Alarms.AlarmRunner>();
        services.AddSingleton<Alarms.AlarmWorker>();
        services.AddHostedService(sp => sp.GetRequiredService<Alarms.AlarmWorker>());
        return services;
    }
}

/// <summary>Whose changes the interceptor writes into <c>CreateUserId</c> and <c>UpdateUserId</c>. The session sets it; without one it is the system.</summary>
public sealed class CurrentAccount : ICurrentUser
{
    public long? UserId { get; internal set; }
}
