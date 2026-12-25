using System.Text.Json;
using MatBi.Core;
using MatBi.Core.Dashboards;
using MatBi.Core.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MatBi.Infrastructure.Data.Configurations;

internal sealed class DashboardConfiguration : IEntityTypeConfiguration<Dashboard>
{
    public void Configure(EntityTypeBuilder<Dashboard> b)
    {
        b.ToTable("Dashboard");
        b.Property(x => x.Name).HasMaxLength(Limits.Name);
        b.Property(x => x.Description).HasMaxLength(Limits.Description);
        b.Property(x => x.Draft).AsDocument();
        b.Property(x => x.Offer).HasColumnType("jsonb").HasConversion(x => JsonSerializer.Serialize(x, DashboardDocument.Json), x => JsonSerializer.Deserialize<DashboardOffer>(x, DashboardDocument.Json));
        b.Property(x => x.Revision).IsConcurrencyToken(); // counted by the service with every saving of the draft
        b.Property(x => x.Version).IsConcurrencyToken(); // counted by the service with name and description, so that the draft does not disturb their form
        b.HasOne(x => x.Workspace).WithMany().HasForeignKey(x => x.WorkspaceId).OnDelete(DeleteBehavior.Cascade);
        b.HasQueryFilter(x => x.Workspace!.UpdateState != UpdateState.Deleted);
    }
}

internal sealed class DashboardAccessConfiguration : IEntityTypeConfiguration<DashboardAccess>
{
    public void Configure(EntityTypeBuilder<DashboardAccess> b)
    {
        b.ToTable("DashboardAccess", t => t.HasCheckConstraint("CK_DashboardAccess_Who", "(\"AccountId\" is null) <> (\"GroupId\" is null)"));
        b.Property(x => x.Version).IsRowVersion();
        b.HasIndex(x => new { x.DashboardId, x.AccountId }).IsUnique();
        b.HasIndex(x => new { x.DashboardId, x.GroupId }).IsUnique();
        b.HasOne(x => x.Dashboard).WithMany(x => x.Access).HasForeignKey(x => x.DashboardId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.Account).WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.Group).WithMany().HasForeignKey(x => x.GroupId).OnDelete(DeleteBehavior.Cascade);
        b.HasQueryFilter(x => x.Dashboard!.Workspace!.UpdateState != UpdateState.Deleted);
    }
}

internal sealed class DashboardLinkConfiguration : IEntityTypeConfiguration<DashboardLink>
{
    public void Configure(EntityTypeBuilder<DashboardLink> b)
    {
        b.ToTable("DashboardLink");
        b.Property(x => x.Name).HasMaxLength(Limits.Name);
        b.Property(x => x.Rights).AsJson();
        b.Property(x => x.Version).IsConcurrencyToken();
        b.HasIndex(x => x.TokenHash).IsUnique();
        b.HasOne(x => x.Dashboard).WithMany().HasForeignKey(x => x.DashboardId).OnDelete(DeleteBehavior.Cascade);
        b.HasQueryFilter(x => x.Dashboard!.Workspace!.UpdateState != UpdateState.Deleted);
    }
}

internal sealed class DashboardVersionConfiguration : IEntityTypeConfiguration<DashboardVersion>
{
    public void Configure(EntityTypeBuilder<DashboardVersion> b)
    {
        b.ToTable("DashboardVersion");
        b.Property(x => x.Document).AsDocument();
        b.HasIndex(x => new { x.DashboardId, x.Number }).IsUnique();
        b.HasOne(x => x.Dashboard).WithMany(x => x.Versions).HasForeignKey(x => x.DashboardId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.Account).WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.SetNull);
        b.HasQueryFilter(x => x.Dashboard!.Workspace!.UpdateState != UpdateState.Deleted);
    }
}

internal sealed class DashboardFavouriteConfiguration : IEntityTypeConfiguration<DashboardFavourite>
{
    public void Configure(EntityTypeBuilder<DashboardFavourite> b)
    {
        b.ToTable("DashboardFavourite");
        b.HasKey(x => new { x.AccountId, x.DashboardId });
        b.HasOne(x => x.Dashboard).WithMany(x => x.Favourites).HasForeignKey(x => x.DashboardId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.Account).WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Cascade);
        b.HasQueryFilter(x => x.Dashboard!.Workspace!.UpdateState != UpdateState.Deleted);
    }
}

internal sealed class HomePinConfiguration : IEntityTypeConfiguration<HomePin>
{
    public void Configure(EntityTypeBuilder<HomePin> b)
    {
        b.ToTable("HomePin");
        b.Property(x => x.Tile).HasMaxLength(40);
        b.HasIndex(x => new { x.DashboardId, x.AccountId, x.Tile }).IsUnique().AreNullsDistinct(false);
        b.HasOne(x => x.Dashboard).WithMany().HasForeignKey(x => x.DashboardId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.Account).WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Cascade);
        b.HasQueryFilter(x => x.Dashboard!.Workspace!.UpdateState != UpdateState.Deleted);
    }
}

internal sealed class DashboardImageConfiguration : IEntityTypeConfiguration<DashboardImage>
{
    public void Configure(EntityTypeBuilder<DashboardImage> b)
    {
        b.ToTable("DashboardImage");
        b.Property(x => x.Name).HasMaxLength(Limits.Name);
        b.Property(x => x.Type).HasMaxLength(50);
        b.HasOne(x => x.Account).WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.SetNull);
        b.HasOne(x => x.Workspace).WithMany().HasForeignKey(x => x.WorkspaceId).OnDelete(DeleteBehavior.Cascade);
        b.HasQueryFilter(x => x.Workspace!.UpdateState != UpdateState.Deleted);
    }
}

file static class DocumentColumn
{
    public static void AsDocument(this PropertyBuilder<DashboardDocument> property) => property.HasColumnType("jsonb").HasConversion(
        x => JsonSerializer.Serialize(x, DashboardDocument.Json), x => JsonSerializer.Deserialize<DashboardDocument>(x, DashboardDocument.Json)!);
}
