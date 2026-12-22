using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SARIFF.Infrastructure.Migrations
{
    /// <summary>
    /// Stress test F2 (22 Dec 2026): wrong transaction PINs are counted per cashier, so one
    /// cashier's guesses lock only that cashier. The manager keeps the bureau's own counter.
    /// </summary>
    public partial class CashierPinCounts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "PinFailedAttempts",
                table: "StaffMembers",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "PinFailuresSince",
                table: "StaffMembers",
                type: "timestamp without time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "PinFailedAttempts", table: "StaffMembers");
            migrationBuilder.DropColumn(name: "PinFailuresSince", table: "StaffMembers");
        }
    }
}
