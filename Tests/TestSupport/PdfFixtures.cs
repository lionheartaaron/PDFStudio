using System.Security.Cryptography.X509Certificates;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfStudio.Pdf;
using PdfStudio.Pdf.Forms;
using PdfStudio.Pdf.Signing;
using SkiaSharp;

namespace PDFStudioTests.TestSupport;

/// <summary>
/// Builds real, valid PDFs (and a couple of companion assets) for the CLI command tests to
/// operate on — no mocking, since almost every Command is a thin wrapper over PdfSharp file
/// I/O with no seam to substitute. These go through the same services the app itself uses
/// (PdfFormBuilder, PdfSecurityService, CertificateService), so a fixture is only as good as
/// the service that built it — which is also, usefully, the thing under test elsewhere.
/// </summary>
internal static class PdfFixtures
{
    /// <summary>A plain multi-page PDF with no form, encryption, or metadata.</summary>
    public static string CreatePlainPdf(
        string path, int pageCount = 3, PdfSharp.PageSize size = PdfSharp.PageSize.A4)
    {
        using var doc = new PdfDocument();
        for (int i = 0; i < pageCount; i++)
        {
            var page = doc.AddPage();
            page.Size = size;
        }
        doc.Save(path);
        return path;
    }

    /// <summary>
    /// A multi-page PDF where every page has a distinct height (200 + 10·index points), so a
    /// page's original position survives extraction/reordering/splitting and can be read back
    /// from the output alone — no need to parse drawn content.
    /// </summary>
    public static string CreateTaggedPdf(string path, int pageCount = 3, double width = 400)
    {
        using var doc = new PdfDocument();
        for (int i = 0; i < pageCount; i++)
        {
            var page = doc.AddPage();
            page.Width = XUnit.FromPoint(width);
            page.Height = XUnit.FromPoint(200 + 10 * i);
        }
        doc.Save(path);
        return path;
    }

    /// <summary>The original 0-based page index of a page written by <see cref="CreateTaggedPdf"/>,
    /// recovered from its height.</summary>
    public static int TaggedIndexOf(PdfPage page) => (int)Math.Round(page.Height.Point / 10) - 20;

    /// <summary>A password-protected PDF (AES-128 unless <paramref name="aes256"/>).</summary>
    public static string CreateEncryptedPdf(
        string path, string? ownerPassword = "owner-secret", string? userPassword = null,
        int pageCount = 2, bool aes256 = false)
    {
        using var doc = new PdfDocument();
        for (int i = 0; i < pageCount; i++) doc.AddPage();

        var opts = new ProtectOptions
        {
            OwnerPassword = ownerPassword,
            UserPassword = userPassword,
            Aes256 = aes256,
        };
        PdfSecurityService.Protect(doc, opts, path);
        return path;
    }

    /// <summary>A one-page PDF with a text field, a checkbox, and a combo box (plus an optional
    /// empty signature field), built through the same field-creation path the app uses.</summary>
    public static string CreateFormPdf(string path, bool includeSignatureField = false)
    {
        using var doc = new PdfDocument();
        var page = doc.AddPage();
        page.Size = PdfSharp.PageSize.A4;

        var fields = new List<NewField>
        {
            new(FormFieldKind.Text, "FullName", 0, new XRect(100, 700, 220, 20)),
            new(FormFieldKind.CheckBox, "Agree", 0, new XRect(100, 660, 16, 16)),
            new(FormFieldKind.ComboBox, "Plan", 0, new XRect(100, 620, 160, 20),
                Options: ["Standard", "Premium"]),
        };
        if (includeSignatureField)
            fields.Add(new NewField(FormFieldKind.Signature, "Signature1", 0, new XRect(100, 500, 220, 60)));

        PdfFormBuilder.AddFields(doc, fields);
        doc.Save(path);
        return path;
    }

    /// <summary>A self-signed signing certificate, exported to a password-protected .pfx.</summary>
    public static (X509Certificate2 Cert, string PfxPath) CreateCertificate(
        string dir, string name = "Test Signer", string password = "cert-pw", string fileName = "cert.pfx")
    {
        var cert = CertificateService.CreateSelfSigned(name, "signer@example.test", 5);
        var pfx = System.IO.Path.Combine(dir, fileName);
        CertificateService.ExportPfx(cert, pfx, password);
        return (cert, pfx);
    }

    /// <summary>A small opaque PNG, suitable as a watermark image or for image→PDF conversion.</summary>
    public static string CreatePng(string path, int width = 64, int height = 48, byte r = 200, byte g = 60, byte b = 60)
    {
        using var bitmap = new SKBitmap(width, height, SKColorType.Rgba8888, SKAlphaType.Opaque);
        using (var canvas = new SKCanvas(bitmap))
            canvas.Clear(new SKColor(r, g, b, 255));

        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        using var stream = System.IO.File.Create(path);
        data.SaveTo(stream);
        return path;
    }

    /// <summary>A minimal Markdown document with no frontmatter.</summary>
    public static string CreateMarkdown(string path, string title = "Test Document")
    {
        System.IO.File.WriteAllText(path, $"""
            # {title}

            A short paragraph to confirm the conversion pipeline runs end to end.

            - one
            - two
            """);
        return path;
    }
}
