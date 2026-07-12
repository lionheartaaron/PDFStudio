using PdfSharp.Pdf;

namespace PdfStudio.Pdf;

/// <summary>
/// Page-structure operations: split, extract, remove, rotate, reorder.
///
/// Split / extract / reorder build a fresh document by importing pages from a
/// source opened in <c>Import</c> mode. Remove / rotate mutate a document opened
/// in <c>Modify</c> mode. The calling command is responsible for choosing the
/// matching open mode.
/// </summary>
public static class PdfPageService
{
    /// <summary>
    /// Writes one output PDF per group of 1-based page numbers, named
    /// <c>&lt;baseName&gt;-001.pdf</c>, <c>-002.pdf</c>, … Returns the paths written.
    /// Source must be opened in Import mode.
    /// </summary>
    public static IReadOnlyList<string> WriteGroups(
        PdfDocument source, string outputDir, string baseName, IReadOnlyList<IReadOnlyList<int>> groups)
    {
        Directory.CreateDirectory(outputDir);
        var written = new List<string>(groups.Count);

        for (int g = 0; g < groups.Count; g++)
        {
            using var outDoc = new PdfDocument();
            foreach (var pageNo in groups[g])
                outDoc.AddPage(source.Pages[pageNo - 1]);

            var path = Path.Combine(outputDir, $"{baseName}-{g + 1:D3}.pdf");
            outDoc.Save(path);
            written.Add(path);
        }
        return written;
    }

    /// <summary>
    /// Builds a new document from the given 1-based pages, in the given order
    /// (duplicates allowed). Source must be opened in Import mode. Returns page count.
    /// </summary>
    public static int ExtractTo(PdfDocument source, IReadOnlyList<int> pages, string outputPath)
    {
        using var outDoc = new PdfDocument();
        foreach (var pageNo in pages)
            outDoc.AddPage(source.Pages[pageNo - 1]);

        int count = outDoc.PageCount;   // PageCount is unavailable after Save().
        outDoc.Save(outputPath);
        return count;
    }

    /// <summary>Reorder is extract with a full permutation.</summary>
    public static int ReorderTo(PdfDocument source, IReadOnlyList<int> order, string outputPath) =>
        ExtractTo(source, order, outputPath);

    /// <summary>
    /// Removes the given 1-based pages from a Modify-mode document and saves it.
    /// Returns the remaining page count.
    /// </summary>
    public static int RemovePages(PdfDocument doc, IReadOnlyList<int> pagesToRemove, string outputPath)
    {
        var remove = pagesToRemove.ToHashSet();
        for (int i = doc.PageCount - 1; i >= 0; i--)
            if (remove.Contains(i + 1))
                doc.Pages.RemoveAt(i);

        int remaining = doc.PageCount;  // PageCount is unavailable after Save().
        doc.Save(outputPath);
        return remaining;
    }

    /// <summary>
    /// Rotates the given 1-based pages by <paramref name="degrees"/> (a multiple of 90,
    /// may be negative) relative to their current rotation, in a Modify-mode document.
    /// Returns the number of pages changed.
    /// </summary>
    public static int RotatePages(PdfDocument doc, IReadOnlyList<int> pages, int degrees, string outputPath)
    {
        var set = pages.ToHashSet();
        int changed = 0;
        for (int i = 0; i < doc.PageCount; i++)
        {
            if (!set.Contains(i + 1)) continue;
            var page = doc.Pages[i];
            page.Rotate = (((page.Rotate + degrees) % 360) + 360) % 360;
            changed++;
        }
        doc.Save(outputPath);
        return changed;
    }
}
