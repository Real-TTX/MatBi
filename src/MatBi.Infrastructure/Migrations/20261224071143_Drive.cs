using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace MatBi.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class Drive : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "OnlyDrive",
                schema: "public",
                table: "ReportRun",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<long>(
                name: "DriveFolder",
                schema: "public",
                table: "Report",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "DriveLinkId",
                schema: "public",
                table: "Report",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DrivePath",
                schema: "public",
                table: "Report",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "DriveLinkId",
                schema: "public",
                table: "DataSource",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "DriveLink",
                schema: "public",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    AccountId = table.Column<long>(type: "bigint", nullable: false),
                    Address = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    Email = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: false),
                    Name = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: false),
                    ProtectedSecret = table.Column<string>(type: "text", nullable: false),
                    CreateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreateUserId = table.Column<long>(type: "bigint", nullable: false),
                    UpdateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdateUserId = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DriveLink", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DriveLink_Account_AccountId",
                        column: x => x.AccountId,
                        principalSchema: "public",
                        principalTable: "Account",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Report_DriveLinkId",
                schema: "public",
                table: "Report",
                column: "DriveLinkId");

            migrationBuilder.CreateIndex(
                name: "IX_DataSource_DriveLinkId",
                schema: "public",
                table: "DataSource",
                column: "DriveLinkId");

            migrationBuilder.CreateIndex(
                name: "IX_DriveLink_AccountId",
                schema: "public",
                table: "DriveLink",
                column: "AccountId",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_DataSource_DriveLink_DriveLinkId",
                schema: "public",
                table: "DataSource",
                column: "DriveLinkId",
                principalSchema: "public",
                principalTable: "DriveLink",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_Report_DriveLink_DriveLinkId",
                schema: "public",
                table: "Report",
                column: "DriveLinkId",
                principalSchema: "public",
                principalTable: "DriveLink",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_DataSource_DriveLink_DriveLinkId",
                schema: "public",
                table: "DataSource");

            migrationBuilder.DropForeignKey(
                name: "FK_Report_DriveLink_DriveLinkId",
                schema: "public",
                table: "Report");

            migrationBuilder.DropTable(
                name: "DriveLink",
                schema: "public");

            migrationBuilder.DropIndex(
                name: "IX_Report_DriveLinkId",
                schema: "public",
                table: "Report");

            migrationBuilder.DropIndex(
                name: "IX_DataSource_DriveLinkId",
                schema: "public",
                table: "DataSource");

            migrationBuilder.DropColumn(
                name: "OnlyDrive",
                schema: "public",
                table: "ReportRun");

            migrationBuilder.DropColumn(
                name: "DriveFolder",
                schema: "public",
                table: "Report");

            migrationBuilder.DropColumn(
                name: "DriveLinkId",
                schema: "public",
                table: "Report");

            migrationBuilder.DropColumn(
                name: "DrivePath",
                schema: "public",
                table: "Report");

            migrationBuilder.DropColumn(
                name: "DriveLinkId",
                schema: "public",
                table: "DataSource");
        }
    }
}
