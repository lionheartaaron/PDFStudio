namespace PdfStudio.Conversion;

/// <summary>
/// The end-to-end Markdown → styled PDF pipeline (read → parse frontmatter → HTML →
/// themed template → headless-Chromium render), factored out so both the CLI
/// <c>convert</c> command and the desktop UI drive the exact same rendering. Nothing here
/// writes to the console.
/// </summary>
public static class MarkdownPdfPipeline
{
    /// <summary>The fully-prepared render inputs for a document: the themed HTML, the
    /// resolved title, the Chromium page/header/footer options — all derived from the
    /// document's (possibly default) YAML frontmatter — and the form fields it places.</summary>
    public sealed record PreparedDocument(
        string Html, string Title, PdfRenderOptions RenderOptions, IReadOnlyList<AuthoredField> Fields);

    /// <summary>
    /// Parses frontmatter, converts the body to HTML, resolves the title (frontmatter first,
    /// then the first H1, then <paramref name="fallbackTitle"/>) and builds the themed HTML
    /// plus the header/footer/page render options.
    /// </summary>
    /// <param name="styleOverride">When set (non-blank), overrides the document's own
    /// <c>style:</c> frontmatter — used by the CLI's <c>--style</c> flag.</param>
    public static PreparedDocument Prepare(string markdown, string fallbackTitle, string? styleOverride = null)
    {
        var (fm, body) = FrontmatterService.Parse(markdown);

        var htmlBody = MarkdownConverter.ToHtmlWithoutFirstH1(body);
        // Expand any font-area markers into styled wrappers and collect the fonts they use, so
        // those fonts are embedded/linked alongside the style's own fonts.
        var fontAreas = FontAreaProcessor.Apply(htmlBody);
        htmlBody = fontAreas.Html;
        // Expand any field markers into sized boxes. They become real AcroForm fields after the
        // render, once the browser has told us where each box actually landed.
        var form = FormFieldProcessor.Apply(htmlBody);
        htmlBody = form.Html;
        var title = !string.IsNullOrWhiteSpace(fm.Title)
            ? fm.Title!.Trim()
            : MarkdownConverter.ExtractTitle(body, fallbackTitle);

        var style = StyleService.Resolve(
            !string.IsNullOrWhiteSpace(styleOverride) ? styleOverride : fm.Style);
        var generated = DateTimeOffset.Now;
        var html = HtmlTemplate.Build(htmlBody, title, style, fontAreas.Fonts);
        var renderOptions = FrontmatterService.ToRenderOptions(fm, title, generated, style);
        return new PreparedDocument(html, title, renderOptions, form.Fields);
    }

    /// <summary>Turns raw Markdown text into the full themed HTML document (frontmatter honoured).</summary>
    public static string BuildHtml(string markdown, string fallbackTitle, out string title)
    {
        var doc = Prepare(markdown, fallbackTitle);
        title = doc.Title;
        return doc.Html;
    }

    /// <summary>
    /// Renders Markdown text to a PDF entirely in memory — no temp file. Ensures Chromium
    /// first, then turns any authored field markers into real AcroForm fields.
    /// </summary>
    /// <param name="createSignatureField">When true, a signature marker becomes an empty
    /// <c>/Sig</c> field for someone to sign later. Pass false when the caller is about to sign
    /// this document itself — the signer creates its own field.</param>
    public static async Task<(byte[] Pdf, FormInjection Form)> RenderBytesAsync(
        string markdown, string fallbackTitle,
        IProgress<int>? downloadProgress = null, bool createSignatureField = true)
    {
        var doc = Prepare(markdown, fallbackTitle);
        await PdfExporter.EnsureBrowserAsync(downloadProgress);
        var pdfBytes = await PdfExporter.ExportDataAsync(doc.Html, doc.RenderOptions);

        // The browser has now laid the boxes out; harvest where they landed.
        var (injected, form) = PdfFormInjector.InjectBytes(pdfBytes, doc.Fields, createSignatureField);
        return (injected, form);
    }

    /// <summary>Renders Markdown text to a PDF at <paramref name="outputPath"/>. Same pipeline as
    /// <see cref="RenderBytesAsync"/>, written to disk for callers that need a real file
    /// (export, CLI convert) rather than bytes to consume in-process.</summary>
    public static async Task<FormInjection> RenderTextAsync(
        string markdown, string outputPath, string fallbackTitle,
        IProgress<int>? downloadProgress = null, bool createSignatureField = true)
    {
        var (pdf, form) = await RenderBytesAsync(markdown, fallbackTitle, downloadProgress, createSignatureField);
        await File.WriteAllBytesAsync(outputPath, pdf);
        return form;
    }

    /// <summary>Renders a Markdown file to a PDF at <paramref name="outputPath"/>.</summary>
    public static Task<FormInjection> RenderFileAsync(
        string markdownPath, string outputPath, IProgress<int>? downloadProgress = null) =>
        RenderTextAsync(
            File.ReadAllText(markdownPath), outputPath,
            Path.GetFileNameWithoutExtension(markdownPath), downloadProgress);
}
