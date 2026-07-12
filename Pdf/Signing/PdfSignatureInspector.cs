using System.Globalization;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;
using PdfSharp.Pdf;
using PdfSharp.Pdf.AcroForms;
using PdfSharp.Pdf.IO;

namespace PdfStudio.Pdf.Signing;

/// <summary>One digital signature found in a document, and whether it actually holds up.</summary>
public sealed record PdfSignatureDetails(
    string FieldName,
    string SignerName,
    string? Reason,
    string? Location,
    string? ContactInfo,
    DateTime? SignedAt,
    string SubFilter,
    bool CoversWholeDocument,
    bool CryptographicallyValid,
    bool SelfSigned,
    string? Problem,
    long CoveredBytes = 0,
    string? SupersededBy = null,
    bool TrustedOnThisMachine = false,
    byte[]? AppearanceImage = null)
{
    /// <summary>
    /// The signature verifies, and everything it does not itself cover is vouched for by a later
    /// signature.
    ///
    /// <para>An earlier signature in a counter-signed document deliberately stops short of the end
    /// of the file — the second party's signature was appended after it (see
    /// <see cref="PdfIncrementalSigner"/>). That is not tampering, and calling it tampering would
    /// make every two-party contract look forged. It is only suspicious when the bytes past a
    /// signature are covered by <i>nothing</i>: then someone appended content that no one signed.
    /// <see cref="SupersededBy"/> names the later signer when there is one.</para>
    /// </summary>
    public bool Intact =>
        CryptographicallyValid && (CoversWholeDocument || SupersededBy is not null);
}

/// <summary>
/// Reads the signatures in a PDF and verifies them: recomputes the signed byte range and
/// checks the detached PKCS#7/CMS blob against it.
///
/// This is a real integrity check, not a "there is a signature dictionary" check — tampering
/// with a single byte of the signed range makes verification fail.
/// </summary>
public static class PdfSignatureInspector
{
    // Finding the signature means walking the AcroForm, and PdfSharp builds an XFont for every
    // field it materialises on the way past — so a document that is both signed *and* fillable
    // needs a font resolver just to be read.
    static PdfSignatureInspector() => PdfFonts.UseInstalledFonts();

    /// <summary>True if the document contains at least one signature field with a value.</summary>
    public static bool IsSigned(string path)
    {
        try { return Read(path).Count > 0; }
        catch { return false; }
    }

    /// <summary>Reads and verifies every signature in the document. Empty when unsigned.</summary>
    public static IReadOnlyList<PdfSignatureDetails> Read(string path)
    {
        var file = File.ReadAllBytes(path);

        using var doc = PdfReader.Open(path, PdfDocumentOpenMode.Modify);
        var acro = AcroFormOf(doc);
        if (acro is null) return [];

        var results = new List<PdfSignatureDetails>();
        foreach (var name in acro.Fields.Names)
        {
            if (acro.Fields[name] is not PdfSignatureField field) continue;

            // /V is the signature dictionary. Absent = an unsigned placeholder field.
            var sig = field.Elements.GetDictionary("/V");
            if (sig is null) continue;

            results.Add(Verify(name, sig, file) with { AppearanceImage = ExtractAppearanceImage(field) });
        }

        return LinkCounterSignatures(results, file);
    }

    /// <summary>
    /// Works out, for each signature that stops short of the end of the file, whether a later
    /// signature covers what it left. In a counter-signed document the first party's signature
    /// necessarily ends where the second party's update begins; the second party's signature then
    /// covers the whole thing, including the first party's. So the earlier one is not "broken" —
    /// it is superseded, and the later signer vouches for the rest.
    ///
    /// <para>The check that still bites: if <i>nothing</i> covers the tail of the file, someone
    /// appended content nobody signed, and every short signature stays un-intact.</para>
    /// </summary>
    private static List<PdfSignatureDetails> LinkCounterSignatures(
        List<PdfSignatureDetails> sigs, byte[] file)
    {
        if (sigs.Count < 2) return sigs;

        for (int i = 0; i < sigs.Count; i++)
        {
            var s = sigs[i];
            if (s.CoversWholeDocument || !s.CryptographicallyValid) continue;

            // A later signature that reaches the end of the file and verifies covers everything
            // added after this one — including this signature's own bytes.
            var later = sigs
                .Where(o => o.CryptographicallyValid
                            && o.CoversWholeDocument
                            && o.CoveredBytes > s.CoveredBytes)
                .OrderBy(o => o.CoveredBytes)
                .FirstOrDefault();

            if (later is null) continue;

            // A later signature is not enough on its own: whoever appended it could have rewritten
            // a page on the way past. Only accept it if the update added a signature and nothing
            // else — otherwise this signer's document is not the one you are looking at.
            if (!IncrementalUpdateAudit.OnlySignaturesAdded(file, s.CoveredBytes, out string why))
            {
                sigs[i] = s with
                {
                    Problem = $"the document was changed after this signature was made — {why}",
                };
                continue;
            }

            sigs[i] = s with { SupersededBy = later.SignerName };
        }
        return sigs;
    }

    private static PdfSignatureDetails Verify(string fieldName, PdfDictionary sig, byte[] file)
    {
        string subFilter = sig.Elements.GetName("/SubFilter");
        string? reason = Nn(sig.Elements.GetString("/Reason"));
        string? location = Nn(sig.Elements.GetString("/Location"));
        string? contact = Nn(sig.Elements.GetString("/ContactInfo"));
        DateTime? signedAt = ParsePdfDate(sig.Elements.GetString("/M"));
        string? nameHint = Nn(sig.Elements.GetString("/Name"));

        var br = sig.Elements.GetArray("/ByteRange");
        if (br is null || br.Elements.Count != 4)
            return Broken(fieldName, nameHint, reason, location, contact, signedAt, subFilter,
                "the signature has no usable /ByteRange");

        int a = (int)br.Elements.GetReal(0), b = (int)br.Elements.GetReal(1);
        int c = (int)br.Elements.GetReal(2), d = (int)br.Elements.GetReal(3);

        if (a < 0 || b < 0 || c < b || (long)c + d > file.Length)
            return Broken(fieldName, nameHint, reason, location, contact, signedAt, subFilter,
                "the signature's /ByteRange does not fit the file");

        // How far this signature reaches. A signature that does not reach the end of the file
        // leaves a tail it does not vouch for — which is either the classic "content appended
        // after signing" attack, or a legitimate counter-signature. LinkCounterSignatures decides.
        long coveredBytes = (long)c + d;
        bool coversWhole = a == 0 && coveredBytes == file.Length;

        // The /ByteRange gap [b, c) is exactly the /Contents hex string, delimiters included.
        // Slicing it out beats scanning the file and correlates correctly per signature.
        byte[] cms;
        try
        {
            cms = TrimDer(HexBetweenAngleBrackets(file, b, c));
        }
        catch (Exception ex)
        {
            return Broken(fieldName, nameHint, reason, location, contact, signedAt, subFilter,
                $"the signature's /Contents could not be read ({ex.Message})");
        }

        // Rebuild exactly the bytes that were signed: everything except the /Contents hole.
        var signed = new byte[b + d];
        Array.Copy(file, a, signed, 0, b);
        Array.Copy(file, c, signed, b, d);

        string signer = nameHint ?? "(unknown)";
        bool selfSigned = false;
        try
        {
            var cmsMsg = new SignedCms(new ContentInfo(signed), detached: true);
            cmsMsg.Decode(cms);

            var cert = cmsMsg.SignerInfos.Count > 0 ? cmsMsg.SignerInfos[0].Certificate : null;
            bool trustedHere = false;
            if (cert is not null)
            {
                signer = CertificateService.CommonNameOf(cert);
                selfSigned = string.Equals(cert.Subject, cert.Issuer, StringComparison.Ordinal);
                trustedHere = CertificateService.IsTrustedOnThisMachine(cert);
            }

            // verifySignatureOnly: we are checking document integrity + signer identity, not
            // whether the issuer chains to a trusted root. Chain trust is reported separately
            // (SelfSigned / TrustedOnThisMachine) so we never imply a self-signed certificate is
            // CA-backed — while still telling the truth when this computer does trust it.
            cmsMsg.CheckSignature(verifySignatureOnly: true);

            return new PdfSignatureDetails(fieldName, signer, reason, location, contact, signedAt,
                subFilter, coversWhole, CryptographicallyValid: true, selfSigned, Problem: null,
                CoveredBytes: coveredBytes, TrustedOnThisMachine: trustedHere);
        }
        catch (Exception ex)
        {
            return new PdfSignatureDetails(fieldName, signer, reason, location, contact, signedAt,
                subFilter, coversWhole, CryptographicallyValid: false, selfSigned,
                Problem: $"the document was modified after signing, or the signature is corrupt ({ex.Message})",
                CoveredBytes: coveredBytes);
        }
    }

    /// <summary>The picture drawn into the signature's visible block, if it has one — read back
    /// out of the appearance stream's own image XObject (see <see cref="SignatureImageXObject.TryExtract"/>),
    /// since PDFium never renders <c>/FT /Sig</c> widgets for us to fall back on.</summary>
    private static byte[]? ExtractAppearanceImage(PdfAcroField field)
    {
        var xobjects = field.Elements.GetDictionary("/AP")?.Elements.GetDictionary("/N")
            ?.Elements.GetDictionary("/Resources")?.Elements.GetDictionary("/XObject");
        if (xobjects is null) return null;

        foreach (var key in xobjects.Elements.Keys)
            if (xobjects.Elements.GetDictionary(key) is { } cand &&
                cand.Elements.GetName("/Subtype") == "/Image" &&
                SignatureImageXObject.TryExtract(cand, out var png))
                return png;
        return null;
    }

    private static PdfSignatureDetails Broken(
        string fieldName, string? signer, string? reason, string? location, string? contact,
        DateTime? at, string subFilter, string problem) =>
        new(fieldName, signer ?? "(unknown)", reason, location, contact, at, subFilter,
            CoversWholeDocument: false, CryptographicallyValid: false, SelfSigned: false, Problem: problem);

    /// <summary>
    /// PdfSharp's <c>PdfDocument.AcroForm</c> THROWS when the document has no form rather than
    /// returning null, so every read path must check the catalog first.
    /// </summary>
    internal static PdfAcroForm? AcroFormOf(PdfDocument doc) =>
        doc.Internals.Catalog.Elements.ContainsKey("/AcroForm") ? doc.AcroForm : null;

    /// <summary>Reads the hex string inside &lt;…&gt; within <c>file[from, to)</c>.</summary>
    private static byte[] HexBetweenAngleBrackets(byte[] file, int from, int to)
    {
        int lt = Array.IndexOf(file, (byte)'<', from);
        if (lt < 0 || lt >= to) throw new FormatException("no '<' found");
        int gt = Array.IndexOf(file, (byte)'>', lt);
        if (gt < 0 || gt > to) throw new FormatException("no '>' found");

        var hex = new System.Text.StringBuilder(gt - lt);
        for (int i = lt + 1; i < gt; i++)
            if (Uri.IsHexDigit((char)file[i])) hex.Append((char)file[i]);
        if (hex.Length % 2 != 0) hex.Length--;   // defensive: never throw on an odd nibble
        return Convert.FromHexString(hex.ToString());
    }

    /// <summary>
    /// /Contents is zero-padded out to the size reserved before signing. Take exactly the
    /// leading DER TLV so the CMS parser doesn't choke on the padding.
    /// </summary>
    private static byte[] TrimDer(byte[] der)
    {
        if (der.Length < 2) return der;
        int i = 1;
        int len = der[i++];
        if (len > 0x80)
        {
            int n = len - 0x80;
            if (n > 4 || i + n > der.Length) return der;
            len = 0;
            for (int k = 0; k < n; k++) len = (len << 8) | der[i++];
        }
        else if (len == 0x80) return der;   // indefinite length: leave as-is

        int total = i + len;
        return total > 0 && total <= der.Length ? der[..total] : der;
    }

    /// <summary>Parses a PDF date string, e.g. <c>D:20260711153000+01'00'</c>.</summary>
    private static DateTime? ParsePdfDate(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        s = s.Trim();
        if (s.StartsWith("D:", StringComparison.Ordinal)) s = s[2..];

        var digits = new string(s.TakeWhile(char.IsDigit).ToArray());
        if (digits.Length < 8) return null;
        if (digits.Length > 14) digits = digits[..14];

        string[] formats = ["yyyyMMddHHmmss", "yyyyMMddHHmm", "yyyyMMddHH", "yyyyMMdd"];
        return DateTime.TryParseExact(digits, formats, CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var dt) ? dt : null;
    }

    private static string? Nn(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
