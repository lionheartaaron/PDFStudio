using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace PdfStudio.Conversion;

internal static class MarkdownConverter
{
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        // Recognise (and skip from the render) a leading YAML frontmatter block, so a
        // document's `---` config block never shows up as a thematic break + text even if
        // raw markdown reaches the converter. Frontmatter *values* are read separately by
        // FrontmatterService; the pipeline is normally fed the already-stripped body.
        .UseYamlFrontMatter()
        .UseAdvancedExtensions()
        // Emoji shortcodes only (:tada: → 🎉). Text smileys are disabled because the
        // `:|` smiley collides with pipe-table alignment rows (`|:---:|`), which would
        // otherwise silently turn an aligned table into a raw paragraph.
        .UseEmojiAndSmiley(enableSmileys: false)
        .Build();

    /// <summary>Converts markdown text to an HTML body fragment.</summary>
    public static string ToHtml(string markdown) =>
        Markdown.ToHtml(markdown, Pipeline);

    /// <summary>
    /// Converts markdown to HTML, removing the first H1 block so it isn't
    /// duplicated when the template already renders it as the cover title.
    /// </summary>
    public static string ToHtmlWithoutFirstH1(string markdown)
    {
        var doc = Markdown.Parse(markdown, Pipeline);
        var firstH1 = doc.OfType<HeadingBlock>().FirstOrDefault(h => h.Level == 1);
        if (firstH1 is not null)
            doc.Remove(firstH1);
        using var writer = new System.IO.StringWriter();
        var renderer = new Markdig.Renderers.HtmlRenderer(writer);
        Pipeline.Setup(renderer);
        renderer.Render(doc);
        writer.Flush();
        return writer.ToString();
    }

    /// <summary>
    /// Extracts the first H1 heading text from the markdown document.
    /// Falls back to the provided default if none is found.
    /// </summary>
    public static string ExtractTitle(string markdown, string fallback)
    {
        var doc = Markdown.Parse(markdown, Pipeline);
        foreach (var block in doc)
        {
            if (block is HeadingBlock { Level: 1 } heading)
            {
                var inline = heading.Inline?.FirstChild;
                var parts = new List<string>();
                while (inline is not null)
                {
                    if (inline is LiteralInline lit)
                        parts.Add(lit.Content.ToString());
                    else if (inline is CodeInline code)
                        parts.Add(code.Content);
                    inline = inline.NextSibling;
                }
                var title = string.Join("", parts).Trim();
                if (!string.IsNullOrEmpty(title))
                    return title;
            }
        }
        return fallback;
    }
}
