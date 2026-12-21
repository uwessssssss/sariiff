namespace SARIFF.Infrastructure.Services;

/// <summary>
/// L13 (audit 16 Dec 2026): text search as <c>lower(column) LIKE '%term%'</c>, which the trigram
/// indexes from the SearchIndexes migration can serve. <c>x.ToLower().Contains(term)</c> came out
/// as <c>strpos(...)</c>, which no index can, so every search read the whole table.
/// Use with <c>EF.Functions.Like(column.ToLower(), SearchText.Pattern(term), SearchText.Escape)</c>.
/// </summary>
public static class SearchText
{
    public const string Escape = "\\";
    public const int MaxLength = 100;

    /// <summary>'%term%' for a typed term: trimmed, lower-cased, at most 100 characters, and its
    /// own %, _ and \ taken literally.</summary>
    public static string Pattern(string term)
    {
        var s = term.Trim().ToLowerInvariant();
        if (s.Length > MaxLength) s = s[..MaxLength];
        s = s.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");
        return "%" + s + "%";
    }
}
