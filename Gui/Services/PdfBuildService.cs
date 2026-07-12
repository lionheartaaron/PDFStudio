using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using PdfStudio.Conversion;
using PdfStudio.Imaging;
using PdfStudio.Merging;
using PdfStudio.Pdf;
using PdfStudio.Pdf.Signing;

namespace PdfStudio.Gui.Services;

public enum SourceKind { Pdf, Image, Markdown }

/// <summary>One ordered input to the composer.</summary>
public sealed record ComposeSource(string Path, SourceKind Kind);

/// <summary>Metadata + security choices applied to a composed document.</summary>
public sealed class ComposeOptions
{
    public string? Title, Author, Subject, Keywords, Creator;

    public bool Encrypt;
    public string? UserPassword, OwnerPassword;
    public bool Aes256;
    public bool DenyPrint, DenyCopy, DenyModify, DenyAnnotate;
}

/// <summary>
/// Transient PDF security choices for an Author export. Passwords are never persisted to the
/// document's frontmatter — they live only for the duration of one export.
/// </summary>
public sealed class ExportSecurity
{
    public bool Encrypt;
    public string? UserPassword, OwnerPassword;
    public bool Aes256 = true;
    public bool DenyPrint, DenyCopy, DenyModify, DenyAnnotate;
}

/// <summary>
/// Transient digital-signature choices for an Author export. The signature is applied last, to
/// the finished document, and lands in the <c>[[sign: …]]</c> block the author placed (if any).
/// </summary>
public sealed class ExportSigning
{
    public string CertificatePath = "";
    public string? CertificatePassword;

    /// <summary>Thumbprint of a Windows-store digital ID to sign with. When set it is loaded from
    /// the store and <see cref="CertificatePath"/> is ignored.</summary>
    public string? Thumbprint;

    public string? Reason, Location, Contact;

    /// <summary>Draw a visible block. Only possible where the document has a signature marker.</summary>
    public bool Visible = true;

    /// <summary>Optional PNG of a drawn or typed signature, shown inside the block.</summary>
    public byte[]? SignatureImage;

    /// <summary>Optional RFC-3161 timestamp authority. Null = sign offline using this clock.</summary>
    public string? TimestampUrl;
}

/// <summary>
/// Builds one PDF from an ordered mix of Markdown, image and PDF sources, then applies
/// metadata and (optionally) encryption. Reuses the same services the CLI uses:
/// <see cref="MarkdownPdfPipeline"/>, <see cref="ImagePdfService"/>,
/// <see cref="PdfMergeService"/>, <see cref="PdfMetadataService"/>, <see cref="PdfSecurityService"/>.
/// </summary>
public static class PdfBuildService
{
    public static async Task<int> ComposeAsync(
        IReadOnlyList<ComposeSource> sources,
        string outputPath,
        ComposeOptions options,
        IProgress<string>? status = null)
    {
        if (sources.Count == 0)
            throw new InvalidOperationException("Add at least one source before exporting.");

        var work = Path.Combine(Path.GetTempPath(), "PDFStudio", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            // 1. Normalise every source to a PDF file, preserving order.
            var pdfParts = new List<string>(sources.Count);
            int idx = 0;
            foreach (var src in sources)
            {
                idx++;
                status?.Report($"Preparing {idx}/{sources.Count}: {Path.GetFileName(src.Path)}");
                switch (src.Kind)
                {
                    case SourceKind.Pdf:
                        pdfParts.Add(src.Path);
                        break;

                    case SourceKind.Image:
                    {
                        var part = Path.Combine(work, $"part-{idx:D3}.pdf");
                        ImagePdfService.Convert([src.Path], part, new ImageLayoutOptions());
                        pdfParts.Add(part);
                        break;
                    }

                    case SourceKind.Markdown:
                    {
                        var part = Path.Combine(work, $"part-{idx:D3}.pdf");
                        await MarkdownPdfPipeline.RenderFileAsync(src.Path, part);
                        pdfParts.Add(part);
                        break;
                    }
                }
            }

            // 2. Merge in order (this strips existing metadata).
            status?.Report("Merging pages…");
            var merged = Path.Combine(work, "merged.pdf");
            new PdfMergeService().Merge(merged, pdfParts);

            // 3. Re-open to stamp metadata and (optionally) encrypt on the way to the final path.
            status?.Report("Applying metadata & security…");
            var outDir = Path.GetDirectoryName(Path.GetFullPath(outputPath));
            if (!string.IsNullOrEmpty(outDir)) Directory.CreateDirectory(outDir);

            using var doc = PdfReader.Open(merged, PdfDocumentOpenMode.Modify);
            ApplyMetadata(doc, options);

            // Read the page count *before* saving: PdfSharp seals the in-memory document on
            // Save() and throws "already saved" on any further access (including PageCount).
            int pageCount = doc.PageCount;

            if (options.Encrypt)
                PdfSecurityService.Protect(doc, ToProtectOptions(options), outputPath);
            else
                doc.Save(outputPath);

            return pageCount;
        }
        finally
        {
            try { Directory.Delete(work, recursive: true); } catch { /* best-effort cleanup */ }
        }
    }

    /// <summary>What an Author export produced.</summary>
    /// <param name="Pages">Page count.</param>
    /// <param name="Fields">Interactive form fields created from the document's field markers.</param>
    /// <param name="SignedBy">The name the document was signed under, or null if unsigned.</param>
    /// <param name="MissingFields">Field markers the renderer never placed — surfaced, not swallowed.</param>
    public sealed record ExportResult(
        int Pages, int Fields, string? SignedBy, IReadOnlyList<string> MissingFields);

    /// <summary>
    /// Renders a single Author document (Markdown + its YAML frontmatter) to a PDF, turns its
    /// field markers into a real AcroForm, then stamps the frontmatter metadata and applies
    /// optional password protection or a digital signature.
    /// </summary>
    /// <remarks>
    /// Signing must come last and cannot be combined with encryption: a signature covers a byte
    /// range of the finished file, and encrypting afterwards would rewrite those bytes and break
    /// it. The export dialog prevents the combination; this refuses it outright.
    /// </remarks>
    public static async Task<ExportResult> ExportMarkdownAsync(
        string markdown,
        string outputPath,
        ExportSecurity? security = null,
        ExportSigning? signing = null,
        IProgress<string>? status = null)
    {
        if (signing is not null && security is { Encrypt: true })
            throw new InvalidOperationException(
                "A PDF cannot be both signed and password-protected: encrypting rewrites the bytes "
                + "the signature covers, which would break it. Choose one.");

        var (fm, _) = FrontmatterService.Parse(markdown);

        var work = Path.Combine(Path.GetTempPath(), "PDFStudio", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            status?.Report("Rendering PDF…");
            var rendered = Path.Combine(work, "render.pdf");

            // Always build the signature fields. The signer fills one of them by name (appending an
            // incremental update), which leaves every other party's field intact and ready for them.
            var form = await MarkdownPdfPipeline.RenderTextAsync(
                markdown, rendered, Path.GetFileNameWithoutExtension(outputPath));

            status?.Report("Applying metadata & security…");
            var outDir = Path.GetDirectoryName(Path.GetFullPath(outputPath));
            if (!string.IsNullOrEmpty(outDir)) Directory.CreateDirectory(outDir);

            int pageCount;
            string? signedBy = null;

            using (var doc = PdfReader.Open(rendered, PdfDocumentOpenMode.Modify))
            {
                ApplyFrontmatterMetadata(doc, fm);

                // Read the page count before Save() seals the document (see ComposeAsync).
                pageCount = doc.PageCount;

                if (signing is not null)
                    doc.Save(Path.Combine(work, "meta.pdf"));       // signed below, from a settled file
                else if (security is { Encrypt: true })
                    PdfSecurityService.Protect(doc, ToProtectOptions(security), outputPath);
                else
                    doc.Save(outputPath);
            }

            if (signing is not null)
            {
                status?.Report("Signing…");
                signedBy = await PdfSignService.SignAsync(
                    Path.Combine(work, "meta.pdf"),
                    ToSignOptions(signing, form.Signature),
                    outputPath);
            }

            return new ExportResult(pageCount, form.Fields, signedBy, form.Missing);
        }
        finally
        {
            try { Directory.Delete(work, recursive: true); } catch { /* best-effort cleanup */ }
        }
    }

    /// <summary>Maps the export's signing choices onto the signer. The author's first
    /// <c>[[sign: …]]</c> marker names the field this signature fills; any further blocks stay
    /// empty for the other parties. With no marker at all the signature is invisible — still
    /// cryptographically valid, just nothing drawn.</summary>
    private static SignOptions ToSignOptions(ExportSigning s, SignaturePlacement? at) => new()
    {
        Certificate = string.IsNullOrEmpty(s.Thumbprint)
            ? null : CertificateService.LoadFromStore(s.Thumbprint!),
        CertificatePath = s.CertificatePath,
        CertificatePassword = s.CertificatePassword,
        Reason = s.Reason,
        Location = s.Location,
        Contact = s.Contact,
        Visible = s.Visible && at is not null,
        PageIndex = at?.PageIndex ?? 0,
        Rectangle = at?.Rect ?? default,
        SignatureImage = s.SignatureImage,
        TimestampUrl = s.TimestampUrl,
        FieldName = at?.Name,
    };

    private static void ApplyFrontmatterMetadata(PdfDocument doc, DocumentFrontmatter fm)
    {
        var edits = new MetadataEdits
        {
            Title = Nn(fm.Title),
            Author = Nn(fm.Author),
            Subject = Nn(fm.Subject),
            Keywords = Nn(fm.Keywords),
            Creator = Nn(fm.Creator) ?? "PDFStudio",
        };
        if (fm.Custom is not null)
            foreach (var (key, value) in fm.Custom)
                if (!string.IsNullOrWhiteSpace(key))
                    edits.Set.Add((key.Trim(), value ?? ""));

        if (edits.HasAny) PdfMetadataService.Apply(doc, edits);

        static string? Nn(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    }

    private static ProtectOptions ToProtectOptions(ExportSecurity s) => new()
    {
        UserPassword = string.IsNullOrEmpty(s.UserPassword) ? null : s.UserPassword,
        OwnerPassword = string.IsNullOrEmpty(s.OwnerPassword) ? null : s.OwnerPassword,
        Aes256 = s.Aes256,
        DenyPrint = s.DenyPrint,
        DenyCopy = s.DenyCopy,
        DenyModify = s.DenyModify,
        DenyAnnotate = s.DenyAnnotate,
    };

    private static void ApplyMetadata(PdfDocument doc, ComposeOptions o)
    {
        var edits = new MetadataEdits
        {
            Title = Nn(o.Title),
            Author = Nn(o.Author),
            Subject = Nn(o.Subject),
            Keywords = Nn(o.Keywords),
            Creator = Nn(o.Creator),
        };
        if (edits.HasAny) PdfMetadataService.Apply(doc, edits);

        static string? Nn(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    }

    private static ProtectOptions ToProtectOptions(ComposeOptions o) => new()
    {
        UserPassword = string.IsNullOrEmpty(o.UserPassword) ? null : o.UserPassword,
        OwnerPassword = string.IsNullOrEmpty(o.OwnerPassword) ? null : o.OwnerPassword,
        Aes256 = o.Aes256,
        DenyPrint = o.DenyPrint,
        DenyCopy = o.DenyCopy,
        DenyModify = o.DenyModify,
        DenyAnnotate = o.DenyAnnotate,
    };

    /// <summary>Classifies a dropped/added file by extension.</summary>
    public static SourceKind? Classify(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext == ".pdf") return SourceKind.Pdf;
        if (ImagePdfService.IsSupported(path)) return SourceKind.Image;
        if (ext is ".md" or ".markdown" or ".mdown" or ".mkd" or ".mdwn") return SourceKind.Markdown;
        return null;
    }
}
