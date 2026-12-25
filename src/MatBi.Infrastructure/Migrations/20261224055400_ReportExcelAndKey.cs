using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MatBi.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ReportExcelAndKey : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "Excel",
                schema: "public",
                table: "Report",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "KeyBy",
                schema: "public",
                table: "Import",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Excel",
                schema: "public",
                table: "Report");

            migrationBuilder.DropColumn(
                name: "KeyBy",
                schema: "public",
                table: "Import");
        }
    }
}
