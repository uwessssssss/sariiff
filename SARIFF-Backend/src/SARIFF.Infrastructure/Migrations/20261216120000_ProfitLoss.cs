using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SARIFF.Infrastructure.Migrations
{
    /// <summary>
    /// Profit and loss (16 Dec 2026): daily foreign positions of the exchange float, so stock can be
    /// revalued at any period's start and end, and official (central bank) rates per day.
    /// The float's position today is written as yesterday's closing, so a period starting today
    /// already has an opening position.
    /// </summary>
    public partial class ProfitLoss : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "OfficialRates",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uuid", nullable: false),
                    Date = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    Currency = table.Column<int>(type: "integer", nullable: false),
                    Rate = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: false),
                    SetByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OfficialRates", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OfficialRates_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PositionSnapshots",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uuid", nullable: false),
                    Date = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    Currency = table.Column<int>(type: "integer", nullable: false),
                    Quantity = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    TotalCost = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PositionSnapshots", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PositionSnapshots_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_OfficialRates_CompanyId_Currency_Date",
                table: "OfficialRates",
                columns: new[] { "CompanyId", "Currency", "Date" });

            migrationBuilder.CreateIndex(
                name: "IX_PositionSnapshots_CompanyId_Currency_Date",
                table: "PositionSnapshots",
                columns: new[] { "CompanyId", "Currency", "Date" });

            // Today's float, recorded as yesterday's close (bureau day = UTC+3), for USD and every
            // other foreign currency held. Nothing older exists to rebuild.
            migrationBuilder.Sql(@"
INSERT INTO ""PositionSnapshots"" (""Id"", ""CompanyId"", ""Date"", ""Currency"", ""Quantity"", ""TotalCost"", ""CreatedAt"", ""UpdatedAt"", ""IsDeleted"")
SELECT gen_random_uuid(), f.""CompanyId"", (timezone('UTC', now()) + interval '3 hours')::date - 1, 1, f.""UsdBalance"", f.""UsdTotalCost"", timezone('UTC', now()), timezone('UTC', now()), false
FROM ""ExchangeFloats"" f JOIN ""Companies"" c ON c.""Id"" = f.""CompanyId""
WHERE c.""BaseCurrency"" <> 1 AND NOT f.""IsDeleted"";
INSERT INTO ""PositionSnapshots"" (""Id"", ""CompanyId"", ""Date"", ""Currency"", ""Quantity"", ""TotalCost"", ""CreatedAt"", ""UpdatedAt"", ""IsDeleted"")
SELECT gen_random_uuid(), b.""CompanyId"", (timezone('UTC', now()) + interval '3 hours')::date - 1, b.""Currency"", b.""Balance"", b.""TotalCost"", timezone('UTC', now()), timezone('UTC', now()), false
FROM ""ExchangeFloatBalances"" b JOIN ""Companies"" c ON c.""Id"" = b.""CompanyId""
WHERE b.""Currency"" <> c.""BaseCurrency"" AND NOT b.""IsDeleted"";
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "OfficialRates");
            migrationBuilder.DropTable(name: "PositionSnapshots");
        }
    }
}
