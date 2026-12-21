using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SARIFF.Infrastructure.Migrations
{
    /// <summary>
    /// Text search (audit L13; owner 21 Dec 2026 "go"). Searches now run as lower(column) LIKE
    /// '%term%' (SearchText), and these trigram indexes let Postgres answer them without reading
    /// the whole table. pg_trgm ships with Postgres (Neon included). If the database user may not
    /// create the extension, the migration still completes: search works as before, only
    /// without the index, and the server log says why.
    /// </summary>
    public partial class SearchIndexes : Migration
    {
        private static readonly (string Table, string Name, string Expression)[] Indexes =
        {
            ("Transactions", "IX_Transactions_Code_trgm", "lower(\"Code\")"),
            ("Transactions", "IX_Transactions_Reference_trgm", "lower(\"Reference\")"),
            ("Transactions", "IX_Transactions_Description_trgm", "lower(\"Description\")"),
            ("ExchangeTransactions", "IX_ExchangeTransactions_Code_trgm", "lower(\"Code\")"),
            ("ExchangeTransactions", "IX_ExchangeTransactions_ClientName_trgm", "lower(\"ClientName\")"),
            ("Users", "IX_Users_FullName_trgm", "lower(\"FullName\")"),
            ("Users", "IX_Users_Code_trgm", "lower(\"Code\")"),
            ("Users", "IX_Users_WhatsAppNumber_trgm", "\"WhatsAppNumber\""),
        };

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            var creates = string.Join("\n        ", Indexes.Select(i =>
                $"CREATE INDEX IF NOT EXISTS \"{i.Name}\" ON \"{i.Table}\" USING gin ({i.Expression} gin_trgm_ops);"));
            migrationBuilder.Sql($@"
DO $$
BEGIN
    BEGIN
        CREATE EXTENSION IF NOT EXISTS pg_trgm;
    EXCEPTION WHEN insufficient_privilege OR feature_not_supported OR undefined_file THEN
        RAISE NOTICE 'pg_trgm not available (%): search works without its index', SQLERRM;
        RETURN;
    END;
        {creates}
END $$;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            foreach (var i in Indexes)
                migrationBuilder.Sql($"DROP INDEX IF EXISTS \"{i.Name}\";");
        }
    }
}
