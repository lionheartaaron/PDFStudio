using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using PdfSharp.Pdf.Signatures;
using PdfStudio.App;
using PdfStudio.Pdf.Forms;

namespace PdfStudio.Pdf.Signing;

/// <summary>
/// Signs one existing (empty) signature field by appending an <b>incremental update</b> to the
/// file — ISO 32000-1 §7.5.6.
///
/// <para>This is what makes a two-party document work. <see cref="PdfSignService"/> signs by
/// re-saving the whole document, which rewrites every byte and so invalidates any signature
/// already there. An incremental update instead leaves the original bytes <i>untouched</i> and
/// appends the new objects, a new cross-reference section pointing back at the old one, and a new
/// trailer. Everything the first signer signed still hashes to the same value, so their signature
/// stays valid while the second party's is added.</para>
///
/// <para>The appended section contains only: the new signature dictionary, the appearance stream
/// for its visible block, an updated copy of the signature field (now carrying <c>/V</c>), and an
/// updated <c>/AcroForm</c>. No page content is rewritten — that is what lets a reader class the
/// change as "a signature was added" rather than "the document was altered".</para>
/// </summary>
internal static class PdfIncrementalSigner
{
    static PdfIncrementalSigner() => PdfFonts.UseInstalledFonts();

    /// <summary>Every /ByteRange number is written at this fixed width so the array's length is
    /// known before the offsets it describes are — then the digits are patched in place.</summary>
    private const int RangeDigits = 10;

    /// <summary>
    /// Signs the empty signature field named <paramref name="fieldName"/> in
    /// <paramref name="inputPath"/> and writes the result to <paramref name="outputPath"/>.
    /// Returns the name the signature was made under.
    ///
    /// <para><paramref name="companions"/> are empty text fields to fill in the <i>same</i>
    /// incremental update — the "Date" and "Name" lines beside a signature, so signing also dates
    /// and names itself. They land inside the signature's byte range, so the signature covers and
    /// vouches for them, and (like the signature) they leave every earlier signature intact.</para>
    /// </summary>
    internal static async Task<string> SignFieldAsync(
        string inputPath, string fieldName, SignOptions o, string outputPath,
        IReadOnlyList<(string Field, string Value)>? companions = null)
    {
        var cert = CertificateService.Resolve(o.Certificate, o.CertificatePath, o.CertificatePassword);
        var info = CertificateService.Describe(cert);
        if (info.Expired)
            throw new InvalidOperationException(
                $"That certificate is not valid today (valid {info.NotBefore:yyyy-MM-dd} → {info.NotAfter:yyyy-MM-dd}).");

        byte[] original = File.ReadAllBytes(inputPath);
        string signer = CertificateService.CommonNameOf(cert);

        Uri? tsa = null;
        if (!string.IsNullOrWhiteSpace(o.TimestampUrl) &&
            !Uri.TryCreate(o.TimestampUrl.Trim(), UriKind.Absolute, out tsa))
            throw new InvalidOperationException($"Not a valid timestamp URL: {o.TimestampUrl}");

        // The signer is nullable in PdfSharp's signature but not annotated; null = no timestamp.
        var pdfSigner = new PdfSharpDefaultSigner(cert, PdfMessageDigestType.SHA256, tsa!);
        int reserve = await pdfSigner.GetSignatureSizeAsync();

        // Read-only-in-spirit: we mutate the in-memory model to mint new objects and learn their
        // numbers, but we never Save() — the original bytes are copied out verbatim.
        using var doc = PdfReader.Open(inputPath, PdfDocumentOpenMode.Modify);

        var acro = doc.Internals.Catalog.Elements.GetDictionary("/AcroForm")
            ?? throw new InvalidOperationException("This PDF has no form, so it has no signature field to sign.");

        var field = FindSignatureField(acro, fieldName)
            ?? throw new InvalidOperationException(
                $"There is no signature field named “{fieldName}” in this PDF.");

        if (field.Elements.ContainsKey("/V"))
            throw new InvalidOperationException(
                $"The signature field “{fieldName}” has already been signed.");

        int maxBefore = MaxObjectNumber(doc);
        var rect = ReadRect(field);
        var signedAt = DateTime.Now;

        // ── The objects the update adds ──────────────────────────────────────────────
        PdfDictionary? appearance = o.Visible && rect.Width > 1 && rect.Height > 1
            ? BuildAppearance(doc, rect, signer, signedAt, o.Reason, o.Location, o.SignatureImage)
            : null;

        // PdfSharp mints the signature dictionary so it gets a real object number and /V can
        // reference it — but we serialize this one by hand, because its bytes must land at
        // offsets we can predict and patch.
        var sig = new PdfDictionary(doc);
        doc.Internals.AddObject(sig);
        int sigNumber = sig.Reference!.ObjectNumber;

        field.Elements.SetReference("/V", sig);
        if (appearance is not null)
        {
            var ap = new PdfDictionary(doc);
            ap.Elements.SetReference("/N", appearance);
            field.Elements.SetValue("/AP", ap);
        }
        field.Elements.SetInteger("/F", 4);   // print

        // /SigFlags 3 = the document contains signatures, and must be saved incrementally.
        acro.Elements.SetInteger("/SigFlags", 3);

        // Fold in the other fields the signer chose to fill in the guided walk — the "Date" and
        // "Name" lines beside the signature, plus any other form input they completed. Each is a
        // pre-existing field we change (its /V and a fresh appearance), so it joins the appended
        // section and is covered by — vouched for by — this signature.
        var companionFields = new List<PdfDictionary>();
        if (companions is not null)
        {
            foreach (var (cName, cValue) in companions)
            {
                if (string.IsNullOrWhiteSpace(cName)) continue;

                var cf = FindField(acro, cName);
                if (cf is null) continue;
                string ft = cf.Elements.GetName("/FT");

                if (ft == "/Btn")
                {
                    // A checkbox: set the value/appearance-state; its on/off /AP already exists.
                    string on = OnStateOf(cf) ?? "Yes";
                    bool ticked = IsTruthy(cValue);
                    cf.Elements.SetName("/V", ticked ? $"/{on}" : "/Off");
                    cf.Elements.SetName("/AS", ticked ? $"/{on}" : "/Off");
                }
                else if (ft is "/Tx" or "/Ch")
                {
                    if (string.IsNullOrEmpty(cValue)) continue;
                    cf.Elements.SetString("/V", cValue);

                    var tRect = ReadRect(cf);
                    if (tRect.Width > 1 && tRect.Height > 1)
                    {
                        bool multiline = (cf.Elements.GetInteger("/Ff") & 0x1000) != 0;
                        var xobj = PdfFieldAppearance.BuildText(doc, tRect, cValue, FontSizeOf(cf, tRect.Height), multiline);
                        var ap = new PdfDictionary(doc);
                        ap.Elements.SetReference("/N", xobj);
                        cf.Elements.SetValue("/AP", ap);
                    }
                }
                else continue;

                // Locked, the same as the signature itself: a field you filled in while signing
                // should be as final as the signature is, not still open to editing afterwards in
                // some other viewer. A field the walk never touched (someone else's) is untouched
                // here and stays editable.
                cf.Elements.SetInteger("/Ff", cf.Elements.GetInteger("/Ff") | 1);
                cf.Elements.SetInteger("/F", 4);   // print
                companionFields.Add(cf);
            }
        }

        // ── Assemble the appended section ────────────────────────────────────────────
        var body = new MemoryStream();
        var offsets = new SortedDictionary<int, long>();   // object number → byte offset

        long baseOffset = original.Length;
        if (original.Length > 0 && original[^1] != (byte)'\n')
        {
            body.WriteByte((byte)'\n');
        }

        // Everything PdfSharp minted for us (the appearance, its image, its fonts), plus the two
        // existing objects we changed. The signature dictionary is written separately, below.
        var toWrite = new List<PdfObject>();
        foreach (var obj in doc.Internals.GetAllObjects())
            if (obj.Reference!.ObjectNumber > maxBefore && obj.Reference.ObjectNumber != sigNumber)
                toWrite.Add(obj);
        toWrite.Add(field);
        toWrite.Add(acro);
        foreach (var cf in companionFields) toWrite.Add(cf);

        foreach (var obj in toWrite.OrderBy(x => x.Reference!.ObjectNumber))
        {
            offsets[obj.Reference!.ObjectNumber] = baseOffset + body.Position;
            byte[] serialized = SerializeObject(doc, obj);
            body.Write(serialized, 0, serialized.Length);
        }

        // The signature dictionary, hand-written so /ByteRange and /Contents have known widths.
        offsets[sigNumber] = baseOffset + body.Position;
        int contentsValueStart = WriteSignatureDictionary(
            body, sigNumber, signer, signedAt, o, reserve,
            (int)(baseOffset + body.Position));

        // ── The cross-reference section and trailer ──────────────────────────────────
        long xrefOffset = baseOffset + body.Position;
        WriteXref(body, offsets);
        WriteTrailer(body, doc, original, offsets.Keys.Max() + 1, PreviousStartXref(original), xrefOffset);

        byte[] file = Concat(original, body.ToArray());

        // ── Byte range, then sign what it covers ─────────────────────────────────────
        int contentsStart = contentsValueStart;                 // the '<'
        int contentsEnd = contentsStart + 1 + reserve * 2 + 1;  // past the '>'

        if (file[contentsStart] != (byte)'<' || file[contentsEnd - 1] != (byte)'>')
            throw new InvalidOperationException(
                "Internal error: the signature placeholder is not where it was written.");

        PatchByteRange(file, contentsStart, contentsEnd);

        using var signedBytes = new MemoryStream(file.Length - (contentsEnd - contentsStart));
        signedBytes.Write(file, 0, contentsStart);
        signedBytes.Write(file, contentsEnd, file.Length - contentsEnd);
        signedBytes.Position = 0;

        byte[] cms = await pdfSigner.GetSignatureAsync(signedBytes);
        if (cms.Length > reserve)
            throw new InvalidOperationException(
                $"The signature needs {cms.Length} bytes but only {reserve} were reserved.");

        // Hex into the placeholder; the unused tail stays as zeros, which every CMS reader
        // ignores (the DER length prefix says where the structure ends).
        string hex = Convert.ToHexString(cms);
        Encoding.ASCII.GetBytes(hex).CopyTo(file, contentsStart + 1);

        File.WriteAllBytes(outputPath, file);
        return signer;
    }

    /// <summary>The unsigned signature fields in a document, in document order.</summary>
    internal static IReadOnlyList<string> UnsignedFields(string path)
    {
        try
        {
            using var doc = PdfReader.Open(path, PdfDocumentOpenMode.Modify);
            var acro = doc.Internals.Catalog.Elements.GetDictionary("/AcroForm");
            if (acro?.Elements.GetArray("/Fields") is not { } fields) return [];

            var names = new List<string>();
            for (int i = 0; i < fields.Elements.Count; i++)
            {
                if (fields.Elements.GetDictionary(i) is not { } f) continue;
                if (f.Elements.GetName("/FT") != "/Sig") continue;
                if (f.Elements.ContainsKey("/V")) continue;     // already signed
                string t = f.Elements.GetString("/T");
                if (!string.IsNullOrEmpty(t)) names.Add(t);
            }
            return names;
        }
        catch
        {
            return [];
        }
    }

    // ── Locating things ─────────────────────────────────────────────────────────────

    private static PdfDictionary? FindSignatureField(PdfDictionary acro, string name)
    {
        if (acro.Elements.GetArray("/Fields") is not { } fields) return null;
        for (int i = 0; i < fields.Elements.Count; i++)
        {
            if (fields.Elements.GetDictionary(i) is not { } f) continue;
            if (f.Elements.GetName("/FT") != "/Sig") continue;
            if (string.Equals(f.Elements.GetString("/T"), name, StringComparison.Ordinal)) return f;
        }
        return null;
    }

    /// <summary>A top-level field by name, whatever its type.</summary>
    private static PdfDictionary? FindField(PdfDictionary acro, string name)
    {
        if (acro.Elements.GetArray("/Fields") is not { } fields) return null;
        for (int i = 0; i < fields.Elements.Count; i++)
        {
            if (fields.Elements.GetDictionary(i) is not { } f) continue;
            if (string.Equals(f.Elements.GetString("/T"), name, StringComparison.Ordinal)) return f;
        }
        return null;
    }

    /// <summary>A checkbox's "on" appearance state — the /AP /N key that isn't /Off.</summary>
    private static string? OnStateOf(PdfDictionary field)
    {
        var n = field.Elements.GetDictionary("/AP")?.Elements.GetDictionary("/N");
        if (n is null) return null;
        foreach (var key in n.Elements.Keys)
            if (key != "/Off") return key.TrimStart('/');
        return null;
    }

    private static bool IsTruthy(string s) =>
        s.Trim().ToLowerInvariant() is "yes" or "y" or "true" or "1" or "on" or "checked" or "x";

    /// <summary>The font size a text field's /DA asks for ("/Helv 10 Tf …"), or a size that fits
    /// the box when the /DA says "auto" (0) or is missing.</summary>
    private static double FontSizeOf(PdfDictionary field, double height)
    {
        var da = field.Elements.GetString("/DA");
        if (!string.IsNullOrEmpty(da))
        {
            var parts = da.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            for (int i = 1; i < parts.Length; i++)
                if (parts[i] == "Tf" &&
                    double.TryParse(parts[i - 1], NumberStyles.Any, CultureInfo.InvariantCulture, out double s) && s > 0)
                    return s;
        }
        return Math.Clamp(height * 0.62, 6, 12);
    }

    private static XRect ReadRect(PdfDictionary field)
    {
        if (field.Elements.GetArray("/Rect") is not { } r || r.Elements.Count != 4)
            return new XRect(0, 0, 0, 0);

        double x1 = r.Elements.GetReal(0), y1 = r.Elements.GetReal(1);
        double x2 = r.Elements.GetReal(2), y2 = r.Elements.GetReal(3);
        return new XRect(Math.Min(x1, x2), Math.Min(y1, y2), Math.Abs(x2 - x1), Math.Abs(y2 - y1));
    }

    private static int MaxObjectNumber(PdfDocument doc) =>
        doc.Internals.GetAllObjects().Max(o => o.Reference!.ObjectNumber);

    /// <summary>The offset the file's last <c>startxref</c> points at — our <c>/Prev</c>.</summary>
    private static long PreviousStartXref(byte[] file)
    {
        // Look only at the tail: startxref is the last thing before %%EOF.
        int from = Math.Max(0, file.Length - 2048);
        string tail = Encoding.Latin1.GetString(file, from, file.Length - from);

        var matches = Regex.Matches(tail, @"startxref\s+(\d+)");
        if (matches.Count == 0)
            throw new InvalidOperationException("This PDF has no startxref — it cannot be appended to.");

        return long.Parse(matches[^1].Groups[1].Value, CultureInfo.InvariantCulture);
    }

    // ── Writing ─────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Serializes one object to "N G obj ... endobj" bytes, the way <c>doc.Save()</c> would —
    /// which <c>doc.Internals.WriteObject</c> (PdfSharp's only public serializer) does not: it
    /// always writes with <c>PdfWriterOptions.OmitStream</c>, an API documented "for debugging
    /// purposes only ... the result is not valid PDF", so any stream content comes out as a
    /// short placeholder string instead of the real bytes. That silently produces a signed PDF
    /// whose appearance streams — a signature's visible image among them — are corrupt (the
    /// dictionary's real <c>/Length</c> no longer matches what follows "stream", so a reader
    /// either misparses the rest of the file or decodes garbage). Splice the real bytes in over
    /// the placeholder ourselves; <c>/Length</c> is already correct, set from the real byte count
    /// when the stream was created.
    /// </summary>
    private static byte[] SerializeObject(PdfDocument doc, PdfObject obj)
    {
        using var buffer = new MemoryStream();
        doc.Internals.WriteObject(buffer, obj);
        byte[] written = buffer.ToArray();

        if (obj is not PdfDictionary { Stream: { } stream }) return written;

        byte[] marker = "\nstream\n"u8.ToArray();
        int markerAt = IndexOf(written, marker, 0);
        if (markerAt < 0)
            throw new InvalidOperationException("Internal error: a stream object was serialized without a 'stream' keyword.");
        int dataStart = markerAt + marker.Length;

        byte[] endMarker = "\nendstream"u8.ToArray();
        int endAt = IndexOf(written, endMarker, dataStart);
        if (endAt < 0)
            throw new InvalidOperationException("Internal error: a stream object was serialized without an 'endstream' keyword.");

        byte[] real = stream.Value;
        var result = new byte[dataStart + real.Length + (written.Length - endAt)];
        Array.Copy(written, 0, result, 0, dataStart);
        Array.Copy(real, 0, result, dataStart, real.Length);
        Array.Copy(written, endAt, result, dataStart + real.Length, written.Length - endAt);
        return result;
    }

    /// <summary>
    /// Writes the signature dictionary by hand and returns the absolute offset of the <c>&lt;</c>
    /// that opens /Contents. PdfSharp would escape and lay this out its own way; signing needs the
    /// /Contents hole and the /ByteRange digits to be exactly where and how wide we expect.
    /// </summary>
    private static int WriteSignatureDictionary(
        Stream body, int objectNumber, string signer, DateTime signedAt,
        SignOptions o, int reserve, int absoluteStart)
    {
        var sb = new StringBuilder();
        sb.Append(objectNumber).Append(" 0 obj\n<<\n");
        sb.Append("/Type /Sig\n");
        sb.Append("/Filter /Adobe.PPKLite\n");
        sb.Append("/SubFilter /adbe.pkcs7.detached\n");
        sb.Append("/Name ").Append(PdfString(signer)).Append('\n');
        sb.Append("/M ").Append(PdfString(PdfDate(signedAt))).Append('\n');
        if (!string.IsNullOrWhiteSpace(o.Reason)) sb.Append("/Reason ").Append(PdfString(o.Reason!)).Append('\n');
        if (!string.IsNullOrWhiteSpace(o.Location)) sb.Append("/Location ").Append(PdfString(o.Location!)).Append('\n');
        if (!string.IsNullOrWhiteSpace(o.Contact)) sb.Append("/ContactInfo ").Append(PdfString(o.Contact!)).Append('\n');
        sb.Append("/Prop_Build << /App << /Name /PDFStudio /REx ").Append(PdfString(Cli.Version)).Append(" >> >>\n");

        // Fixed-width zero-padded placeholders: the digits get patched once the offsets are known,
        // and the array's byte length never changes.
        sb.Append("/ByteRange [")
          .Append(new string('0', RangeDigits)).Append(' ')
          .Append(new string('0', RangeDigits)).Append(' ')
          .Append(new string('0', RangeDigits)).Append(' ')
          .Append(new string('0', RangeDigits)).Append("]\n");

        sb.Append("/Contents ");

        byte[] head = Encoding.Latin1.GetBytes(sb.ToString());
        body.Write(head, 0, head.Length);

        int contentsAt = absoluteStart + head.Length;   // the '<' goes here

        // <0000…0> — reserve*2 hex digits, filled in after signing.
        body.WriteByte((byte)'<');
        for (int i = 0; i < reserve * 2; i++) body.WriteByte((byte)'0');
        body.WriteByte((byte)'>');

        byte[] tail = Encoding.Latin1.GetBytes("\n>>\nendobj\n");
        body.Write(tail, 0, tail.Length);

        return contentsAt;
    }

    /// <summary>Rewrites the four /ByteRange placeholders in place, keeping their width.</summary>
    private static void PatchByteRange(byte[] file, int contentsStart, int contentsEnd)
    {
        long[] range = [0, contentsStart, contentsEnd, file.Length - contentsEnd];

        // The array sits just before /Contents; find the '[' that opens it.
        int open = LastIndexOf(file, "/ByteRange ["u8, contentsStart);
        if (open < 0) throw new InvalidOperationException("Internal error: /ByteRange placeholder not found.");

        int p = open + "/ByteRange [".Length;
        foreach (long v in range)
        {
            string digits = v.ToString(CultureInfo.InvariantCulture).PadLeft(RangeDigits, '0');
            if (digits.Length != RangeDigits)
                throw new InvalidOperationException($"Internal error: offset {v} does not fit in {RangeDigits} digits.");
            for (int i = 0; i < RangeDigits; i++) file[p + i] = (byte)digits[i];
            p += RangeDigits + 1;   // + the separating space
        }
    }

    private static void WriteXref(Stream body, SortedDictionary<int, long> offsets)
    {
        var sb = new StringBuilder("xref\n");

        // Object 0 is always the head of the free list. Re-stating it is harmless and keeps
        // strict readers happy.
        sb.Append("0 1\n0000000000 65535 f \n");

        // The rest go out as contiguous runs, which is what a subsection header declares.
        foreach (var run in ContiguousRuns(offsets.Keys))
        {
            sb.Append(run[0]).Append(' ').Append(run.Count).Append('\n');
            foreach (int num in run)
                sb.Append(offsets[num].ToString("D10", CultureInfo.InvariantCulture)).Append(" 00000 n \n");
        }

        byte[] bytes = Encoding.Latin1.GetBytes(sb.ToString());
        body.Write(bytes, 0, bytes.Length);
    }

    private static void WriteTrailer(
        Stream body, PdfDocument doc, byte[] original, int size, long prev, long xrefOffset)
    {
        int root = doc.Internals.Catalog.Reference!.ObjectNumber;

        var sb = new StringBuilder("trailer\n<<\n");
        sb.Append("/Size ").Append(size).Append('\n');
        sb.Append("/Root ").Append(root).Append(" 0 R\n");

        if (doc.Info.Reference is { } infoRef)
            sb.Append("/Info ").Append(infoRef.ObjectNumber).Append(" 0 R\n");

        // Carry the original file identifier through — a reader uses it to tell that this really
        // is the same document, only later.
        if (OriginalId(original) is { } id) sb.Append("/ID ").Append(id).Append('\n');

        sb.Append("/Prev ").Append(prev).Append('\n');
        sb.Append(">>\nstartxref\n").Append(xrefOffset).Append("\n%%EOF\n");

        byte[] bytes = Encoding.Latin1.GetBytes(sb.ToString());
        body.Write(bytes, 0, bytes.Length);
    }

    private static string? OriginalId(byte[] file)
    {
        int from = Math.Max(0, file.Length - 4096);
        string tail = Encoding.Latin1.GetString(file, from, file.Length - from);
        var m = Regex.Match(tail, @"/ID\s*\[\s*<([0-9A-Fa-f]*)>\s*<([0-9A-Fa-f]*)>\s*\]");
        return m.Success ? $"[<{m.Groups[1].Value}><{m.Groups[2].Value}>]" : null;
    }

    // ── The visible block ───────────────────────────────────────────────────────────

    /// <summary>
    /// Builds the /AP /N form for the signature's visible block. Hand-built rather than drawn with
    /// XGraphics, because the objects have to be ones we can serialize into the appended section.
    /// </summary>
    private static PdfDictionary BuildAppearance(
        PdfDocument doc, XRect rect, string signer, DateTime signedAt,
        string? reason, string? location, byte[]? signatureImage)
    {
        double w = rect.Width, h = rect.Height;
        var content = new StringBuilder();

        content.Append("q\n");
        content.Append(CultureInfo.InvariantCulture, $"0.957 0.973 0.988 rg 0 0 {F(w)} {F(h)} re f\n");
        content.Append(CultureInfo.InvariantCulture,
            $"0.176 0.416 0.624 RG 1 w 0.5 0.5 {F(w - 1)} {F(h - 1)} re S\n");

        const double pad = 5;
        double imageH = h * 0.55;
        var resources = new PdfDictionary(doc);
        bool drewImage = false;

        if (signatureImage is { Length: > 0 } &&
            SignatureImageXObject.TryBuild(doc, signatureImage, out var img, out int pw, out int ph))
        {
            // Fit inside the top band, preserving aspect ratio, left-aligned.
            double scale = Math.Min((w - pad * 2) / pw, imageH / ph);
            double dw = pw * scale, dh = ph * scale;
            double ix = pad, iy = h - pad - imageH + (imageH - dh) / 2;

            var xobjects = new PdfDictionary(doc);
            xobjects.Elements.SetReference("/Img", img);
            resources.Elements.SetValue("/XObject", xobjects);

            content.Append(CultureInfo.InvariantCulture,
                $"q {F(dw)} 0 0 {F(dh)} {F(ix)} {F(iy)} cm /Img Do Q\n");
            drewImage = true;
        }

        var fonts = new PdfDictionary(doc);
        fonts.Elements.SetReference("/Helv", StandardFont(doc, "/Helvetica"));
        fonts.Elements.SetReference("/HelvB", StandardFont(doc, "/Helvetica-Bold"));
        resources.Elements.SetValue("/Font", fonts);

        if (!drewImage)
        {
            double size = Math.Clamp(imageH * 0.5, 9, 16);
            content.Append("BT 0.122 0.161 0.216 rg /HelvB ")
                   .Append(F(size)).Append(" Tf ")
                   .Append(F(pad)).Append(' ')
                   .Append(F(h - pad - size)).Append(" Td ")
                   .Append(PdfString(signer)).Append(" Tj ET\n");
        }

        // Detail lines beneath the image/name band.
        double lineH = Math.Max(6.5, (h - imageH - pad * 2) / 3.2);
        double fontSize = Math.Clamp(lineH * 0.78, 5.5, 8.0);
        double ty = h - imageH - pad * 0.5;

        foreach (string line in DetailLines(signer, signedAt, reason, location))
        {
            ty -= lineH;
            if (ty < pad * 0.5) break;
            content.Append("BT 0.42 0.447 0.502 rg /Helv ")
                   .Append(F(fontSize)).Append(" Tf ")
                   .Append(F(pad)).Append(' ').Append(F(ty)).Append(" Td ")
                   .Append(PdfString(line)).Append(" Tj ET\n");
        }

        content.Append("Q\n");

        var form = new PdfDictionary(doc);
        form.Elements.SetName("/Type", "/XObject");
        form.Elements.SetName("/Subtype", "/Form");
        form.Elements.SetValue("/BBox", Numbers(doc, 0, 0, w, h));
        form.Elements.SetValue("/Resources", resources);
        form.CreateStream(Encoding.Latin1.GetBytes(content.ToString()));
        doc.Internals.AddObject(form);
        return form;
    }

    private static IEnumerable<string> DetailLines(
        string signer, DateTime signedAt, string? reason, string? location)
    {
        yield return $"Digitally signed by {signer}";
        yield return $"Date: {signedAt:yyyy-MM-dd HH:mm} {TimeZoneInfo.Local.StandardName}";
        if (!string.IsNullOrWhiteSpace(reason)) yield return $"Reason: {reason}";
        if (!string.IsNullOrWhiteSpace(location)) yield return $"Location: {location}";
    }

    private static PdfDictionary StandardFont(PdfDocument doc, string baseFont)
    {
        var f = new PdfDictionary(doc);
        f.Elements.SetName("/Type", "/Font");
        f.Elements.SetName("/Subtype", "/Type1");
        f.Elements.SetName("/BaseFont", baseFont);
        f.Elements.SetName("/Encoding", "/WinAnsiEncoding");
        doc.Internals.AddObject(f);
        return f;
    }

    private static PdfArray Numbers(PdfDocument doc, params double[] values)
    {
        var a = new PdfArray(doc);
        foreach (var v in values) a.Elements.Add(new PdfReal(v));
        return a;
    }

    // ── Small helpers ───────────────────────────────────────────────────────────────

    private static string F(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>A PDF literal string, with the three characters that would end it escaped.</summary>
    private static string PdfString(string s)
    {
        var sb = new StringBuilder("(");
        foreach (char c in s)
        {
            if (c is '(' or ')' or '\\') sb.Append('\\');
            // Outside Latin-1 there is no literal-string encoding; drop rather than corrupt.
            sb.Append(c > 255 ? '?' : c);
        }
        return sb.Append(')').ToString();
    }

    /// <summary>A PDF date: <c>D:YYYYMMDDHHmmSS+HH'mm'</c>.</summary>
    private static string PdfDate(DateTime t)
    {
        var offset = TimeZoneInfo.Local.GetUtcOffset(t);
        char sign = offset < TimeSpan.Zero ? '-' : '+';
        return $"D:{t:yyyyMMddHHmmss}{sign}{Math.Abs(offset.Hours):00}'{Math.Abs(offset.Minutes):00}'";
    }

    private static List<List<int>> ContiguousRuns(IEnumerable<int> numbers)
    {
        var runs = new List<List<int>>();
        foreach (int n in numbers.OrderBy(x => x))
        {
            if (runs.Count > 0 && runs[^1][^1] == n - 1) runs[^1].Add(n);
            else runs.Add([n]);
        }
        return runs;
    }

    private static byte[] Concat(byte[] a, byte[] b)
    {
        var r = new byte[a.Length + b.Length];
        a.CopyTo(r, 0);
        b.CopyTo(r, a.Length);
        return r;
    }

    private static int LastIndexOf(byte[] hay, ReadOnlySpan<byte> needle, int before)
    {
        for (int i = Math.Min(before, hay.Length - needle.Length); i >= 0; i--)
        {
            bool ok = true;
            for (int j = 0; j < needle.Length; j++)
                if (hay[i + j] != needle[j]) { ok = false; break; }
            if (ok) return i;
        }
        return -1;
    }

    private static int IndexOf(byte[] hay, ReadOnlySpan<byte> needle, int from)
    {
        for (int i = from; i <= hay.Length - needle.Length; i++)
        {
            bool ok = true;
            for (int j = 0; j < needle.Length; j++)
                if (hay[i + j] != needle[j]) { ok = false; break; }
            if (ok) return i;
        }
        return -1;
    }
}
