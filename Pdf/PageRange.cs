namespace PdfStudio.Pdf;

/// <summary>
/// Parses page-range specifications like <c>"1-3,5,8-"</c> into concrete,
/// 1-based page numbers, validated against a document's page count.
///
/// Supported syntax (comma-separated parts):
/// <list type="bullet">
///   <item><c>all</c> or empty — every page.</item>
///   <item><c>even</c> / <c>odd</c> — every even/odd page.</item>
///   <item><c>3</c> — a single page; <c>last</c> — the final page.</item>
///   <item><c>2-6</c> — an inclusive range.</item>
///   <item><c>8-</c> — page 8 through the end; <c>-3</c> — page 1 through 3.</item>
/// </list>
/// </summary>
public static class PageRange
{
    /// <summary>
    /// Parses a spec, preserving the order the user wrote and allowing duplicates.
    /// Use this when order matters (extract, reorder).
    /// </summary>
    /// <exception cref="FormatException">On malformed or out-of-range input.</exception>
    public static IReadOnlyList<int> ParseOrdered(string? spec, int pageCount)
    {
        if (pageCount <= 0)
            throw new FormatException("The document has no pages.");

        spec = spec?.Trim();
        if (string.IsNullOrEmpty(spec) || spec.Equals("all", StringComparison.OrdinalIgnoreCase))
            return Enumerable.Range(1, pageCount).ToArray();
        if (spec.Equals("even", StringComparison.OrdinalIgnoreCase))
            return Enumerable.Range(1, pageCount).Where(n => n % 2 == 0).ToArray();
        if (spec.Equals("odd", StringComparison.OrdinalIgnoreCase))
            return Enumerable.Range(1, pageCount).Where(n => n % 2 == 1).ToArray();

        var pages = new List<int>();
        foreach (var part in spec.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int dash = part.IndexOf('-');
            if (dash < 0)
            {
                pages.Add(ParseOne(part, pageCount));
            }
            else
            {
                var loStr = part[..dash].Trim();
                var hiStr = part[(dash + 1)..].Trim();
                int lo = loStr.Length == 0 ? 1 : ParseOne(loStr, pageCount);
                int hi = hiStr.Length == 0 ? pageCount : ParseOne(hiStr, pageCount);
                if (lo > hi)
                    throw new FormatException($"Invalid range '{part}': start page is after end page.");
                for (int n = lo; n <= hi; n++) pages.Add(n);
            }
        }

        if (pages.Count == 0)
            throw new FormatException($"No pages were selected by '{spec}'.");
        return pages;
    }

    /// <summary>
    /// Parses a spec into a sorted, distinct set of page numbers.
    /// Use this when only membership matters (remove, rotate, split, watermark).
    /// </summary>
    /// <exception cref="FormatException">On malformed or out-of-range input.</exception>
    public static IReadOnlyList<int> Parse(string? spec, int pageCount) =>
        ParseOrdered(spec, pageCount).Distinct().OrderBy(n => n).ToArray();

    private static int ParseOne(string token, int pageCount)
    {
        if (token.Equals("last", StringComparison.OrdinalIgnoreCase))
            return pageCount;
        if (!int.TryParse(token, out int n))
            throw new FormatException($"'{token}' is not a valid page number.");
        if (n < 1 || n > pageCount)
            throw new FormatException($"Page {n} is out of range — the document has {pageCount} page(s).");
        return n;
    }
}
