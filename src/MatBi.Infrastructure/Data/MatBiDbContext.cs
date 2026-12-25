using Microsoft.EntityFrameworkCore;
using MatBi.Core;
using MatBi.Core.Accounts;
using MatBi.Core.Entities;
using MatBi.Core.Workspaces;

namespace MatBi.Infrastructure.Data;

/// <summary>EF Core context for the fixed metadata schema (public). The rows of the tables lie in the schema data, see TableStore.</summary>
public class MatBiDbContext : DbContext
{
    public MatBiDbContext(DbContextOptions<MatBiDbContext> options) : base(options)
    {
    }

    public DbSet<Account> Accounts => Set<Account>();
    public DbSet<AccountSession> AccountSessions => Set<AccountSession>();
    public DbSet<RecoveryCode> RecoveryCodes => Set<RecoveryCode>();
    public DbSet<Invitation> Invitations => Set<Invitation>();
    public DbSet<Group> Groups => Set<Group>();
    public DbSet<GroupMember> GroupMembers => Set<GroupMember>();
    public DbSet<WorkspaceAccess> WorkspaceAccess => Set<WorkspaceAccess>();
    public DbSet<Core.Instance.SystemSetting> SystemSettings => Set<Core.Instance.SystemSetting>();
    public DbSet<Core.Instance.OutgoingMail> OutgoingMails => Set<Core.Instance.OutgoingMail>();
    public DbSet<Core.Accounts.ToolLink> ToolLinks => Set<Core.Accounts.ToolLink>();
    public DbSet<Core.Instance.Notice> Notices => Set<Core.Instance.Notice>();
    public DbSet<Core.Ai.AiProfile> AiProfiles => Set<Core.Ai.AiProfile>();
    public DbSet<Core.Ai.AiRun> AiRuns => Set<Core.Ai.AiRun>();
    public DbSet<Core.Data.DataSource> DataSources => Set<Core.Data.DataSource>();
    public DbSet<Core.Accounts.DriveLink> DriveLinks => Set<Core.Accounts.DriveLink>();
    public DbSet<Core.Data.Import> Imports => Set<Core.Data.Import>();
    public DbSet<Core.Data.ImportRun> ImportRuns => Set<Core.Data.ImportRun>();
    public DbSet<Core.Data.DataTable> DataTables => Set<Core.Data.DataTable>();
    public DbSet<Core.Data.DataColumn> DataColumns => Set<Core.Data.DataColumn>();
    public DbSet<Workspace> Workspaces => Set<Workspace>();
    public DbSet<Core.Dashboards.Dashboard> Dashboards => Set<Core.Dashboards.Dashboard>();
    public DbSet<Core.Dashboards.DashboardAccess> DashboardAccess => Set<Core.Dashboards.DashboardAccess>();
    public DbSet<Core.Dashboards.DashboardLink> DashboardLinks => Set<Core.Dashboards.DashboardLink>();
    public DbSet<Core.Dashboards.DashboardVersion> DashboardVersions => Set<Core.Dashboards.DashboardVersion>();
    public DbSet<Core.Dashboards.DashboardFavourite> DashboardFavourites => Set<Core.Dashboards.DashboardFavourite>();
    public DbSet<Core.Dashboards.HomePin> HomePins => Set<Core.Dashboards.HomePin>();
    public DbSet<Core.Dashboards.DashboardImage> DashboardImages => Set<Core.Dashboards.DashboardImage>();
    public DbSet<Core.Reports.Report> Reports => Set<Core.Reports.Report>();
    public DbSet<Core.Reports.ReportRun> ReportRuns => Set<Core.Reports.ReportRun>();
    public DbSet<Core.Reports.ReportDelivery> ReportDeliveries => Set<Core.Reports.ReportDelivery>();
    public DbSet<Core.Alarms.Alarm> Alarms => Set<Core.Alarms.Alarm>();
    public DbSet<Core.Alarms.AlarmState> AlarmStates => Set<Core.Alarms.AlarmState>();
    public DbSet<Core.Alarms.AlarmEvent> AlarmEvents => Set<Core.Alarms.AlarmEvent>();
    public DbSet<Core.Model.Relationship> Relationships => Set<Core.Model.Relationship>();
    public DbSet<Core.Model.Measure> Measures => Set<Core.Model.Measure>();
    public DbSet<Core.Model.RowRule> RowRules => Set<Core.Model.RowRule>();

    /// <summary>Saves, and says so when somebody else has changed the same record in the meantime.</summary>
    /// <exception cref="ConflictException">The version of the form is no longer the one in the database.</exception>
    internal async Task SaveAsync(CancellationToken cancel)
    {
        try
        {
            await SaveChangesAsync(cancel);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new ConflictException(ex);
        }
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.HasDefaultSchema("public");

        // All BIGINT identity keys use GENERATED ALWAYS AS IDENTITY per DB conventions.
        modelBuilder.UseIdentityAlwaysColumns();

        modelBuilder.ApplyConfigurationsFromAssembly(typeof(MatBiDbContext).Assembly);
    }
}
