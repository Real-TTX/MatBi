using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace MatBi.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class Alarms : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Alarm",
                schema: "public",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    WorkspaceId = table.Column<long>(type: "bigint", nullable: false),
                    OwnerId = table.Column<long>(type: "bigint", nullable: true),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Query = table.Column<string>(type: "jsonb", nullable: false),
                    Rule = table.Column<int>(type: "integer", nullable: false),
                    Limit = table.Column<decimal>(type: "numeric", nullable: false),
                    AfterData = table.Column<bool>(type: "boolean", nullable: false),
                    Plan = table.Column<string>(type: "jsonb", nullable: false),
                    QuietFrom = table.Column<TimeOnly>(type: "time without time zone", nullable: true),
                    QuietTo = table.Column<TimeOnly>(type: "time without time zone", nullable: true),
                    Audience = table.Column<string>(type: "jsonb", nullable: false),
                    Paused = table.Column<bool>(type: "boolean", nullable: false),
                    NextRunAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Due = table.Column<bool>(type: "boolean", nullable: false),
                    QuietEndsAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CheckedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Problem = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    FailureMailedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    CreateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreateUserId = table.Column<long>(type: "bigint", nullable: false),
                    UpdateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdateUserId = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Alarm", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Alarm_Account_OwnerId",
                        column: x => x.OwnerId,
                        principalSchema: "public",
                        principalTable: "Account",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_Alarm_Workspace_WorkspaceId",
                        column: x => x.WorkspaceId,
                        principalSchema: "public",
                        principalTable: "Workspace",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "AlarmEvent",
                schema: "public",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    AlarmId = table.Column<long>(type: "bigint", nullable: false),
                    AccountId = table.Column<long>(type: "bigint", nullable: false),
                    At = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Active = table.Column<bool>(type: "boolean", nullable: false),
                    Value = table.Column<decimal>(type: "numeric", nullable: true),
                    Before = table.Column<decimal>(type: "numeric", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AlarmEvent", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AlarmEvent_Account_AccountId",
                        column: x => x.AccountId,
                        principalSchema: "public",
                        principalTable: "Account",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_AlarmEvent_Alarm_AlarmId",
                        column: x => x.AlarmId,
                        principalSchema: "public",
                        principalTable: "Alarm",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "AlarmState",
                schema: "public",
                columns: table => new
                {
                    AlarmId = table.Column<long>(type: "bigint", nullable: false),
                    AccountId = table.Column<long>(type: "bigint", nullable: false),
                    Active = table.Column<bool>(type: "boolean", nullable: false),
                    Told = table.Column<bool>(type: "boolean", nullable: false),
                    Since = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Value = table.Column<decimal>(type: "numeric", nullable: true),
                    Before = table.Column<decimal>(type: "numeric", nullable: true),
                    Problem = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AlarmState", x => new { x.AlarmId, x.AccountId });
                    table.ForeignKey(
                        name: "FK_AlarmState_Account_AccountId",
                        column: x => x.AccountId,
                        principalSchema: "public",
                        principalTable: "Account",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_AlarmState_Alarm_AlarmId",
                        column: x => x.AlarmId,
                        principalSchema: "public",
                        principalTable: "Alarm",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Alarm_NextRunAt",
                schema: "public",
                table: "Alarm",
                column: "NextRunAt");

            migrationBuilder.CreateIndex(
                name: "IX_Alarm_OwnerId",
                schema: "public",
                table: "Alarm",
                column: "OwnerId");

            migrationBuilder.CreateIndex(
                name: "IX_Alarm_WorkspaceId",
                schema: "public",
                table: "Alarm",
                column: "WorkspaceId");

            migrationBuilder.CreateIndex(
                name: "IX_AlarmEvent_AccountId",
                schema: "public",
                table: "AlarmEvent",
                column: "AccountId");

            migrationBuilder.CreateIndex(
                name: "IX_AlarmEvent_AlarmId_AccountId_At",
                schema: "public",
                table: "AlarmEvent",
                columns: new[] { "AlarmId", "AccountId", "At" });

            migrationBuilder.CreateIndex(
                name: "IX_AlarmState_AccountId",
                schema: "public",
                table: "AlarmState",
                column: "AccountId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AlarmEvent",
                schema: "public");

            migrationBuilder.DropTable(
                name: "AlarmState",
                schema: "public");

            migrationBuilder.DropTable(
                name: "Alarm",
                schema: "public");
        }
    }
}
