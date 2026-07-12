using System.Globalization;
using System.Text.RegularExpressions;

namespace PdfStudio.Conversion;

/// <summary>
/// The single source of truth for the "font area" markers an author drops into a document to
/// override the body font from that point on. They are ordinary HTML comments, so Markdig
/// passes them through verbatim (the same passthrough the <c>.page-break</c> div uses) and
/// they never show up in the rendered PDF:
///
/// <list type="bullet">
///   <item><c>&lt;!--pdfstudio:font name="Lora" src="google" cat="serif"--&gt;</c> — starts an area.</item>
///   <item><c>&lt;!--pdfstudio:font name="Lora" src="google" cat="serif" size="11"--&gt;</c> — starts
///   an area that also overrides the body text size (points) within it.</item>
///   <item><c>&lt;!--pdfstudio:font end--&gt;</c> — ends the current area.</item>
/// </list>
///
/// <para><c>src</c> is <c>google</c> (a curated/bundled or CDN web font) or <c>system</c> (a
/// locally-installed font, referenced by name). <c>cat</c> is <c>sans</c>/<c>serif</c>/<c>mono</c>
/// and drives the fallback chain. <c>size</c> is optional — omitted, the area keeps the
/// document's base font size. <see cref="FontAreaProcessor"/> turns the markers into
/// <c>&lt;div class="font-area"&gt;</c> wrappers; <see cref="Gui.Views.FontAreaElementGenerator"/>
/// paints them as clickable chips in the editor.</para>
/// </summary>
public static partial class FontMarkers
{
    /// <summary>Matches either a start marker (groups <c>name</c>/<c>src</c>/<c>cat</c>, plus an
    /// optional <c>size</c>) or an end marker (group <c>end</c>). Anchored to the literal comment
    /// syntax, so an escaped marker inside a code fence (which Markdig renders as
    /// <c>&amp;lt;!--…</c>) never matches.</summary>
    public static readonly Regex Marker = BuildMarker();

    [GeneratedRegex(
        """<!--pdfstudio:font(?:\s+(?<end>end)|\s+name="(?<name>[^"]*)"\s+src="(?<src>[^"]*)"\s+cat="(?<cat>[^"]*)"(?:\s+size="(?<size>[^"]*)")?)\s*-->""",
        RegexOptions.CultureInvariant)]
    private static partial Regex BuildMarker();

    /// <summary>The literal end-of-area marker.</summary>
    public const string End = "<!--pdfstudio:font end-->";

    /// <summary>Builds a start marker for a chosen font. <paramref name="source"/> is
    /// <c>google</c> or <c>system</c>; <paramref name="category"/> is <c>sans</c>/<c>serif</c>/<c>mono</c>;
    /// <paramref name="sizePt"/> is an optional body-text size override, in points.</summary>
    public static string Start(string name, string source, string category, double? sizePt = null)
    {
        string sizeAttr = sizePt is { } pt
            ? $" size=\"{pt.ToString(CultureInfo.InvariantCulture)}\""
            : "";
        return $"<!--pdfstudio:font name=\"{Sanitize(name)}\" src=\"{source}\" cat=\"{category}\"{sizeAttr}-->";
    }

    /// <summary>The CSS <c>font-family</c> stack a marker resolves to (family + category
    /// fallbacks + emoji), shared with the style editor so stacks stay consistent.</summary>
    public static string ToCssStack(string name, string category) =>
        DocumentStyle.FontStack(name, category);

    // Font family names never contain quotes or the comment terminator; strip them defensively
    // so a pasted name can't break out of the marker syntax.
    private static string Sanitize(string s) =>
        s.Replace("\"", "").Replace("-->", "").Trim();
}
