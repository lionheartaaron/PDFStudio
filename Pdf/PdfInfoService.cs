using PdfSharp.Pdf;

namespace PdfStudio.Pdf;

/// <summary>A named document permission and whether it is granted.</summary>
public sealed record PdfPermission(string Name, bool Allowed);

/// <summary>A structured description of a PDF, for the <c>info</c> command.</summary>
public sealed record PdfInfo(
    int PageCount,
    string Version,
    bool Encrypted,
    string PageSize,
    bool UniformSize,
    IReadOnlyList<PdfPermission> Permissions,
    PdfMetadata Metadata,
    IReadOnlyList<(string Key, string Value)> CustomKeys);

/// <summary>Builds a structured <see cref="PdfInfo"/> from an open document.</summary>
public static class PdfInfoService
{
    private const double Tolerance = 1.0; // mm

    /// <param name="wasEncrypted">
    /// Whether the file on disk was password-protected. Pass the flag from
    /// <see cref="PdfDocumentAccess"/> — the document's own <c>IsEncrypted</c> reports
    /// <c>false</c> once it has been opened and decrypted in memory.
    /// </param>
    public static PdfInfo Read(PdfDocument doc, bool wasEncrypted)
    {
        int count = doc.PageCount;

        var dims = new List<(double W, double H)>(count);
        for (int i = 0; i < count; i++)
        {
            var p = doc.Pages[i];
            dims.Add((p.Width.Millimeter, p.Height.Millimeter));
        }

        bool uniform = dims.Count > 0 &&
            dims.All(d => Near(d.W, dims[0].W) && Near(d.H, dims[0].H));

        string sizeSummary = count == 0 ? "—"
            : uniform ? DescribeSize(dims[0].W, dims[0].H)
            : "varies by page";

        var s = doc.SecuritySettings;
        var permissions = new PdfPermission[]
        {
            new("Printing",        s.PermitPrint),
            new("High-res print",  s.PermitFullQualityPrint),
            new("Copy / extract",  s.PermitExtractContent),
            new("Modify",          s.PermitModifyDocument),
            new("Annotate",        s.PermitAnnotations),
            new("Fill forms",      s.PermitFormsFill),
            new("Assemble",        s.PermitAssembleDocument),
        };

        return new PdfInfo(
            count,
            $"1.{doc.Version % 10}",
            wasEncrypted,
            sizeSummary,
            uniform,
            permissions,
            PdfMetadataService.Read(doc),
            PdfMetadataService.CustomKeys(doc));
    }

    private static bool Near(double a, double b) => Math.Abs(a - b) <= Tolerance;

    private static string DescribeSize(double wMm, double hMm)
    {
        string orientation = hMm >= wMm ? "Portrait" : "Landscape";
        string? paper = PaperName(wMm, hMm);
        string dims = $"{wMm:F0} × {hMm:F0} mm";
        return paper is null ? $"{dims}, {orientation}" : $"{dims} ({paper}), {orientation}";
    }

    private static string? PaperName(double wMm, double hMm)
    {
        // Compare against both orientations.
        (string Name, double W, double H)[] papers =
        [
            ("A3", 297, 420), ("A4", 210, 297), ("A5", 148, 210),
            ("Letter", 215.9, 279.4), ("Legal", 215.9, 355.6), ("Tabloid", 279.4, 431.8),
        ];
        foreach (var (name, w, h) in papers)
            if ((Near(wMm, w) && Near(hMm, h)) || (Near(wMm, h) && Near(hMm, w)))
                return name;
        return null;
    }
}
