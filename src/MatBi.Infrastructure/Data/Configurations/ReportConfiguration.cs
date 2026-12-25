using MatBi.Core;
using MatBi.Core.Enums;
using MatBi.Core.Reports;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MatBi.Infrastructure.Data.Configurations;

internal sealed class ReportConfiguration : IEntityTypeConfiguration<Report>
{
    public void Configure(EntityTypeBuilder<Report> b)
    {
        b.ToTable("Report");
        b.Property(x => x.Name).HasMaxLength(Limits.Name);
        b.Property(x => x.Page).HasMaxLength(20);
        b.Property(x => x.Fields).AsJson();
        b.Property(x => x.Audience).AsJson();
        b.Property(x => x.Plan).AsJson();
        b.Property(x => x.Version).IsConcurrencyToken();
        b.HasIndex(x => x.NextRunAt);
        b.HasOne(x => x.Workspace).WithMany().HasForeignKey(x => x.WorkspaceId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.Dashboard).WithMany().HasForeignKey(x => x.DashboardId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.Owner).WithMany().HasForeignKey(x => x.OwnerId).OnDelete(DeleteBehavior.SetNull);
        b.Property(x => x.DrivePath).HasMaxLength(Limits.Description);
        b.HasOne(x => x.DriveLink).WithMany().HasForeignKey(x => x.DriveLinkId).OnDelete(DeleteBehavior.SetNull);
        b.HasQueryFilter(x => x.Workspace!.UpdateState != UpdateState.Deleted);
    }
}

internal sealed class ReportRunConfiguration : IEntityTypeConfiguration<ReportRun>
{
    public void Configure(EntityTypeBuilder<ReportRun> b)
    {
        b.ToTable("ReportRun");
        b.Property(x => x.Error).HasMaxLength(100);
        b.HasOne(x => x.Report).WithMany(x => x.Runs).HasForeignKey(x => x.ReportId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.OnlyTo).WithMany().HasForeignKey(x => x.OnlyToId).OnDelete(DeleteBehavior.Cascade);
        b.HasQueryFilter(x => x.Report!.Workspace!.UpdateState != UpdateState.Deleted);
    }
}

internal sealed class ReportDeliveryConfiguration : IEntityTypeConfiguration<ReportDelivery>
{
    public void Configure(EntityTypeBuilder<ReportDelivery> b)
    {
        b.ToTable("ReportDelivery");
        b.Property(x => x.Name).HasMaxLength(Limits.Email);
        b.Property(x => x.Email).HasMaxLength(Limits.Email);
        b.Property(x => x.Error).HasMaxLength(100);
        b.HasOne(x => x.Run).WithMany(x => x.Deliveries).HasForeignKey(x => x.ReportRunId).OnDelete(DeleteBehavior.Cascade);
        b.HasQueryFilter(x => x.Run!.Report!.Workspace!.UpdateState != UpdateState.Deleted);
    }
}
