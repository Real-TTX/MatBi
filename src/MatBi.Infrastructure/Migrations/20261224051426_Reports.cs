using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace MatBi.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class Reports : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<byte[]>(
                name: "File",
                schema: "public",
                table: "OutgoingMail",
                type: "bytea",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "ReportDeliveryId",
                schema: "public",
                table: "OutgoingMail",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Report",
                schema: "public",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    WorkspaceId = table.Column<long>(type: "bigint", nullable: false),
                    DashboardId = table.Column<long>(type: "bigint", nullable: false),
                    OwnerId = table.Column<long>(type: "bigint", nullable: true),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Page = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    Fields = table.Column<string>(type: "jsonb", nullable: false),
                    Pdf = table.Column<bool>(type: "boolean", nullable: false),
                    Figures = table.Column<bool>(type: "boolean", nullable: false),
                    Summary = table.Column<bool>(type: "boolean", nullable: false),
                    Audience = table.Column<string>(type: "jsonb", nullable: false),
                    Plan = table.Column<string>(type: "jsonb", nullable: false),
                    Paused = table.Column<bool>(type: "boolean", nullable: false),
                    NextRunAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    FailureMailedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    CreateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreateUserId = table.Column<long>(type: "bigint", nullable: false),
                    UpdateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdateUserId = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Report", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Report_Account_OwnerId",
                        column: x => x.OwnerId,
                        principalSchema: "public",
                        principalTable: "Account",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_Report_Dashboard_DashboardId",
                        column: x => x.DashboardId,
                        principalSchema: "public",
                        principalTable: "Dashboard",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_Report_Workspace_WorkspaceId",
                        column: x => x.WorkspaceId,
                        principalSchema: "public",
                        principalTable: "Workspace",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ReportRun",
                schema: "public",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    ReportId = table.Column<long>(type: "bigint", nullable: false),
                    State = table.Column<int>(type: "integer", nullable: false),
                    OnlyToId = table.Column<long>(type: "bigint", nullable: true),
                    StartedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    EndedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Error = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReportRun", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ReportRun_Account_OnlyToId",
                        column: x => x.OnlyToId,
                        principalSchema: "public",
                        principalTable: "Account",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ReportRun_Report_ReportId",
                        column: x => x.ReportId,
                        principalSchema: "public",
                        principalTable: "Report",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ReportDelivery",
                schema: "public",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    ReportRunId = table.Column<long>(type: "bigint", nullable: false),
                    Name = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: false),
                    Email = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: false),
                    Outside = table.Column<bool>(type: "boolean", nullable: false),
                    State = table.Column<int>(type: "integer", nullable: false),
                    Error = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    At = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReportDelivery", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ReportDelivery_ReportRun_ReportRunId",
                        column: x => x.ReportRunId,
                        principalSchema: "public",
                        principalTable: "ReportRun",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_OutgoingMail_ReportDeliveryId",
                schema: "public",
                table: "OutgoingMail",
                column: "ReportDeliveryId");

            migrationBuilder.CreateIndex(
                name: "IX_Report_DashboardId",
                schema: "public",
                table: "Report",
                column: "DashboardId");

            migrationBuilder.CreateIndex(
                name: "IX_Report_NextRunAt",
                schema: "public",
                table: "Report",
                column: "NextRunAt");

            migrationBuilder.CreateIndex(
                name: "IX_Report_OwnerId",
                schema: "public",
                table: "Report",
                column: "OwnerId");

            migrationBuilder.CreateIndex(
                name: "IX_Report_WorkspaceId",
                schema: "public",
                table: "Report",
                column: "WorkspaceId");

            migrationBuilder.CreateIndex(
                name: "IX_ReportDelivery_ReportRunId",
                schema: "public",
                table: "ReportDelivery",
                column: "ReportRunId");

            migrationBuilder.CreateIndex(
                name: "IX_ReportRun_OnlyToId",
                schema: "public",
                table: "ReportRun",
                column: "OnlyToId");

            migrationBuilder.CreateIndex(
                name: "IX_ReportRun_ReportId",
                schema: "public",
                table: "ReportRun",
                column: "ReportId");

            migrationBuilder.AddForeignKey(
                name: "FK_OutgoingMail_ReportDelivery_ReportDeliveryId",
                schema: "public",
                table: "OutgoingMail",
                column: "ReportDeliveryId",
                principalSchema: "public",
                principalTable: "ReportDelivery",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_OutgoingMail_ReportDelivery_ReportDeliveryId",
                schema: "public",
                table: "OutgoingMail");

            migrationBuilder.DropTable(
                name: "ReportDelivery",
                schema: "public");

            migrationBuilder.DropTable(
                name: "ReportRun",
                schema: "public");

            migrationBuilder.DropTable(
                name: "Report",
                schema: "public");

            migrationBuilder.DropIndex(
                name: "IX_OutgoingMail_ReportDeliveryId",
                schema: "public",
                table: "OutgoingMail");

            migrationBuilder.DropColumn(
                name: "File",
                schema: "public",
                table: "OutgoingMail");

            migrationBuilder.DropColumn(
                name: "ReportDeliveryId",
                schema: "public",
                table: "OutgoingMail");
        }
    }
}
