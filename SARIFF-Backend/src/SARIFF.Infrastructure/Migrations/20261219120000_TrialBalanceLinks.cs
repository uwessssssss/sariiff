using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SARIFF.Infrastructure.Migrations
{
    /// <summary>
    /// Trial balance rebuild (fix list of 18 Dec 2026, TB2, TB5, L14):
    ///  - FloatMovements.TransactionId: the bank or till posting on the other side of a funding,
    ///    withdrawal or profit settlement, so the two sides can be matched;
    ///  - FloatMovements.Rate: a funding's purchase rate, so the bank side can be checked;
    ///  - indexes to find a trade's legs by reference, and a movement by its posting.
    /// Nullable columns and indexes only: no existing data changes.
    /// </summary>
    public partial class TrialBalanceLinks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(name: "TransactionId", table: "FloatMovements", type: "uuid", nullable: true);
            migrationBuilder.AddColumn<decimal>(name: "Rate", table: "FloatMovements", type: "numeric(18,6)", precision: 18, scale: 6, nullable: true);
            migrationBuilder.CreateIndex(name: "IX_FloatMovements_CompanyId_Reference", table: "FloatMovements", columns: new[] { "CompanyId", "Reference" });
            migrationBuilder.CreateIndex(name: "IX_FloatMovements_TransactionId", table: "FloatMovements", column: "TransactionId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(name: "IX_FloatMovements_CompanyId_Reference", table: "FloatMovements");
            migrationBuilder.DropIndex(name: "IX_FloatMovements_TransactionId", table: "FloatMovements");
            migrationBuilder.DropColumn(name: "TransactionId", table: "FloatMovements");
            migrationBuilder.DropColumn(name: "Rate", table: "FloatMovements");
        }
    }
}
