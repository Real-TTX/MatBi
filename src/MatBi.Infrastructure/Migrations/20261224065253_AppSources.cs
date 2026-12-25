using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MatBi.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AppSources : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "AllowLocal",
                schema: "public",
                table: "SystemSetting",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "Origin",
                schema: "public",
                table: "Measure",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "FullAt",
                schema: "public",
                table: "Import",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Shape",
                schema: "public",
                table: "Import",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "State",
                schema: "public",
                table: "Import",
                type: "character varying(2000)",
                maxLength: 2000,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AllowLocal",
                schema: "public",
                table: "SystemSetting");

            migrationBuilder.DropColumn(
                name: "Origin",
                schema: "public",
                table: "Measure");

            migrationBuilder.DropColumn(
                name: "FullAt",
                schema: "public",
                table: "Import");

            migrationBuilder.DropColumn(
                name: "Shape",
                schema: "public",
                table: "Import");

            migrationBuilder.DropColumn(
                name: "State",
                schema: "public",
                table: "Import");
        }
    }
}
