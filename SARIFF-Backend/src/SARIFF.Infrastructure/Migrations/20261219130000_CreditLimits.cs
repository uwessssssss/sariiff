using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SARIFF.Infrastructure.Migrations
{
    /// <summary>
    /// Client credit limits (owner, 18 Dec 2026). Every client gets the default limit by leaving
    /// CreditLimit empty (KES 100,000, or UGX 2,800,000 in a Ugandan bureau); a client the manager had
    /// switched to "allow credit" on 17 Dec gets the most a manager may set (KES 1,000,000 or
    /// UGX 28,000,000). AllowCredit stays in place, unread, so nothing is dropped. The manager's own
    /// approval PIN gets its column and its lockout counters.
    /// </summary>
    public partial class CreditLimits : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "CreditLimit",
                table: "Users",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ManagerPinFailedAttempts",
                table: "Companies",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "ManagerPinFailuresSince",
                table: "Companies",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ManagerPinHash",
                table: "Companies",
                type: "text",
                nullable: true);

            // BaseCurrency: 0 = KES, 2 = UGX.
            migrationBuilder.Sql(@"
UPDATE ""Users"" u
SET ""CreditLimit"" = CASE c.""BaseCurrency"" WHEN 2 THEN 28000000 ELSE 1000000 END
FROM ""Companies"" c
WHERE u.""CompanyId"" = c.""Id"" AND u.""AllowCredit"" = TRUE AND u.""CreditLimit"" IS NULL;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CreditLimit",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "ManagerPinFailedAttempts",
                table: "Companies");

            migrationBuilder.DropColumn(
                name: "ManagerPinFailuresSince",
                table: "Companies");

            migrationBuilder.DropColumn(
                name: "ManagerPinHash",
                table: "Companies");
        }
    }
}
