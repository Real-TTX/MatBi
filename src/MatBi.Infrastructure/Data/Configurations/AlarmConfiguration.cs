using MatBi.Core;
using MatBi.Core.Alarms;
using MatBi.Core.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MatBi.Infrastructure.Data.Configurations;

internal sealed class AlarmConfiguration : IEntityTypeConfiguration<Alarm>
{
    public void Configure(EntityTypeBuilder<Alarm> b)
    {
        b.ToTable("Alarm");
        b.Property(x => x.Name).HasMaxLength(Limits.Name);
        b.Property(x => x.Problem).HasMaxLength(100);
        b.Property(x => x.Query).AsJson();
        b.Property(x => x.Plan).AsJson();
        b.Property(x => x.Audience).AsJson();
        b.Property(x => x.Version).IsConcurrencyToken();
        b.HasIndex(x => x.NextRunAt);
        b.HasOne(x => x.Workspace).WithMany().HasForeignKey(x => x.WorkspaceId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.Owner).WithMany().HasForeignKey(x => x.OwnerId).OnDelete(DeleteBehavior.SetNull);
        b.HasQueryFilter(x => x.Workspace!.UpdateState != UpdateState.Deleted);
    }
}

internal sealed class AlarmStateConfiguration : IEntityTypeConfiguration<AlarmState>
{
    public void Configure(EntityTypeBuilder<AlarmState> b)
    {
        b.ToTable("AlarmState");
        b.HasKey(x => new { x.AlarmId, x.AccountId });
        b.Property(x => x.Problem).HasMaxLength(100);
        b.HasOne(x => x.Alarm).WithMany(x => x.States).HasForeignKey(x => x.AlarmId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.Account).WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Cascade);
        b.HasQueryFilter(x => x.Alarm!.Workspace!.UpdateState != UpdateState.Deleted);
    }
}

internal sealed class AlarmEventConfiguration : IEntityTypeConfiguration<AlarmEvent>
{
    public void Configure(EntityTypeBuilder<AlarmEvent> b)
    {
        b.ToTable("AlarmEvent");
        b.HasIndex(x => new { x.AlarmId, x.AccountId, x.At });
        b.HasOne(x => x.Alarm).WithMany(x => x.Events).HasForeignKey(x => x.AlarmId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.Account).WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Cascade);
        b.HasQueryFilter(x => x.Alarm!.Workspace!.UpdateState != UpdateState.Deleted);
    }
}
