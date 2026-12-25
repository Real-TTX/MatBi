using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace MatBi.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class Model : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DataRelationships",
                schema: "public");

            migrationBuilder.AddColumn<string>(
                name: "Problem",
                schema: "public",
                table: "DataTable",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<List<string>>(
                name: "ProblemValues",
                schema: "public",
                table: "DataTable",
                type: "text[]",
                nullable: false,
                defaultValueSql: "'{}'");

            migrationBuilder.AddColumn<string>(
                name: "Query",
                schema: "public",
                table: "DataTable",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<List<long>>(
                name: "ReleasedFor",
                schema: "public",
                table: "DataTable",
                type: "bigint[]",
                nullable: false,
                defaultValueSql: "'{}'");

            migrationBuilder.AddColumn<bool>(
                name: "Stale",
                schema: "public",
                table: "DataTable",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "Hidden",
                schema: "public",
                table: "DataColumn",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "Measure",
                schema: "public",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    WorkspaceId = table.Column<long>(type: "bigint", nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    Kind = table.Column<int>(type: "integer", nullable: false),
                    DataTableId = table.Column<long>(type: "bigint", nullable: true),
                    ColumnId = table.Column<long>(type: "bigint", nullable: true),
                    NumeratorId = table.Column<long>(type: "bigint", nullable: true),
                    DenominatorId = table.Column<long>(type: "bigint", nullable: true),
                    Formula = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    Format = table.Column<int>(type: "integer", nullable: false),
                    Decimals = table.Column<int>(type: "integer", nullable: false),
                    Currency = table.Column<string>(type: "character varying(5)", maxLength: 5, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    CreateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreateUserId = table.Column<long>(type: "bigint", nullable: false),
                    UpdateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdateUserId = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Measure", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Measure_DataColumn_ColumnId",
                        column: x => x.ColumnId,
                        principalSchema: "public",
                        principalTable: "DataColumn",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_Measure_DataTable_DataTableId",
                        column: x => x.DataTableId,
                        principalSchema: "public",
                        principalTable: "DataTable",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_Measure_Measure_DenominatorId",
                        column: x => x.DenominatorId,
                        principalSchema: "public",
                        principalTable: "Measure",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_Measure_Measure_NumeratorId",
                        column: x => x.NumeratorId,
                        principalSchema: "public",
                        principalTable: "Measure",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_Measure_Workspace_WorkspaceId",
                        column: x => x.WorkspaceId,
                        principalSchema: "public",
                        principalTable: "Workspace",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Relationship",
                schema: "public",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    WorkspaceId = table.Column<long>(type: "bigint", nullable: false),
                    FromTableId = table.Column<long>(type: "bigint", nullable: false),
                    FromColumnId = table.Column<long>(type: "bigint", nullable: false),
                    ToTableId = table.Column<long>(type: "bigint", nullable: false),
                    ToColumnId = table.Column<long>(type: "bigint", nullable: false),
                    Problem = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    CreateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreateUserId = table.Column<long>(type: "bigint", nullable: false),
                    UpdateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdateUserId = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Relationship", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Relationship_DataColumn_FromColumnId",
                        column: x => x.FromColumnId,
                        principalSchema: "public",
                        principalTable: "DataColumn",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_Relationship_DataColumn_ToColumnId",
                        column: x => x.ToColumnId,
                        principalSchema: "public",
                        principalTable: "DataColumn",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_Relationship_DataTable_FromTableId",
                        column: x => x.FromTableId,
                        principalSchema: "public",
                        principalTable: "DataTable",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_Relationship_DataTable_ToTableId",
                        column: x => x.ToTableId,
                        principalSchema: "public",
                        principalTable: "DataTable",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_Relationship_Workspace_WorkspaceId",
                        column: x => x.WorkspaceId,
                        principalSchema: "public",
                        principalTable: "Workspace",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "RowRule",
                schema: "public",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    DataTableId = table.Column<long>(type: "bigint", nullable: false),
                    ColumnId = table.Column<long>(type: "bigint", nullable: false),
                    AccountId = table.Column<long>(type: "bigint", nullable: true),
                    GroupId = table.Column<long>(type: "bigint", nullable: true),
                    Values = table.Column<List<string>>(type: "text[]", nullable: false,
                defaultValueSql: "'{}'"),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    CreateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreateUserId = table.Column<long>(type: "bigint", nullable: false),
                    UpdateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdateUserId = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RowRule", x => x.Id);
                    table.ForeignKey(
                        name: "FK_RowRule_Account_AccountId",
                        column: x => x.AccountId,
                        principalSchema: "public",
                        principalTable: "Account",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_RowRule_DataColumn_ColumnId",
                        column: x => x.ColumnId,
                        principalSchema: "public",
                        principalTable: "DataColumn",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_RowRule_DataTable_DataTableId",
                        column: x => x.DataTableId,
                        principalSchema: "public",
                        principalTable: "DataTable",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_RowRule_Group_GroupId",
                        column: x => x.GroupId,
                        principalSchema: "public",
                        principalTable: "Group",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Measure_ColumnId",
                schema: "public",
                table: "Measure",
                column: "ColumnId");

            migrationBuilder.CreateIndex(
                name: "IX_Measure_DataTableId",
                schema: "public",
                table: "Measure",
                column: "DataTableId");

            migrationBuilder.CreateIndex(
                name: "IX_Measure_DenominatorId",
                schema: "public",
                table: "Measure",
                column: "DenominatorId");

            migrationBuilder.CreateIndex(
                name: "IX_Measure_NumeratorId",
                schema: "public",
                table: "Measure",
                column: "NumeratorId");

            migrationBuilder.CreateIndex(
                name: "IX_Measure_WorkspaceId_Name",
                schema: "public",
                table: "Measure",
                columns: new[] { "WorkspaceId", "Name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Relationship_FromColumnId_ToColumnId",
                schema: "public",
                table: "Relationship",
                columns: new[] { "FromColumnId", "ToColumnId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Relationship_FromTableId",
                schema: "public",
                table: "Relationship",
                column: "FromTableId");

            migrationBuilder.CreateIndex(
                name: "IX_Relationship_ToColumnId",
                schema: "public",
                table: "Relationship",
                column: "ToColumnId");

            migrationBuilder.CreateIndex(
                name: "IX_Relationship_ToTableId",
                schema: "public",
                table: "Relationship",
                column: "ToTableId");

            migrationBuilder.CreateIndex(
                name: "IX_Relationship_WorkspaceId",
                schema: "public",
                table: "Relationship",
                column: "WorkspaceId");

            migrationBuilder.CreateIndex(
                name: "IX_RowRule_AccountId",
                schema: "public",
                table: "RowRule",
                column: "AccountId");

            migrationBuilder.CreateIndex(
                name: "IX_RowRule_ColumnId",
                schema: "public",
                table: "RowRule",
                column: "ColumnId");

            migrationBuilder.CreateIndex(
                name: "IX_RowRule_DataTableId",
                schema: "public",
                table: "RowRule",
                column: "DataTableId");

            migrationBuilder.CreateIndex(
                name: "IX_RowRule_GroupId",
                schema: "public",
                table: "RowRule",
                column: "GroupId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Measure",
                schema: "public");

            migrationBuilder.DropTable(
                name: "Relationship",
                schema: "public");

            migrationBuilder.DropTable(
                name: "RowRule",
                schema: "public");

            migrationBuilder.DropColumn(
                name: "Problem",
                schema: "public",
                table: "DataTable");

            migrationBuilder.DropColumn(
                name: "ProblemValues",
                schema: "public",
                table: "DataTable");

            migrationBuilder.DropColumn(
                name: "Query",
                schema: "public",
                table: "DataTable");

            migrationBuilder.DropColumn(
                name: "ReleasedFor",
                schema: "public",
                table: "DataTable");

            migrationBuilder.DropColumn(
                name: "Stale",
                schema: "public",
                table: "DataTable");

            migrationBuilder.DropColumn(
                name: "Hidden",
                schema: "public",
                table: "DataColumn");

            migrationBuilder.CreateTable(
                name: "DataRelationships",
                schema: "public",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    CreateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreateUserId = table.Column<long>(type: "bigint", nullable: false),
                    LeftColumn = table.Column<string>(type: "text", nullable: false),
                    LeftObjectId = table.Column<long>(type: "bigint", nullable: false),
                    RightColumn = table.Column<string>(type: "text", nullable: false),
                    RightObjectId = table.Column<long>(type: "bigint", nullable: false),
                    UpdateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdateUserId = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DataRelationships", x => x.Id);
                });
        }
    }
}
