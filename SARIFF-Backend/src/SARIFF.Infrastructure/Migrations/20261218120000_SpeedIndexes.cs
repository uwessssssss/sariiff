using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SARIFF.Infrastructure.Migrations
{
    /// <summary>
    /// Speed (audit of 16 Dec 2026, group 2): indexes for
    ///  - a till's statement: by bureau, source account type and currency, from a date (H7);
    ///  - the super admin's dashboard and audit log across every bureau (M21);
    ///  - whether a bureau has ever used a currency, asked every 60 seconds (M20).
    /// Only indexes: no data changes.
    /// </summary>
    public partial class SpeedIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_Transactions_CompanyId_SourceAccountType_Currency_TransactionDate",
                table: "Transactions",
                columns: new[] { "CompanyId", "SourceAccountType", "Currency", "TransactionDate" });

            migrationBuilder.CreateIndex(
                name: "IX_Transactions_TransactionDate",
                table: "Transactions",
                column: "TransactionDate");

            migrationBuilder.CreateIndex(
                name: "IX_Transactions_CompanyId_Currency",
                table: "Transactions",
                columns: new[] { "CompanyId", "Currency" });

            migrationBuilder.CreateIndex(
                name: "IX_Transactions_CompanyId_CounterCurrency",
                table: "Transactions",
                columns: new[] { "CompanyId", "CounterCurrency" },
                filter: "\"CounterCurrency\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_AuditLogs_CreatedAt",
                table: "AuditLogs",
                column: "CreatedAt");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(name: "IX_Transactions_CompanyId_SourceAccountType_Currency_TransactionDate", table: "Transactions");
            migrationBuilder.DropIndex(name: "IX_Transactions_TransactionDate", table: "Transactions");
            migrationBuilder.DropIndex(name: "IX_Transactions_CompanyId_Currency", table: "Transactions");
            migrationBuilder.DropIndex(name: "IX_Transactions_CompanyId_CounterCurrency", table: "Transactions");
            migrationBuilder.DropIndex(name: "IX_AuditLogs_CreatedAt", table: "AuditLogs");
        }
    }
}
