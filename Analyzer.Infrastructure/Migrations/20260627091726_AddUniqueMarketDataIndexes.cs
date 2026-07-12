using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Analyzer.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddUniqueMarketDataIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_StockPrices_StockId",
                table: "StockPrices");

            migrationBuilder.DropIndex(
                name: "IX_StockAnalyses_StockId",
                table: "StockAnalyses");

            migrationBuilder.DropIndex(
                name: "IX_Signals_StockId",
                table: "Signals");

            migrationBuilder.CreateIndex(
                name: "IX_Stocks_Symbol",
                table: "Stocks",
                column: "Symbol",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_StockPrices_StockId_Date",
                table: "StockPrices",
                columns: new[] { "StockId", "Date" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_StockAnalyses_StockId_AnalysisDate",
                table: "StockAnalyses",
                columns: new[] { "StockId", "AnalysisDate" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Signals_StockId_SignalDate",
                table: "Signals",
                columns: new[] { "StockId", "SignalDate" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Stocks_Symbol",
                table: "Stocks");

            migrationBuilder.DropIndex(
                name: "IX_StockPrices_StockId_Date",
                table: "StockPrices");

            migrationBuilder.DropIndex(
                name: "IX_StockAnalyses_StockId_AnalysisDate",
                table: "StockAnalyses");

            migrationBuilder.DropIndex(
                name: "IX_Signals_StockId_SignalDate",
                table: "Signals");

            migrationBuilder.CreateIndex(
                name: "IX_StockPrices_StockId",
                table: "StockPrices",
                column: "StockId");

            migrationBuilder.CreateIndex(
                name: "IX_StockAnalyses_StockId",
                table: "StockAnalyses",
                column: "StockId");

            migrationBuilder.CreateIndex(
                name: "IX_Signals_StockId",
                table: "Signals",
                column: "StockId");
        }
    }
}
