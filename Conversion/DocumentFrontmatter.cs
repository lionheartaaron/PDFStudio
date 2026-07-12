using YamlDotNet.Serialization;

namespace PdfStudio.Conversion;

/// <summary>
/// The document configuration carried in a Markdown file's leading YAML frontmatter
/// (the <c>---</c> fenced block). It is the single source of truth for the PDF title,
/// document metadata, and the running header/footer and page setup used when the
/// document is rendered.
///
/// Scalar and complex sections are all <em>nullable</em> and default to <c>null</c>:
/// an absent value means "not configured — use the built-in default". Each Author modal
/// mutates only its own section, and the serializer omits nulls, so a document's
/// frontmatter block only ever contains what the author actually set.
///
/// The built-in defaults (<see cref="DefaultHeader"/>, <see cref="DefaultFooter"/>,
/// <see cref="DefaultPage"/>) reproduce the app's original hardcoded look, so a document
/// with no frontmatter renders exactly as it did before this feature existed.
/// </summary>
public sealed class DocumentFrontmatter
{
    /// <summary>The named visual <see cref="DocumentStyle"/> this document renders with
    /// (fonts + colors). Null ⇒ "Default Blue". Resolved by <see cref="StyleService"/>.</summary>
    public string? Style { get; set; }

    // ── Metadata (maps 1:1 to the PDF /Info dictionary) ──────────────────────────
    public string? Title { get; set; }
    public string? Author { get; set; }
    public string? Subject { get; set; }
    /// <summary>Comma-separated keywords; maps directly to the PDF Keywords field.</summary>
    public string? Keywords { get; set; }
    public string? Creator { get; set; }

    /// <summary>Non-standard /Info keys (e.g. <c>Department: Finance</c>). Null/empty when unused.</summary>
    public Dictionary<string, string>? Custom { get; set; }

    // ── Header / footer / page (null ⇒ use the built-in default) ─────────────────
    public HeaderFooter? Header { get; set; }
    public HeaderFooter? Footer { get; set; }
    public PageSetup? Page { get; set; }

    /// <summary>Whether the running header and footer appear on the first (cover) page.
    /// Null ⇒ default (shown everywhere). Set to <c>false</c> to suppress them on the first
    /// page only — useful when the first page is a title/cover page.</summary>
    public bool? HeaderFooterOnFirstPage { get; set; }

    // ── Effective values (what the renderer actually uses) ───────────────────────
    [YamlIgnore] public HeaderFooter EffectiveHeader => Header ?? DefaultHeader();
    [YamlIgnore] public HeaderFooter EffectiveFooter => Footer ?? DefaultFooter();
    [YamlIgnore] public PageSetup EffectivePage => Page ?? DefaultPage();
    [YamlIgnore] public bool EffectiveHeaderFooterOnFirstPage => HeaderFooterOnFirstPage ?? true;

    /// <summary>The default header: the document title on the left, other cells blank.</summary>
    public static HeaderFooter DefaultHeader() => new()
    {
        Show = true, Left = "{title}", Center = "", Right = "",
    };

    /// <summary>The default footer: "Page {page} of {pages}" on the right, other cells blank.</summary>
    public static HeaderFooter DefaultFooter() => new()
    {
        Show = true, Left = "", Center = "", Right = "Page {page} of {pages}",
    };

    /// <summary>The default page setup: A4 with the app's original 18mm/20mm margins.</summary>
    public static PageSetup DefaultPage() => new() { Size = "A4", Margin = "18mm 20mm" };
}

/// <summary>One running header or footer, split into three aligned cells.</summary>
public sealed class HeaderFooter
{
    /// <summary>When false the band is suppressed entirely.</summary>
    public bool Show { get; set; } = true;
    public string Left { get; set; } = "";
    public string Center { get; set; } = "";
    public string Right { get; set; } = "";

    /// <summary>True when the band is shown and at least one cell has content.</summary>
    [YamlIgnore] public bool HasContent =>
        Show && !(string.IsNullOrEmpty(Left) && string.IsNullOrEmpty(Center) && string.IsNullOrEmpty(Right));
}

/// <summary>Paper size and margins for the rendered PDF.</summary>
public sealed class PageSetup
{
    /// <summary>A4 | Letter | Legal | A3 | A5 (case-insensitive).</summary>
    public string Size { get; set; } = "A4";

    /// <summary>CSS-style margin shorthand: one value (all), two (vertical horizontal),
    /// or four (top right bottom left). Units are honoured (e.g. <c>18mm 20mm</c>).</summary>
    public string Margin { get; set; } = "18mm 20mm";
}
