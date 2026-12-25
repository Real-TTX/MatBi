using MatBi.Core;
using MatBi.Core.Accounts;
using MatBi.Core.Entities;
using MatBi.Core.Enums;
using MatBi.Core.Workspaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MatBi.Infrastructure.Data.Configurations;

internal sealed class AccountConfiguration : IEntityTypeConfiguration<Account>
{
    public void Configure(EntityTypeBuilder<Account> b)
    {
        b.ToTable("Account");
        b.Property(x => x.Email).HasMaxLength(Limits.Email);
        b.Property(x => x.EmailKey).HasMaxLength(Limits.Email);
        b.Property(x => x.Name).HasMaxLength(Limits.PersonName);
        b.Property(x => x.Language).HasMaxLength(5);
        b.Property(x => x.Version).IsRowVersion();
        b.HasIndex(x => x.EmailKey).IsUnique();
        b.HasIndex(x => x.IdentitySubject).IsUnique();
    }
}

internal sealed class AccountSessionConfiguration : IEntityTypeConfiguration<AccountSession>
{
    public void Configure(EntityTypeBuilder<AccountSession> b)
    {
        b.ToTable("AccountSession");
        b.Property(x => x.UserAgent).HasMaxLength(Limits.UserAgent);
        b.HasIndex(x => x.TokenHash).IsUnique();
        b.HasIndex(x => x.IdentitySessionId);
        b.HasOne(x => x.Account).WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class RecoveryCodeConfiguration : IEntityTypeConfiguration<RecoveryCode>
{
    public void Configure(EntityTypeBuilder<RecoveryCode> b)
    {
        b.ToTable("RecoveryCode");
        b.HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class InvitationConfiguration : IEntityTypeConfiguration<Invitation>
{
    public void Configure(EntityTypeBuilder<Invitation> b)
    {
        b.ToTable("Invitation");
        b.Property(x => x.Email).HasMaxLength(Limits.Email);
        b.Property(x => x.EmailKey).HasMaxLength(Limits.Email);
        b.Property(x => x.Name).HasMaxLength(Limits.PersonName);
        b.HasIndex(x => x.EmailKey).IsUnique();
        b.HasIndex(x => x.TokenHash).IsUnique();
    }
}

internal sealed class GroupConfiguration : IEntityTypeConfiguration<Group>
{
    public void Configure(EntityTypeBuilder<Group> b)
    {
        b.ToTable("Group");
        b.Property(x => x.Name).HasMaxLength(Limits.Name);
        b.Property(x => x.Description).HasMaxLength(Limits.Description);
        b.Property(x => x.Version).IsRowVersion();
        b.HasIndex(x => x.Name).IsUnique();
    }
}

internal sealed class GroupMemberConfiguration : IEntityTypeConfiguration<GroupMember>
{
    public void Configure(EntityTypeBuilder<GroupMember> b)
    {
        b.ToTable("GroupMember");
        b.HasKey(x => new { x.GroupId, x.AccountId });
        b.HasOne(x => x.Group).WithMany(x => x.Members).HasForeignKey(x => x.GroupId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.Account).WithMany(x => x.Groups).HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class WorkspaceConfiguration : IEntityTypeConfiguration<Workspace>
{
    public void Configure(EntityTypeBuilder<Workspace> b)
    {
        b.ToTable("Workspace");
        b.Property(x => x.Name).HasMaxLength(Limits.Name);
        b.Property(x => x.Description).HasMaxLength(Limits.Description);
        b.Property(x => x.Colour).HasMaxLength(7);
        b.Property(x => x.Version).IsRowVersion();
        b.HasQueryFilter(x => x.UpdateState != UpdateState.Deleted);
    }
}

internal sealed class WorkspaceAccessConfiguration : IEntityTypeConfiguration<WorkspaceAccess>
{
    public void Configure(EntityTypeBuilder<WorkspaceAccess> b)
    {
        b.ToTable("WorkspaceAccess", t => t.HasCheckConstraint("CK_WorkspaceAccess_Who", "(\"AccountId\" is null) <> (\"GroupId\" is null)"));
        b.Property(x => x.Version).IsRowVersion();
        b.HasIndex(x => new { x.WorkspaceId, x.AccountId }).IsUnique();
        b.HasIndex(x => new { x.WorkspaceId, x.GroupId }).IsUnique();
        b.HasOne(x => x.Workspace).WithMany(x => x.Access).HasForeignKey(x => x.WorkspaceId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.Account).WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.Group).WithMany().HasForeignKey(x => x.GroupId).OnDelete(DeleteBehavior.Cascade);
        b.HasQueryFilter(x => x.Workspace!.UpdateState != UpdateState.Deleted);
    }
}
