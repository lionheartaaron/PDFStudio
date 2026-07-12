using System.Text;
using PdfSharp.Drawing;
using PdfSharp.Pdf;

namespace PdfStudio.Pdf.Forms;

/// <summary>
/// Builds a real <c>/AP /N</c> appearance stream for a text-like field (text, combo, list) so its
/// value is visible in every viewer — not just ones that regenerate appearances from
/// <c>/NeedAppearances</c>. PDFStudio's own PDFium-based preview never does that regeneration, and
/// neither do most non-Acrobat viewers, so a field without a real appearance stream renders blank.
///
/// Also sidesteps a PdfSharp quirk: <c>PdfTextField.Text</c>'s setter draws its own appearance with
/// a hardcoded 10pt Courier New, ignoring the field's <c>/DA</c> entirely.
/// </summary>
internal static class PdfFieldAppearance
{
    /// <summary>
    /// The point size a text-like field gets when nothing says otherwise — a fixed 12pt Helvetica
    /// for every such field, the same number <c>PdfFormBuilder</c> starts a freshly placed field
    /// at. Deliberately <b>not</b> derived from the field's own box height: that produced a
    /// different, seemingly arbitrary size for every field depending on how tall its box happened
    /// to be, which read as inconsistent rather than intentional — a signature line and a
    /// multi-line notes box would each get their own size for no reason a user could see.
    ///
    /// <para>12pt isn't an arbitrary round number: Acrobat's own "Auto" field-size behaviour is
    /// itself height-driven — its documented ratio works out to roughly 0.7× a field's height (an
    /// 0.92cm/26pt-tall field auto-sizes to 18pt) — and 12pt is what that same ratio gives for a
    /// normal single-line field height (~17pt), the size range most real single-line fields
    /// actually land in. So this is a fixed stand-in for "what a typical field auto-sizes to in
    /// Acrobat", not a departure from it — just without a different number for every field.</para>
    ///
    /// <para>On-screen zoom is a separate, later concern: it scales this fixed point size to
    /// screen pixels — see <c>SignView.DrawPreviewText</c> — it never changes what the point size
    /// itself is.</para>
    /// </summary>
    internal const double StandardFontSize = 12.0;

    /// <summary>Builds the appearance form XObject. Caller assigns it as the field's <c>/AP /N</c>.</summary>
    internal static PdfDictionary BuildText(PdfDocument doc, XRect rect, string text, double fontSize, bool multiline)
    {
        double w = Math.Max(1, rect.Width), h = Math.Max(1, rect.Height);
        fontSize = fontSize > 0 ? fontSize : StandardFontSize;

        var content = new StringBuilder();
        content.Append("/Tx BMC q\n");

        if (multiline)
        {
            double lineH = fontSize * 1.15;
            double y = h - lineH + fontSize * 0.15;
            foreach (var line in Wrap(text, w - 4, fontSize))
            {
                if (y < 1) break;
                AppendLine(content, line, fontSize, 2, y);
                y -= lineH;
            }
        }
        else
        {
            // A single line, vertically centred. The form's /BBox clips overflow, same as a real
            // form-fill environment would when the text is wider than the box.
            double y = Math.Max(1, (h - fontSize) / 2 + fontSize * 0.15);
            AppendLine(content, text.Replace('\n', ' '), fontSize, 2, y);
        }

        content.Append("Q EMC\n");

        var form = new PdfDictionary(doc);
        form.Elements.SetName("/Type", "/XObject");
        form.Elements.SetName("/Subtype", "/Form");
        form.Elements.SetValue("/BBox", Numbers(doc, 0, 0, w, h));

        var resources = new PdfDictionary(doc);
        var fonts = new PdfDictionary(doc);
        fonts.Elements.SetReference("/Helv", StandardFont(doc));
        resources.Elements.SetValue("/Font", fonts);
        form.Elements.SetValue("/Resources", resources);

        form.CreateStream(Encoding.Latin1.GetBytes(content.ToString()));
        doc.Internals.AddObject(form);
        return form;
    }

    private static void AppendLine(StringBuilder content, string line, double fontSize, double x, double y)
    {
        content.Append("BT 0 g /Helv ").Append(F(fontSize)).Append(" Tf ")
               .Append(F(x)).Append(' ').Append(F(y)).Append(" Td ")
               .Append(PdfString(line)).Append(" Tj ET\n");
    }

    /// <summary>
    /// Greedy word wrap using an estimated average glyph width — building a standalone appearance
    /// stream has no page to bind a measuring XGraphics to, so this trades exactness for not
    /// touching page content. Good enough for a field editor's wrap, not a typesetter.
    /// </summary>
    private static List<string> Wrap(string text, double width, double fontSize)
    {
        double avgCharWidth = fontSize * 0.5;
        int maxChars = Math.Max(1, (int)(width / avgCharWidth));

        var lines = new List<string>();
        foreach (var raw in text.Replace("\r\n", "\n").Split('\n'))
        {
            var words = raw.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0) { lines.Add(""); continue; }

            var line = new StringBuilder();
            foreach (var word in words)
            {
                var probe = line.Length == 0 ? word : $"{line} {word}";
                if (probe.Length > maxChars && line.Length > 0)
                {
                    lines.Add(line.ToString());
                    line.Clear().Append(word);
                }
                else
                {
                    line.Clear().Append(probe);
                }
            }
            if (line.Length > 0) lines.Add(line.ToString());
        }
        return lines.Count > 0 ? lines : [""];
    }

    private static PdfDictionary StandardFont(PdfDocument doc)
    {
        var f = new PdfDictionary(doc);
        f.Elements.SetName("/Type", "/Font");
        f.Elements.SetName("/Subtype", "/Type1");
        f.Elements.SetName("/BaseFont", "/Helvetica");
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

    private static string F(double v) => v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>A PDF literal string, with the three characters that would end it escaped.</summary>
    private static string PdfString(string s)
    {
        var sb = new StringBuilder("(");
        foreach (char c in s)
        {
            if (c is '(' or ')' or '\\') sb.Append('\\');
            // Outside Latin-1 there is no literal-string encoding under /WinAnsiEncoding; drop
            // rather than corrupt the stream.
            sb.Append(c > 255 ? '?' : c);
        }
        return sb.Append(')').ToString();
    }
}
