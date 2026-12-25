using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace MatBi.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class Data : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(name: "data"); // the rows of the tables, see TableStore

            migrationBuilder.DropTable(
                name: "ConnectorRun",
                schema: "public");

            migrationBuilder.DropTable(
                name: "DataObjectColumn",
                schema: "public");

            migrationBuilder.DropTable(
                name: "Connector",
                schema: "public");

            migrationBuilder.DropTable(
                name: "DataObject",
                schema: "public");

            migrationBuilder.DropTable(
                name: "Source",
                schema: "public");

            migrationBuilder.CreateTable(
                name: "DataSource",
                schema: "public",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    WorkspaceId = table.Column<long>(type: "bigint", nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Kind = table.Column<int>(type: "integer", nullable: false),
                    Settings = table.Column<string>(type: "jsonb", nullable: false),
                    ProtectedSecret = table.Column<string>(type: "text", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    CreateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreateUserId = table.Column<long>(type: "bigint", nullable: false),
                    UpdateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdateUserId = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DataSource", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DataSource_Workspace_WorkspaceId",
                        column: x => x.WorkspaceId,
                        principalSchema: "public",
                        principalTable: "Workspace",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "DataTable",
                schema: "public",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    WorkspaceId = table.Column<long>(type: "bigint", nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    Kind = table.Column<int>(type: "integer", nullable: false),
                    Physical = table.Column<string>(type: "character varying(63)", maxLength: 63, nullable: true),
                    Rows = table.Column<long>(type: "bigint", nullable: false),
                    LoadedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Calendar = table.Column<string>(type: "jsonb", nullable: true),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    CreateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreateUserId = table.Column<long>(type: "bigint", nullable: false),
                    UpdateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdateUserId = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DataTable", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DataTable_Workspace_WorkspaceId",
                        column: x => x.WorkspaceId,
                        principalSchema: "public",
                        principalTable: "Workspace",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "DataColumn",
                schema: "public",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    DataTableId = table.Column<long>(type: "bigint", nullable: false),
                    SourceName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Number = table.Column<int>(type: "integer", nullable: false),
                    Position = table.Column<int>(type: "integer", nullable: false),
                    Type = table.Column<int>(type: "integer", nullable: false),
                    TypeFixed = table.Column<bool>(type: "boolean", nullable: false),
                    Notation = table.Column<int>(type: "integer", nullable: false),
                    Formula = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    Missing = table.Column<bool>(type: "boolean", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    CreateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreateUserId = table.Column<long>(type: "bigint", nullable: false),
                    UpdateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdateUserId = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DataColumn", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DataColumn_DataTable_DataTableId",
                        column: x => x.DataTableId,
                        principalSchema: "public",
                        principalTable: "DataTable",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Import",
                schema: "public",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    WorkspaceId = table.Column<long>(type: "bigint", nullable: false),
                    DataSourceId = table.Column<long>(type: "bigint", nullable: false),
                    DataTableId = table.Column<long>(type: "bigint", nullable: false),
                    OwnerId = table.Column<long>(type: "bigint", nullable: true),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Read = table.Column<string>(type: "jsonb", nullable: false),
                    Mode = table.Column<int>(type: "integer", nullable: false),
                    NewBy = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Schedule = table.Column<int>(type: "integer", nullable: false),
                    EveryMinutes = table.Column<int>(type: "integer", nullable: true),
                    TimeOfDay = table.Column<TimeOnly>(type: "time without time zone", nullable: true),
                    Weekdays = table.Column<int>(type: "integer", nullable: false),
                    TimeZone = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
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
                    table.PrimaryKey("PK_Import", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Import_Account_OwnerId",
                        column: x => x.OwnerId,
                        principalSchema: "public",
                        principalTable: "Account",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_Import_DataSource_DataSourceId",
                        column: x => x.DataSourceId,
                        principalSchema: "public",
                        principalTable: "DataSource",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Import_DataTable_DataTableId",
                        column: x => x.DataTableId,
                        principalSchema: "public",
                        principalTable: "DataTable",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_Import_Workspace_WorkspaceId",
                        column: x => x.WorkspaceId,
                        principalSchema: "public",
                        principalTable: "Workspace",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ImportRun",
                schema: "public",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    ImportId = table.Column<long>(type: "bigint", nullable: false),
                    State = table.Column<int>(type: "integer", nullable: false),
                    Scheduled = table.Column<bool>(type: "boolean", nullable: false),
                    StartedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    EndedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Rows = table.Column<long>(type: "bigint", nullable: false),
                    Error = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    ErrorValues = table.Column<List<string>>(type: "text[]", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ImportRun", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ImportRun_Import_ImportId",
                        column: x => x.ImportId,
                        principalSchema: "public",
                        principalTable: "Import",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_DataColumn_DataTableId_Number",
                schema: "public",
                table: "DataColumn",
                columns: new[] { "DataTableId", "Number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DataSource_WorkspaceId",
                schema: "public",
                table: "DataSource",
                column: "WorkspaceId");

            migrationBuilder.CreateIndex(
                name: "IX_DataTable_WorkspaceId_Name",
                schema: "public",
                table: "DataTable",
                columns: new[] { "WorkspaceId", "Name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Import_DataSourceId",
                schema: "public",
                table: "Import",
                column: "DataSourceId");

            migrationBuilder.CreateIndex(
                name: "IX_Import_DataTableId",
                schema: "public",
                table: "Import",
                column: "DataTableId");

            migrationBuilder.CreateIndex(
                name: "IX_Import_NextRunAt",
                schema: "public",
                table: "Import",
                column: "NextRunAt");

            migrationBuilder.CreateIndex(
                name: "IX_Import_OwnerId",
                schema: "public",
                table: "Import",
                column: "OwnerId");

            migrationBuilder.CreateIndex(
                name: "IX_Import_WorkspaceId",
                schema: "public",
                table: "Import",
                column: "WorkspaceId");

            migrationBuilder.CreateIndex(
                name: "IX_ImportRun_ImportId_StartedAt",
                schema: "public",
                table: "ImportRun",
                columns: new[] { "ImportId", "StartedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_ImportRun_OneAtATime",
                schema: "public",
                table: "ImportRun",
                column: "ImportId",
                unique: true,
                filter: "\"State\" = 1");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DataColumn",
                schema: "public");

            migrationBuilder.DropTable(
                name: "ImportRun",
                schema: "public");

            migrationBuilder.DropTable(
                name: "Import",
                schema: "public");

            migrationBuilder.DropTable(
                name: "DataSource",
                schema: "public");

            migrationBuilder.DropTable(
                name: "DataTable",
                schema: "public");

            migrationBuilder.CreateTable(
                name: "DataObject",
                schema: "public",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    CreateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreateUserId = table.Column<long>(type: "bigint", nullable: false),
                    IsReadOnly = table.Column<bool>(type: "boolean", nullable: false),
                    Kind = table.Column<int>(type: "integer", nullable: false),
                    LastLoadDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    PhysicalName = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    RowCount = table.Column<long>(type: "bigint", nullable: true),
                    UpdateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdateState = table.Column<int>(type: "integer", nullable: false),
                    UpdateUserId = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DataObject", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Source",
                schema: "public",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    ConfigJson = table.Column<string>(type: "jsonb", nullable: false),
                    CreateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreateUserId = table.Column<long>(type: "bigint", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    Kind = table.Column<int>(type: "integer", nullable: false),
                    Mode = table.Column<int>(type: "integer", nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    SecretCipher = table.Column<byte[]>(type: "bytea", nullable: true),
                    SecretKeyId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    SecretNonce = table.Column<byte[]>(type: "bytea", nullable: true),
                    SecretTag = table.Column<byte[]>(type: "bytea", nullable: true),
                    UpdateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdateState = table.Column<int>(type: "integer", nullable: false),
                    UpdateUserId = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Source", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "DataObjectColumn",
                schema: "public",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    DataObjectId = table.Column<long>(type: "bigint", nullable: false),
                    CreateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreateUserId = table.Column<long>(type: "bigint", nullable: false),
                    Expression = table.Column<string>(type: "text", nullable: true),
                    IsComputed = table.Column<bool>(type: "boolean", nullable: false),
                    IsMeasure = table.Column<bool>(type: "boolean", nullable: false),
                    IsNullable = table.Column<bool>(type: "boolean", nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Ordinal = table.Column<int>(type: "integer", nullable: false),
                    Type = table.Column<int>(type: "integer", nullable: false),
                    UpdateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdateUserId = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DataObjectColumn", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DataObjectColumn_DataObject_DataObjectId",
                        column: x => x.DataObjectId,
                        principalSchema: "public",
                        principalTable: "DataObject",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Connector",
                schema: "public",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    SourceId = table.Column<long>(type: "bigint", nullable: false),
                    CreateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreateUserId = table.Column<long>(type: "bigint", nullable: false),
                    Cron = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    IntervalMinutes = table.Column<int>(type: "integer", nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    NextRunDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Query = table.Column<string>(type: "text", nullable: false),
                    ScheduleType = table.Column<int>(type: "integer", nullable: false),
                    TargetObjectName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    UpdateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdateState = table.Column<int>(type: "integer", nullable: false),
                    UpdateUserId = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Connector", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Connector_Source_SourceId",
                        column: x => x.SourceId,
                        principalSchema: "public",
                        principalTable: "Source",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ConnectorRun",
                schema: "public",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    ConnectorId = table.Column<long>(type: "bigint", nullable: false),
                    CreateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreateUserId = table.Column<long>(type: "bigint", nullable: false),
                    DurationMs = table.Column<int>(type: "integer", nullable: false),
                    ErrorMessage = table.Column<string>(type: "text", nullable: true),
                    FinishedDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    RowCount = table.Column<long>(type: "bigint", nullable: false),
                    StartedDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    Trigger = table.Column<int>(type: "integer", nullable: false),
                    UpdateDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdateUserId = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ConnectorRun", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ConnectorRun_Connector_ConnectorId",
                        column: x => x.ConnectorId,
                        principalSchema: "public",
                        principalTable: "Connector",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Connector_IsActive_NextRunDate",
                schema: "public",
                table: "Connector",
                columns: new[] { "IsActive", "NextRunDate" });

            migrationBuilder.CreateIndex(
                name: "IX_Connector_Name",
                schema: "public",
                table: "Connector",
                column: "Name");

            migrationBuilder.CreateIndex(
                name: "IX_Connector_SourceId",
                schema: "public",
                table: "Connector",
                column: "SourceId");

            migrationBuilder.CreateIndex(
                name: "IX_ConnectorRun_ConnectorId_StartedDate",
                schema: "public",
                table: "ConnectorRun",
                columns: new[] { "ConnectorId", "StartedDate" });

            migrationBuilder.CreateIndex(
                name: "IX_DataObject_Name",
                schema: "public",
                table: "DataObject",
                column: "Name");

            migrationBuilder.CreateIndex(
                name: "IX_DataObjectColumn_DataObjectId",
                schema: "public",
                table: "DataObjectColumn",
                column: "DataObjectId");

            migrationBuilder.CreateIndex(
                name: "IX_Source_Name",
                schema: "public",
                table: "Source",
                column: "Name");
        }
    }
}
