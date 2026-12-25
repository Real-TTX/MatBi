using MatBi.Core.Accounts;
using MatBi.Core.Ai;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MatBi.Infrastructure.Data.Configurations;

internal sealed class AiProfileConfiguration : IEntityTypeConfiguration<AiProfile>
{
    public void Configure(EntityTypeBuilder<AiProfile> b)
    {
        b.ToTable("AiProfile");
        b.Property(x => x.Preset).HasMaxLength(40);
        b.Property(x => x.Url).HasMaxLength(300);
        b.Property(x => x.Model).HasMaxLength(200);
        b.Property(x => x.Version).IsRowVersion();
    }
}

internal sealed class AiRunConfiguration : IEntityTypeConfiguration<AiRun>
{
    public void Configure(EntityTypeBuilder<AiRun> b)
    {
        b.ToTable("AiRun");
        b.Property(x => x.Provider).HasMaxLength(100);
        b.Property(x => x.Model).HasMaxLength(200);
        b.Property(x => x.Error).HasMaxLength(2000);
        b.HasIndex(x => x.StartDate);
        b.HasIndex(x => new { x.AccountId, x.StartDate });
        b.HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.SetNull);
        b.HasOne<Core.Entities.Workspace>().WithMany().HasForeignKey(x => x.WorkspaceId).OnDelete(DeleteBehavior.SetNull);
        b.HasMany(x => x.Steps).WithOne().HasForeignKey(x => x.AiRunId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class ToolLinkConfiguration : IEntityTypeConfiguration<ToolLink>
{
    public void Configure(EntityTypeBuilder<ToolLink> b)
    {
        b.ToTable("ToolLink");
        b.HasKey(x => x.AccountId);
        b.Property(x => x.AccountId).ValueGeneratedNever();
        b.Property(x => x.Person).HasMaxLength(100);
        b.Property(x => x.CodeHash).HasMaxLength(64);
        b.HasIndex(x => x.Person).IsUnique();
        b.HasIndex(x => x.CodeHash).IsUnique();
        b.HasOne(x => x.Account).WithOne().HasForeignKey<ToolLink>(x => x.AccountId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class AiRunStepConfiguration : IEntityTypeConfiguration<AiRunStep>
{
    public void Configure(EntityTypeBuilder<AiRunStep> b) => b.ToTable("AiRunStep");
}
