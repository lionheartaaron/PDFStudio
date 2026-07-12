using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using PuppeteerSharp.Media;
using YamlDotNet.Core;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace PdfStudio.Conversion;

/// <summary>
/// Reads and writes a Markdown document's leading YAML frontmatter (the <c>---</c> block),
/// and turns a <see cref="DocumentFrontmatter"/> into the concrete
/// <see cref="PdfRenderOptions"/> the renderer needs. All YAML handling is confined here.
/// </summary>
public static partial class FrontmatterService
{
    private static readonly ISerializer Serializer = new SerializerBuilder()
        .WithNamingConvention(CamelCaseNamingConvention.Instance)
        .ConfigureDefaultValuesHandling(
            DefaultValuesHandling.OmitNull | DefaultValuesHandling.OmitEmptyCollections)
        .Build();

    private static readonly IDeserializer Deserializer = new DeserializerBuilder()
        .WithNamingConvention(CamelCaseNamingConvention.Instance)
        .IgnoreUnmatchedProperties()
        .Build();

    // A leading YAML frontmatter block: '---' on the first line, a body of YAML, then a
    // closing '---' or '...' on its own line. Tolerates \r\n, trailing spaces on the fences,
    // and a document that is nothing but the block. (Any UTF-8 BOM is stripped beforehand.)
    [GeneratedRegex(@"\A---[ \t]*\r?\n(?<yaml>.*?)\r?\n(?:---|\.\.\.)[ \t]*(?:\r?\n(?<body>.*))?\z",
        RegexOptions.Singleline)]
    private static partial Regex FrontmatterBlock();

    /// <summary>
    /// Splits a document into its parsed frontmatter and the remaining Markdown body.
    /// A document with no (or malformed) frontmatter yields default options and the
    /// original text unchanged, so nothing is ever lost.
    /// </summary>
    public static (DocumentFrontmatter Frontmatter, string Body) Parse(string? markdown)
    {
        if (string.IsNullOrEmpty(markdown)) return (new DocumentFrontmatter(), markdown ?? "");

        var m = FrontmatterBlock().Match(markdown);
        if (!m.Success) return (new DocumentFrontmatter(), markdown);

        string body = m.Groups["body"].Success ? m.Groups["body"].Value : "";
        try
        {
            var fm = Deserializer.Deserialize<DocumentFrontmatter>(m.Groups["yaml"].Value)
                     ?? new DocumentFrontmatter();
            return (fm, body);
        }
        catch (YamlException)
        {
            // Malformed YAML: keep the whole document as body (Markdig's frontmatter
            // extension still hides the block from the render) rather than discard the text.
            return (new DocumentFrontmatter(), markdown);
        }
    }

    /// <summary>The Markdown body with any leading frontmatter block removed.</summary>
    public static string StripFrontmatter(string? markdown) => Parse(markdown).Body;

    /// <summary>
    /// Returns <paramref name="markdown"/> with its leading frontmatter block replaced by a
    /// freshly-serialized one (or a block prepended when none existed). The body is untouched.
    /// If <paramref name="frontmatter"/> serializes to nothing (all defaults), any existing
    /// block is removed.
    /// </summary>
    public static string Write(string? markdown, DocumentFrontmatter frontmatter)
    {
        string body = StripFrontmatter(markdown);
        string yaml = Serializer.Serialize(frontmatter).TrimEnd('\r', '\n');

        // An "empty" document (no configured fields) serializes to "{}" — treat as no block.
        if (string.IsNullOrWhiteSpace(yaml) || yaml == "{}")
            return body;

        string block = $"---\n{yaml}\n---\n";
        string trimmedBody = body.TrimStart('\r', '\n');
        return trimmedBody.Length == 0 ? block : $"{block}\n{trimmedBody}";
    }

    // ── Render options ───────────────────────────────────────────────────────────

    /// <summary>
    /// Builds the Chromium-ready header/footer HTML, paper format and margins for a render.
    /// </summary>
    /// <param name="frontmatter">The document's (possibly default) configuration.</param>
    /// <param name="resolvedTitle">The title the document resolved to (frontmatter or first H1).</param>
    /// <param name="generated">Timestamp used for the <c>{date}</c> token.</param>
    /// <param name="style">The resolved document style, so the running header/footer share the
    /// document's body font and accent colour.</param>
    public static PdfRenderOptions ToRenderOptions(
        DocumentFrontmatter frontmatter, string resolvedTitle, DateTimeOffset generated, DocumentStyle style)
    {
        var header = frontmatter.EffectiveHeader;
        var footer = frontmatter.EffectiveFooter;
        var page = frontmatter.EffectivePage;
        var margins = ParseMargin(page.Margin);

        string author = frontmatter.Author ?? "";
        string date = generated.ToString("d MMMM yyyy");
        // 12-hour clock with an AM/PM designator, e.g. "3:45 PM". Invariant culture so the
        // designator is always present (some cultures render "tt" as an empty string).
        string time = generated.ToString("h:mm tt", CultureInfo.InvariantCulture);

        // Chromium renders the header/footer templates in an isolated context that ignores the
        // page's styles and CDN fonts. So embed the style's body font (when bundled) directly in
        // the band via a data-URI @font-face; non-bundled bodies fall back to the stack's generics.
        string bandFontFace = BuildBandFontFace(style);

        bool show = header.HasContent || footer.HasContent;
        string headerHtml = header.HasContent
            ? BuildBand(header, resolvedTitle, author, date, time, margins, emphasizeLeft: true, style, bandFontFace)
            : EmptyBand;
        string footerHtml = footer.HasContent
            ? BuildBand(footer, resolvedTitle, author, date, time, margins, emphasizeLeft: false, style, bandFontFace)
            : EmptyBand;

        // Suppress the header/footer on the first page only when there's something to show
        // and the document opted out of first-page header/footer.
        bool suppressOnFirstPage = show && !frontmatter.EffectiveHeaderFooterOnFirstPage;

        return new PdfRenderOptions(
            show, headerHtml, footerHtml, ToPaperFormat(page.Size), margins, suppressOnFirstPage);
    }

    // Puppeteer requires a non-null template when DisplayHeaderFooter is on; an empty div
    // renders nothing in the reserved margin space (used to hide one band while showing the other).
    private const string EmptyBand = "<div></div>";

    private static string BuildBand(
        HeaderFooter band, string title, string author, string date, string time,
        MarginOptions margins, bool emphasizeLeft, DocumentStyle style, string fontFace)
    {
        string left = Substitute(band.Left, title, author, date, time);
        string center = Substitute(band.Center, title, author, date, time);
        string right = Substitute(band.Right, title, author, date, time);

        // Emphasise the left cell of the header with the style's accent colour (preserving the
        // original accent-title look, which was Default Blue's own accent).
        string leftStyle = emphasizeLeft ? $"font-weight:600;color:{style.Accent};letter-spacing:.03em;" : "";

        return $"""
            {fontFace}<div style="font-family:{style.FontBody};font-size:8pt;color:{style.TextMuted};width:100%;
                        padding:0 {margins.Right} 0 {margins.Left};display:flex;align-items:center;">
              <span style="flex:1;text-align:left;{leftStyle}">{left}</span>
              <span style="flex:1;text-align:center;">{center}</span>
              <span style="flex:1;text-align:right;">{right}</span>
            </div>
            """;
    }

    // The <style> block that makes the style's body font available inside Chromium's isolated
    // header/footer context: an @font-face with a base64 data URI for a bundled body font (so no
    // network is needed), or empty when the body font is a CDN/system font that the band's
    // font-family stack already falls back to.
    private static string BuildBandFontFace(DocumentStyle style)
    {
        var bodyFont = style.Fonts.FirstOrDefault(f =>
            string.Equals(f.Family, style.BodyFontName, StringComparison.OrdinalIgnoreCase));
        if (bodyFont is null) return "";
        string faceCss = FontAssets.BuildFontCss([bodyFont]).FontFaceCss;
        return faceCss.Length == 0 ? "" : $"<style>{faceCss}</style>";
    }

    // Encode the literal cell text first (so user text can't inject markup), then expand
    // tokens: {page}/{pages} become Chromium's special counter spans; the rest become
    // encoded text. '{' and '}' pass through HtmlEncode untouched, so the order is safe.
    private static string Substitute(string? cell, string title, string author, string date, string time)
    {
        string s = WebUtility.HtmlEncode(cell ?? "");
        return s
            .Replace("{page}", "<span class=\"pageNumber\"></span>")
            .Replace("{pages}", "<span class=\"totalPages\"></span>")
            .Replace("{title}", WebUtility.HtmlEncode(title))
            .Replace("{author}", WebUtility.HtmlEncode(author))
            .Replace("{date}", WebUtility.HtmlEncode(date))
            .Replace("{time}", WebUtility.HtmlEncode(time));
    }

    private static PaperFormat ToPaperFormat(string? size) => (size?.Trim().ToUpperInvariant()) switch
    {
        "LETTER" => PaperFormat.Letter,
        "LEGAL" => PaperFormat.Legal,
        "A3" => PaperFormat.A3,
        "A5" => PaperFormat.A5,
        _ => PaperFormat.A4,
    };

    // CSS-style shorthand: 1 value (all), 2 (vertical horizontal), 3 (top horizontal bottom),
    // 4 (top right bottom left). Falls back to the original 18mm/20mm on anything unexpected.
    private static MarginOptions ParseMargin(string? margin)
    {
        var p = (margin ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return p.Length switch
        {
            1 => new MarginOptions { Top = p[0], Right = p[0], Bottom = p[0], Left = p[0] },
            2 => new MarginOptions { Top = p[0], Right = p[1], Bottom = p[0], Left = p[1] },
            3 => new MarginOptions { Top = p[0], Right = p[1], Bottom = p[2], Left = p[1] },
            4 => new MarginOptions { Top = p[0], Right = p[1], Bottom = p[2], Left = p[3] },
            _ => new MarginOptions { Top = "18mm", Right = "20mm", Bottom = "18mm", Left = "20mm" },
        };
    }
}
