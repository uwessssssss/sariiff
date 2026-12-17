using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SARIFF.Infrastructure.Migrations
{
    /// <summary>
    /// Money guards (17 Dec 2026, audit of 16 Dec):
    ///  - Users.AllowCredit: a client the manager allows to go below zero. Off for everyone, so
    ///    a withdrawal, reversal or void that would leave a client owing the bureau is refused.
    ///  - ExchangeTransactions.ProfitInFloat: whether the exchange's profit is in the float's
    ///    settleable profit. True for every existing row (that is how they were booked); the
    ///    super-admin correction takes client-account exchanges out.
    /// </summary>
    public partial class MoneyGuards : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "AllowCredit",
                table: "Users",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "ProfitInFloat",
                table: "ExchangeTransactions",
                type: "boolean",
                nullable: false,
                defaultValue: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "AllowCredit", table: "Users");
            migrationBuilder.DropColumn(name: "ProfitInFloat", table: "ExchangeTransactions");
        }
    }
}
