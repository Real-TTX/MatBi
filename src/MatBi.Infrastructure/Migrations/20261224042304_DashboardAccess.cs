using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace MatBi.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class DashboardAccess : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "AccountId",
                schema: "public",
                table: "DashboardImage",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "Limited",
                schema: "public",
                table: "Dashboard",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "Offer",
                schema: "public",
                table: "Dashboard",
                type: "jsonb",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "DashboardAccess",
                schema: "public",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    DashboardId = table.Column<long>(type: "bigint", nullable: false),
                    AccountId = table.Column<long>(type: "bigint", nullable: true),
                    GroupId = table.Column<long>(type: "bigint", nullable: true),
                    Level = table.Column<int>(type: "integer", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    CreateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreateUserId = table.Column<long>(type: "bigint", nullable: false),
                    UpdateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdateUserId = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DashboardAccess", x => x.Id);
                    table.CheckConstraint("CK_DashboardAccess_Who", "(\"AccountId\" is null) <> (\"GroupId\" is null)");
                    table.ForeignKey(
                        name: "FK_DashboardAccess_Account_AccountId",
                        column: x => x.AccountId,
                        principalSchema: "public",
                        principalTable: "Account",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_DashboardAccess_Dashboard_DashboardId",
                        column: x => x.DashboardId,
                        principalSchema: "public",
                        principalTable: "Dashboard",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_DashboardAccess_Group_GroupId",
                        column: x => x.GroupId,
                        principalSchema: "public",
                        principalTable: "Group",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_DashboardImage_AccountId",
                schema: "public",
                table: "DashboardImage",
                column: "AccountId");

            migrationBuilder.CreateIndex(
                name: "IX_DashboardAccess_AccountId",
                schema: "public",
                table: "DashboardAccess",
                column: "AccountId");

            migrationBuilder.CreateIndex(
                name: "IX_DashboardAccess_DashboardId_AccountId",
                schema: "public",
                table: "DashboardAccess",
                columns: new[] { "DashboardId", "AccountId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DashboardAccess_DashboardId_GroupId",
                schema: "public",
                table: "DashboardAccess",
                columns: new[] { "DashboardId", "GroupId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DashboardAccess_GroupId",
                schema: "public",
                table: "DashboardAccess",
                column: "GroupId");

            migrationBuilder.AddForeignKey(
                name: "FK_DashboardImage_Account_AccountId",
                schema: "public",
                table: "DashboardImage",
                column: "AccountId",
                principalSchema: "public",
                principalTable: "Account",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_DashboardImage_Account_AccountId",
                schema: "public",
                table: "DashboardImage");

            migrationBuilder.DropTable(
                name: "DashboardAccess",
                schema: "public");

            migrationBuilder.DropIndex(
                name: "IX_DashboardImage_AccountId",
                schema: "public",
                table: "DashboardImage");

            migrationBuilder.DropColumn(
                name: "AccountId",
                schema: "public",
                table: "DashboardImage");

            migrationBuilder.DropColumn(
                name: "Limited",
                schema: "public",
                table: "Dashboard");

            migrationBuilder.DropColumn(
                name: "Offer",
                schema: "public",
                table: "Dashboard");
        }
    }
}
