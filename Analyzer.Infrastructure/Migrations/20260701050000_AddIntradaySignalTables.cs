using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Analyzer.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddIntradaySignalTables : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "IntradaySignalChanges",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Symbol = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    SessionDate = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ChangedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    PreviousRecommendation = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    NewRecommendation = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    PreviousScore = table.Column<int>(type: "int", nullable: false),
                    NewScore = table.Column<int>(type: "int", nullable: false),
                    ClosePrice = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_IntradaySignalChanges", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "IntradaySignalStates",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Symbol = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    SessionDate = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Recommendation = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    Score = table.Column<int>(type: "int", nullable: false),
                    ClosePrice = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_IntradaySignalStates", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_IntradaySignalChanges_SessionDate_ChangedAt",
                table: "IntradaySignalChanges",
                columns: new[] { "SessionDate", "ChangedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_IntradaySignalStates_Symbol_SessionDate",
                table: "IntradaySignalStates",
                columns: new[] { "Symbol", "SessionDate" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "IntradaySignalChanges");

            migrationBuilder.DropTable(
                name: "IntradaySignalStates");
        }
    }
}
