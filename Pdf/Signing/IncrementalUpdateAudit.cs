using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace PdfStudio.Pdf.Signing;

/// <summary>
/// Tells "someone signed this too" apart from "someone changed this".
///
/// <para>Both look identical from a distance: bytes appended after a signature's range. A
/// counter-signature is legitimate and must not be reported as tampering (see
/// <see cref="PdfIncrementalSigner"/>). But an attacker can append an update just as easily —
/// replacing a page's content stream and adding a signature of their own over the result. If we
/// accepted any appended update that ends in a valid signature, we would rubber-stamp exactly
/// that attack.</para>
///
/// <para>So we look at <i>what</i> the update redefined. Signing (and the form-filling that goes
/// with it) only ever (re)defines a knowable set of objects: the <c>/AcroForm</c> (to set
/// <c>/SigFlags</c>), the signature field it fills (to add <c>/V</c> and an appearance), the
/// <i>form fields the signer completed</i> — the "Date"/"Name" lines and any other input beside
/// their signature — plus objects that did not exist before. Filling in a form field is what an
/// approval signature is <i>meant</i> to permit (it is exactly what Acrobat allows after an
/// ordinary recipient signature), so a counter-party completing their own fields is not tampering.
/// Anything <i>else</i> that already existed and got a new definition — a page, a content stream,
/// the catalog, a font — is a change to the document's substance, and we say so.</para>
///
/// <para>The classification reads the raw file, not PdfSharp's object model, so it never depends
/// on the two agreeing about object numbers: a PDF reader is free to renumber objects when it
/// loads a file, and comparing a renumbered model against the file's own cross-reference table
/// would be meaningless.</para>
///
/// <para><b>Limits, stated plainly.</b> This is a structural check, not a proof. A redefined
/// signature field is permitted (that is how a field gets its <c>/V</c>), so an attacker who can
/// append an update could still enlarge that field's own appearance to cover the page — the
/// "hide" family of PDF attacks. Guarding that fully means diffing rendered pages, which no
/// mainstream reader does either. What this check does guarantee is that page content and the
/// document's other objects were not swapped out behind an earlier signer's back.</para>
/// </summary>
internal static class IncrementalUpdateAudit
{
    /// <summary>The object numbers a cross-reference section defines, and where the section sits.</summary>
    private sealed record Section(long Offset, HashSet<int> Objects);

    /// <summary>
    /// True when every object (re)defined after byte <paramref name="coveredBytes"/> is one that
    /// adding a signature is allowed to touch. <paramref name="reason"/> names the first offender.
    /// </summary>
    internal static bool OnlySignaturesAdded(byte[] file, long coveredBytes, out string reason)
    {
        reason = "";
        string text = Encoding.Latin1.GetString(file);

        var sections = ReadSections(file, text);
        if (sections.Count == 0)
        {
            // No xref chain we can follow — we cannot vouch for what changed, so don't.
            reason = "the file's cross-reference table could not be read";
            return false;
        }

        int acroObject = AcroFormObjectNumber(text);

        var before = new HashSet<int>();
        var after = new HashSet<int>();
        foreach (var s in sections)
            (s.Offset < coveredBytes ? before : after).UnionWith(s.Objects);

        // Collect every offender, then report deterministically (lowest object number), preferring
        // a page — the most alarming thing to find swapped — so the message is stable and useful.
        var offenders = new List<int>();
        foreach (int obj in after)
        {
            // Brand-new objects are fine: an earlier signer could not have signed over something
            // that did not exist, and every redefinition of something that did is checked here.
            if (!before.Contains(obj)) continue;

            // The form dictionary is redefined to raise /SigFlags — expected.
            if (obj == acroObject) continue;

            // A signature field is redefined to receive /V — expected. Read its *new* definition
            // (the last one in the file) and allow it only if it really is a signature field.
            if (IsSignatureObject(text, obj)) continue;

            // A form field the signer filled in (a text/checkbox/choice field, or its widget) — the
            // "Date"/"Name" lines beside the signature, and any other input a counter-party
            // completes. Filling a field is precisely what an approval signature permits.
            if (IsFillableField(text, obj)) continue;

            offenders.Add(obj);
        }

        if (offenders.Count == 0) return true;

        int worst = offenders.FirstOrDefault(o => RedefinesA(text, o, "/Page"),
                                             offenders.Min());
        reason = $"{Describe(text, worst)} was replaced after this signature was made";
        return false;
    }

    private static bool RedefinesA(string text, int number, string type) =>
        LastDefinition(text, number) is { } body && Regex.IsMatch(body, $@"/Type\s*{Regex.Escape(type)}\b");

    /// <summary>A human label for a redefined object, e.g. "a page (object 2)".</summary>
    private static string Describe(string text, int number)
    {
        string? body = LastDefinition(text, number);
        string kind =
            body is null ? "an object"
            : Regex.IsMatch(body, @"/Type\s*/Page\b") ? "a page"
            : Regex.IsMatch(body, @"/Type\s*/Pages\b") ? "the page tree"
            : Regex.IsMatch(body, @"/Type\s*/Catalog\b") ? "the document catalog"
            : Regex.IsMatch(body, @"/Type\s*/Font") ? "a font"
            : body.Contains("stream", StringComparison.Ordinal) ? "a content stream"
            : "an object";
        return $"{kind} (object {number})";
    }

    /// <summary>The object number the catalog's <c>/AcroForm</c> points at, or -1.</summary>
    private static int AcroFormObjectNumber(string text)
    {
        var m = Regex.Match(text, @"/AcroForm\s+(\d+)\s+\d+\s+R");
        return m.Success ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : -1;
    }

    /// <summary>
    /// True when object <paramref name="number"/>'s most recent definition is a signature field
    /// or a signature dictionary — the only two an incremental signature legitimately (re)writes.
    /// </summary>
    private static bool IsSignatureObject(string text, int number)
    {
        // A signature field is /FT /Sig (our fields are self-contained, so /FT is on the object
        // itself); a signature dictionary is /Type /Sig. A page or content stream is neither.
        return LastDefinition(text, number) is { } body
            && (Regex.IsMatch(body, @"/FT\s*/Sig\b") || Regex.IsMatch(body, @"/Type\s*/Sig\b"));
    }

    /// <summary>
    /// True when object <paramref name="number"/>'s latest definition is a fillable form field (a
    /// text, button/checkbox or choice field) or a bare widget annotation — the objects a signer
    /// touches when they complete the form beside their signature. A page carries <c>/Type /Page</c>,
    /// not a field type, so it is never mistaken for one here.
    /// </summary>
    private static bool IsFillableField(string text, int number)
    {
        if (LastDefinition(text, number) is not { } body) return false;
        if (Regex.IsMatch(body, @"/Type\s*/Page\b")) return false;   // never a page, whatever else it says
        return Regex.IsMatch(body, @"/FT\s*/(Tx|Btn|Ch)\b")
            || Regex.IsMatch(body, @"/Subtype\s*/Widget\b");
    }

    /// <summary>The body of the last "N 0 obj … endobj" for an object — the definition in force.</summary>
    private static string? LastDefinition(string text, int number)
    {
        int start = -1;
        for (var m = Regex.Match(text, $@"(?<![0-9]){number}\s+0\s+obj"); m.Success; m = m.NextMatch())
            start = m.Index;
        if (start < 0) return null;

        int end = text.IndexOf("endobj", start, StringComparison.Ordinal);
        return end < 0 ? text[start..] : text[start..end];
    }

    /// <summary>
    /// Walks the cross-reference chain from the last <c>startxref</c> back through every
    /// <c>/Prev</c>, collecting the object numbers each section defines. Classic tables only —
    /// which is what this app writes, and what it can append to.
    /// </summary>
    private static List<Section> ReadSections(byte[] file, string text)
    {
        var sections = new List<Section>();

        var starts = Regex.Matches(text, @"startxref\s+(\d+)");
        if (starts.Count == 0) return sections;

        long offset = long.Parse(starts[^1].Groups[1].Value, CultureInfo.InvariantCulture);
        var visited = new HashSet<long>();

        while (offset >= 0 && offset < file.Length && visited.Add(offset))
        {
            var objects = new HashSet<int>();

            // "xref" then subsections of "<first> <count>" then <count> 20-byte entries.
            var m = Regex.Match(text[(int)offset..], @"\G\s*xref\s*?\n");
            if (!m.Success) return [];   // an xref stream, or something we don't understand

            int p = (int)offset + m.Length;
            while (true)
            {
                var sub = Regex.Match(text[p..], @"\G(\d+)\s+(\d+)\s*?\n");
                if (!sub.Success) break;

                int first = int.Parse(sub.Groups[1].Value, CultureInfo.InvariantCulture);
                int count = int.Parse(sub.Groups[2].Value, CultureInfo.InvariantCulture);
                p += sub.Length;

                for (int i = 0; i < count; i++)
                {
                    var entry = Regex.Match(text[p..], @"\G(\d{10})\s(\d{5})\s([nf])[ \r][ \r\n]");
                    if (!entry.Success) return [];
                    if (entry.Groups[3].Value == "n") objects.Add(first + i);
                    p += entry.Length;
                }
            }

            sections.Add(new Section(offset, objects));

            var prev = Regex.Match(text[p..], @"\Gtrailer\s*(?s).*?/Prev\s+(\d+)");
            if (!prev.Success) break;
            offset = long.Parse(prev.Groups[1].Value, CultureInfo.InvariantCulture);
        }

        return sections;
    }
}
