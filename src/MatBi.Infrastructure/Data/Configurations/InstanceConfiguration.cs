using MatBi.Core.Instance;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MatBi.Infrastructure.Data.Configurations;

internal sealed class SystemSettingConfiguration : IEntityTypeConfiguration<SystemSetting>
{
    public void Configure(EntityTypeBuilder<SystemSetting> b)
    {
        b.ToTable("SystemSetting");
        b.Property(x => x.PublicUrl).HasMaxLength(300);
    }
}

internal sealed class NoticeConfiguration : IEntityTypeConfiguration<Notice>
{
    public void Configure(EntityTypeBuilder<Notice> b)
    {
        b.ToTable("Notice");
        b.Property(x => x.Key).HasMaxLength(100);
        b.HasIndex(x => x.NextAt);
    }
}

internal sealed class OutgoingMailConfiguration : IEntityTypeConfiguration<OutgoingMail>
{
    public void Configure(EntityTypeBuilder<OutgoingMail> b)
    {
        b.ToTable("OutgoingMail");
        b.Property(x => x.To).HasMaxLength(Core.Limits.Email);
        b.Property(x => x.Error).HasMaxLength(300);
        b.HasIndex(x => x.NextAt);
        b.HasOne(x => x.ReportDelivery).WithMany().HasForeignKey(x => x.ReportDeliveryId).OnDelete(DeleteBehavior.Cascade); // whoever deletes a report does not want it sent any more
    }
}
