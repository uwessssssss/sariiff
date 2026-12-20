using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SARIFF.Infrastructure.Migrations
{
    /// <summary>
    /// Sign-in tokens (audit L5, L8; owner 20 Dec 2026 "Merge and go"). A refresh now stays in its
    /// sign-in's family: the family's start caps its life, and a refresh token used again after it
    /// was swapped ends the family. Sessions from before have no family; the first refresh gives
    /// them one starting at their own CreatedAt. "Sign out everywhere" on the phone login records
    /// its time so the 15-minute phone-login token stops at once.
    /// </summary>
    public partial class SessionFamilies : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "FamilyId",
                table: "UserSessions",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "FamilyStartedAt",
                table: "UserSessions",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "RotatedAt",
                table: "UserSessions",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "SignedOutAt",
                table: "ClientIdentities",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_UserSessions_FamilyId",
                table: "UserSessions",
                column: "FamilyId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_UserSessions_FamilyId",
                table: "UserSessions");

            migrationBuilder.DropColumn(
                name: "FamilyId",
                table: "UserSessions");

            migrationBuilder.DropColumn(
                name: "FamilyStartedAt",
                table: "UserSessions");

            migrationBuilder.DropColumn(
                name: "RotatedAt",
                table: "UserSessions");

            migrationBuilder.DropColumn(
                name: "SignedOutAt",
                table: "ClientIdentities");
        }
    }
}
