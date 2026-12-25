using System.Text.Json;
using MatBi.Core;
using MatBi.Core.Accounts;
using MatBi.Core.Data;
using MatBi.Core.Enums;
using MatBi.Core.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MatBi.Infrastructure.Data.Configurations;

internal static class JsonColumn
{
    public static PropertyBuilder<T> AsJson<T>(this PropertyBuilder<T> property) where T : class? => property.HasColumnType("jsonb").HasConversion(
        x => JsonSerializer.Serialize(x, JsonSerializerOptions.Default), x => JsonSerializer.Deserialize<T>(x, JsonSerializerOptions.Default)!);
}

internal sealed class DataSourceConfiguration : IEntityTypeConfiguration<DataSource>
{
    public void Configure(EntityTypeBuilder<DataSource> b)
    {
        b.ToTable("DataSource");
        b.Property(x => x.Name).HasMaxLength(Limits.Name);
        b.Property(x => x.Settings).AsJson();
        b.Property(x => x.Version).IsRowVersion();
        b.HasOne(x => x.Workspace).WithMany().HasForeignKey(x => x.WorkspaceId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.DriveLink).WithMany().HasForeignKey(x => x.DriveLinkId).OnDelete(DeleteBehavior.SetNull);
        b.HasQueryFilter(x => x.Workspace!.UpdateState != UpdateState.Deleted);
    }
}

internal sealed class DriveLinkConfiguration : IEntityTypeConfiguration<DriveLink>
{
    public void Configure(EntityTypeBuilder<DriveLink> b)
    {
        b.ToTable("DriveLink");
        b.Property(x => x.Address).HasMaxLength(300);
        b.Property(x => x.Email).HasMaxLength(Limits.Email);
        b.Property(x => x.Name).HasMaxLength(Limits.Email);
        b.HasIndex(x => x.AccountId).IsUnique();
        b.HasOne(x => x.Account).WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class ImportConfiguration : IEntityTypeConfiguration<Import>
{
    public void Configure(EntityTypeBuilder<Import> b)
    {
        b.ToTable("Import");
        b.Property(x => x.Name).HasMaxLength(Limits.Name);
        b.Property(x => x.NewBy).HasMaxLength(Limits.ColumnName);
        b.Property(x => x.KeyBy).HasMaxLength(Limits.ColumnName);
        b.Property(x => x.State).HasMaxLength(2000);
        b.Property(x => x.TimeZone).HasMaxLength(100);
        b.Property(x => x.Read).AsJson();
        b.Ignore(x => x.Plan);
        b.Property(x => x.Version).IsConcurrencyToken(); // counted by the services: runs change the row too, and must not disturb an open form
        b.HasIndex(x => x.NextRunAt);
        b.HasOne(x => x.Workspace).WithMany().HasForeignKey(x => x.WorkspaceId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.DataSource).WithMany().HasForeignKey(x => x.DataSourceId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.DataTable).WithMany().HasForeignKey(x => x.DataTableId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.Owner).WithMany().HasForeignKey(x => x.OwnerId).OnDelete(DeleteBehavior.SetNull);
        b.HasQueryFilter(x => x.Workspace!.UpdateState != UpdateState.Deleted);
    }
}

internal sealed class ImportRunConfiguration : IEntityTypeConfiguration<ImportRun>
{
    /// <summary>One import has one run at a time. The database says so, also when two ask at the same moment.</summary>
    public const string OneAtATime = "IX_ImportRun_OneAtATime";

    public void Configure(EntityTypeBuilder<ImportRun> b)
    {
        b.ToTable("ImportRun");
        b.Property(x => x.Error).HasMaxLength(100);
        b.HasIndex(x => new { x.ImportId, x.StartedAt });
        b.HasIndex(x => x.ImportId).IsUnique().HasFilter($"\"State\" = {(int)RunState.Running}").HasDatabaseName(OneAtATime);
        b.HasOne(x => x.Import).WithMany(x => x.Runs).HasForeignKey(x => x.ImportId).OnDelete(DeleteBehavior.Cascade);
        b.HasQueryFilter(x => x.Import!.Workspace!.UpdateState != UpdateState.Deleted);
    }
}

internal sealed class DataTableConfiguration : IEntityTypeConfiguration<DataTable>
{
    public void Configure(EntityTypeBuilder<DataTable> b)
    {
        b.ToTable("DataTable");
        b.Property(x => x.Name).HasMaxLength(Limits.Name);
        b.Property(x => x.Description).HasMaxLength(Limits.Description);
        b.Property(x => x.Physical).HasMaxLength(63);
        b.Property(x => x.Calendar).AsJson();
        b.Property(x => x.Query).AsJson();
        b.Property(x => x.Problem).HasMaxLength(100);
        b.Property(x => x.Version).IsConcurrencyToken(); // counted by the services: runs change the row too, and must not disturb an open form
        b.HasIndex(x => new { x.WorkspaceId, x.Name }).IsUnique();
        b.HasOne(x => x.Workspace).WithMany().HasForeignKey(x => x.WorkspaceId).OnDelete(DeleteBehavior.Cascade);
        b.HasQueryFilter(x => x.Workspace!.UpdateState != UpdateState.Deleted);
    }
}

internal sealed class RelationshipConfiguration : IEntityTypeConfiguration<Relationship>
{
    public void Configure(EntityTypeBuilder<Relationship> b)
    {
        b.ToTable("Relationship");
        b.Property(x => x.Problem).HasMaxLength(100);
        b.Property(x => x.Version).IsConcurrencyToken(); // counted by the service: the check after an import changes the row too
        b.HasIndex(x => new { x.FromColumnId, x.ToColumnId }).IsUnique();
        b.HasOne(x => x.Workspace).WithMany().HasForeignKey(x => x.WorkspaceId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.FromTable).WithMany().HasForeignKey(x => x.FromTableId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.ToTable).WithMany().HasForeignKey(x => x.ToTableId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.FromColumn).WithMany().HasForeignKey(x => x.FromColumnId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.ToColumn).WithMany().HasForeignKey(x => x.ToColumnId).OnDelete(DeleteBehavior.Cascade);
        b.HasQueryFilter(x => x.Workspace!.UpdateState != UpdateState.Deleted);
    }
}

internal sealed class MeasureConfiguration : IEntityTypeConfiguration<Measure>
{
    public void Configure(EntityTypeBuilder<Measure> b)
    {
        b.ToTable("Measure");
        b.Property(x => x.Name).HasMaxLength(Limits.Name);
        b.Property(x => x.Description).HasMaxLength(Limits.Description);
        b.Property(x => x.Formula).HasMaxLength(4000);
        b.Property(x => x.Origin).HasMaxLength(100);
        b.Property(x => x.Currency).HasMaxLength(5);
        b.Property(x => x.Version).IsRowVersion();
        b.HasIndex(x => new { x.WorkspaceId, x.Name }).IsUnique();
        b.HasOne(x => x.Workspace).WithMany().HasForeignKey(x => x.WorkspaceId).OnDelete(DeleteBehavior.Cascade);
        // the services refuse to delete what a measure needs; only with the workspace everything goes
        b.HasOne(x => x.DataTable).WithMany().HasForeignKey(x => x.DataTableId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.Column).WithMany().HasForeignKey(x => x.ColumnId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.Numerator).WithMany().HasForeignKey(x => x.NumeratorId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.Denominator).WithMany().HasForeignKey(x => x.DenominatorId).OnDelete(DeleteBehavior.Cascade);
        b.HasQueryFilter(x => x.Workspace!.UpdateState != UpdateState.Deleted);
    }
}

internal sealed class RowRuleConfiguration : IEntityTypeConfiguration<RowRule>
{
    public void Configure(EntityTypeBuilder<RowRule> b)
    {
        b.ToTable("RowRule");
        b.Property(x => x.Version).IsRowVersion();
        b.HasOne(x => x.DataTable).WithMany().HasForeignKey(x => x.DataTableId).OnDelete(DeleteBehavior.Cascade);
        // a rule that vanished with its column, its person or its group would open the table
        b.HasOne(x => x.Column).WithMany().HasForeignKey(x => x.ColumnId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne(x => x.Account).WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.SetNull);
        b.HasOne(x => x.Group).WithMany().HasForeignKey(x => x.GroupId).OnDelete(DeleteBehavior.SetNull);
        b.HasQueryFilter(x => x.DataTable!.Workspace!.UpdateState != UpdateState.Deleted);
    }
}

internal sealed class DataColumnConfiguration : IEntityTypeConfiguration<DataColumn>
{
    public void Configure(EntityTypeBuilder<DataColumn> b)
    {
        b.ToTable("DataColumn");
        b.Property(x => x.SourceName).HasMaxLength(Limits.ColumnName);
        b.Property(x => x.Name).HasMaxLength(Limits.ColumnName);
        b.Property(x => x.Formula).HasMaxLength(4000);
        b.Property(x => x.Version).IsRowVersion();
        b.HasIndex(x => new { x.DataTableId, x.Number }).IsUnique();
        b.HasOne(x => x.DataTable).WithMany(x => x.Columns).HasForeignKey(x => x.DataTableId).OnDelete(DeleteBehavior.Cascade);
        b.HasQueryFilter(x => x.DataTable!.Workspace!.UpdateState != UpdateState.Deleted);
    }
}
