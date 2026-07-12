using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace PdfStudio.Conversion;

/// <summary>
/// Turns the <see cref="FontMarkers"/> an author dropped into a document into real HTML: each
/// start marker opens a <c>&lt;div class="font-area"&gt;</c> whose inline style overrides the
/// body font from there on, and each end marker (or the next start, or end-of-document) closes
/// it. The wrapper sets <b>both</b> <c>font-family</c> (which reaches inherited text — p/li/td)
/// and the <c>--font-body</c> custom property (which reaches headings, since they use
/// <c>var(--font-body)</c>); code keeps <c>var(--font-mono)</c> and stays monospace.
///
/// <para>An optional <c>size</c> on the marker forces every element inside the area — headings,
/// code, tables, everything — to that exact point size, <c>!important</c>, via a small scoped
/// <c>&lt;style&gt;</c> emitted right after the wrapper opens (plain inheritance can't reach
/// headings or the <c>em</c>-sized code/table rules, since they set their own explicit
/// <c>font-size</c>, so overriding "anything between the tags" needs real descendant selectors,
/// not just a value on the wrapper for inheritance to carry down).</para>
///
/// <para>Only <b>top-level</b> markers (emitted by Markdig on their own line, between block
/// elements) become wrappers — a stray marker hand-edited into the middle of a paragraph is
/// left as an inert HTML comment rather than injecting a mis-nested <c>&lt;div&gt;</c>.</para>
/// </summary>
public static class FontAreaProcessor
{
    /// <summary>The rewritten HTML plus the web fonts its areas reference (for embedding).</summary>
    public sealed record Result(string Html, IReadOnlyList<FontRef> Fonts);

    public static Result Apply(string htmlBody)
    {
        if (string.IsNullOrEmpty(htmlBody)
            || !htmlBody.Contains("<!--pdfstudio:font", StringComparison.Ordinal))
            return new Result(htmlBody, []);

        var sb = new StringBuilder(htmlBody.Length + 64);
        var fonts = new List<FontRef>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int last = 0;
        bool open = false;
        int sizedAreaCount = 0;

        foreach (Match m in FontMarkers.Marker.Matches(htmlBody))
        {
            sb.Append(htmlBody, last, m.Index - last);
            last = m.Index + m.Length;

            // A marker that isn't sitting between block elements (i.e. hand-edited inline) is
            // kept verbatim as an invisible comment — wrapping it would mis-nest the div.
            if (!IsTopLevel(htmlBody, m.Index, m.Length))
            {
                sb.Append(m.Value);
                continue;
            }

            if (m.Groups["end"].Success)
            {
                if (open) { sb.Append("</div>"); open = false; }
                // A stray end with no area open: drop the marker, emit nothing.
                continue;
            }

            if (open) sb.Append("</div>");   // a new area implicitly closes the previous one
            string name = m.Groups["name"].Value;
            string cat = m.Groups["cat"].Value;
            string stack = FontMarkers.ToCssStack(name, cat);

            string idAttr = "";
            string sizeStyleTag = "";
            if (m.Groups["size"].Success
                && double.TryParse(m.Groups["size"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double pt)
                && pt > 0)
            {
                string id = $"pdfstudio-font-area-{++sizedAreaCount}";
                string ptStr = pt.ToString(CultureInfo.InvariantCulture);
                idAttr = $" id=\"{id}\"";
                // The universal descendant selector, not a curated tag list, is what makes this a
                // real "override everything in here" rather than one more size some inner element
                // can out-specify.
                sizeStyleTag = $"<style>#{id}, #{id} * {{ font-size: {ptStr}pt !important; }}</style>";
            }

            sb.Append("<div class=\"font-area\"").Append(idAttr).Append(" style=\"font-family:")
              .Append(stack).Append("; --font-body:").Append(stack).Append(";\">")
              .Append(sizeStyleTag);
            open = true;
            AddFont(fonts, seen, name, m.Groups["src"].Value, cat);
        }

        sb.Append(htmlBody, last, htmlBody.Length - last);
        if (open) sb.Append("</div>");   // unterminated area closes at end of document

        return new Result(sb.ToString(), fonts);
    }

    /// <summary>A marker is a block boundary when the nearest non-whitespace neighbours are the
    /// end of one tag (<c>&gt;</c>) and the start of the next (<c>&lt;</c>) — which is exactly how
    /// Markdig emits a comment that sat on its own line between blocks.</summary>
    private static bool IsTopLevel(string html, int index, int length)
    {
        int i = index - 1;
        while (i >= 0 && char.IsWhiteSpace(html[i])) i--;
        bool okBefore = i < 0 || html[i] == '>';

        int j = index + length;
        while (j < html.Length && char.IsWhiteSpace(html[j])) j++;
        bool okAfter = j >= html.Length || html[j] == '<';

        return okBefore && okAfter;
    }

    // Records the web font an area needs so the template can embed/link it. A system font is
    // referenced by name only (Chromium picks it up from the OS) and needs no FontRef. A google
    // font is embedded when bundled, else fetched from the CDN with a weight axis for bold text.
    private static void AddFont(List<FontRef> fonts, HashSet<string> seen, string name, string src, string cat)
    {
        if (string.Equals(src, "system", StringComparison.OrdinalIgnoreCase)) return;
        if (string.IsNullOrWhiteSpace(name) || !seen.Add(name)) return;

        bool bundled = FontAssets.IsBundled(name);
        string? axis = bundled ? null : "wght@400;700";
        fonts.Add(new FontRef(name, bundled, axis, cat));
    }
}
