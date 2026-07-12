using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using PdfSharp.Pdf.Signatures;
using PdfStudio.App;

namespace PdfStudio.Pdf.Signing;

/// <summary>Options for applying a digital signature.</summary>
internal sealed class SignOptions
{
    public string CertificatePath = "";
    public string? CertificatePassword;

    /// <summary>A certificate already loaded (e.g. from the Windows store). When set it is used
    /// directly and <see cref="CertificatePath"/> is ignored — this is how signing with an
    /// installed digital ID works.</summary>
    public System.Security.Cryptography.X509Certificates.X509Certificate2? Certificate;

    public string? Reason;
    public string? Location;
    public string? Contact;

    /// <summary>When false, the signature is cryptographic only — nothing is drawn on the page.</summary>
    public bool Visible = true;

    /// <summary>0-based page for the visible block.</summary>
    public int PageIndex;

    /// <summary>The visible block, in PDF points, bottom-left origin (verified against PdfSharp).</summary>
    public XRect Rectangle = new(56, 56, 220, 64);

    /// <summary>Optional PNG of a drawn/typed signature, shown inside the block.</summary>
    public byte[]? SignatureImage;

    /// <summary>Optional RFC-3161 Time Stamping Authority. Null = sign offline using the local clock.</summary>
    public string? TimestampUrl;

    /// <summary>
    /// Which existing signature field to sign. Null = the first unsigned one, or — if the document
    /// has none — a new field at <see cref="Rectangle"/>. Naming the field is what lets two parties
    /// sign the same document, each in their own place.
    /// </summary>
    public string? FieldName;
}

/// <summary>
/// Applies a standard PDF digital signature (<c>/Filter /Adobe.PPKLite</c>,
/// <c>/SubFilter /adbe.pkcs7.detached</c>) using PdfSharp's built-in signer, which produces a
/// detached PKCS#7/CMS blob over the document's byte range — the signature Acrobat validates.
/// </summary>
public static class PdfSignService
{
    // The visible block draws text with XFont; let it resolve installed fonts.
    static PdfSignService() => PdfFonts.UseInstalledFonts();

    /// <summary>
    /// Signs <paramref name="inputPath"/> and writes the signed document to <paramref name="outputPath"/>.
    /// Returns the name the signature was made under.
    ///
    /// <para>Picks the mechanism, which matters more than it sounds. Filling an existing signature
    /// field is done by <b>appending</b> an incremental update (see <see cref="PdfIncrementalSigner"/>),
    /// so any signature already on the document survives and the other party's field is left alone —
    /// that is what makes a two-party contract possible. Only a document with no signature field at
    /// all takes the full-rewrite path, where there is nothing to preserve.</para>
    /// </summary>
    internal static async Task<string> SignAsync(string inputPath, SignOptions o, string outputPath)
    {
        var unsigned = PdfIncrementalSigner.UnsignedFields(inputPath);
        string? target = o.FieldName ?? unsigned.FirstOrDefault();

        if (target is not null)
            return await PdfIncrementalSigner.SignFieldAsync(inputPath, target, o, outputPath);

        if (PdfSignatureInspector.IsSigned(inputPath))
            throw new InvalidOperationException(
                "This document is already signed and has no empty signature field left. Signing it "
                + "again would rewrite the bytes the existing signature covers and break it. Add a "
                + "second signature block to the document ([[sign: name]]) before the first party signs.");

        return await SignNewFieldAsync(inputPath, o, outputPath);
    }

    /// <summary>
    /// Signs a document that has no signature field, letting PdfSharp create one. This re-saves the
    /// whole file, which is safe precisely because there is no earlier signature to invalidate.
    /// </summary>
    private static async Task<string> SignNewFieldAsync(string inputPath, SignOptions o, string outputPath)
    {
        var cert = CertificateService.Resolve(o.Certificate, o.CertificatePath, o.CertificatePassword);
        var info = CertificateService.Describe(cert);
        if (info.Expired)
            throw new InvalidOperationException(
                $"That certificate is not valid today (valid {info.NotBefore:yyyy-MM-dd} → {info.NotAfter:yyyy-MM-dd}).");

        // PdfSharp signs by rewriting the whole file and computing a byte range over it. An
        // encrypted input cannot be signed this way (and signing then encrypting would break
        // the byte range), so refuse clearly rather than emitting a broken signature.
        PdfDocument doc;
        try
        {
            doc = PdfReader.Open(inputPath, PdfDocumentOpenMode.Modify);
        }
        catch (PdfReaderException ex)
        {
            throw new InvalidOperationException(
                $"Could not open the PDF for signing: {ex.Message} " +
                "(an encrypted PDF must be unlocked before it can be signed).");
        }

        using (doc)
        {
            if (o.PageIndex < 0 || o.PageIndex >= doc.PageCount)
                throw new InvalidOperationException(
                    $"Page {o.PageIndex + 1} does not exist — the document has {doc.PageCount} page(s).");

            Uri? tsa = null;
            if (!string.IsNullOrWhiteSpace(o.TimestampUrl) &&
                !Uri.TryCreate(o.TimestampUrl.Trim(), UriKind.Absolute, out tsa))
                throw new InvalidOperationException($"Not a valid timestamp URL: {o.TimestampUrl}");

            string signer = CertificateService.CommonNameOf(cert);

            // The signer is nullable in PdfSharp's signature but not annotated; null = no timestamp.
            var pdfSigner = new PdfSharpDefaultSigner(cert, PdfMessageDigestType.SHA256, tsa!);

            var options = new DigitalSignatureOptions
            {
                PageIndex = o.PageIndex,
                // An empty rectangle yields an invisible (cryptographic-only) signature.
                Rectangle = o.Visible ? o.Rectangle : new XRect(0, 0, 0, 0),
                Reason = o.Reason ?? "",
                Location = o.Location ?? "",
                ContactInfo = o.Contact ?? "",
                AppName = $"PDFStudio {Cli.Version}",
                AppearanceHandler = o.Visible
                    ? new SignatureAppearance(signer, DateTime.Now, o.Reason, o.Location, o.SignatureImage)
                    : null!,
            };

            DigitalSignatureHandler.ForDocument(doc, pdfSigner, options);

            // Saving is what actually computes the byte range and embeds the CMS. The signer's
            // work is async internally; yield so a TSA round-trip doesn't block a UI thread.
            await Task.Run(() => doc.Save(outputPath));
            return signer;
        }
    }
}
