using PuppeteerSharp.Media;

namespace PdfStudio.Conversion;

/// <summary>
/// The concrete, Chromium-ready print settings for a single render: the header/footer
/// HTML (with tokens already substituted), the paper format, and the page margins.
/// Produced from a <see cref="DocumentFrontmatter"/> by
/// <see cref="FrontmatterService.ToRenderOptions"/> and consumed by
/// <see cref="PdfExporter.ExportAsync(string, string, PdfRenderOptions)"/>.
/// </summary>
/// <param name="SuppressOnFirstPage">When true, the header and footer are omitted from the
/// first page only (achieved by rendering that page a second time without them and swapping
/// it in). Chromium has no native per-page header/footer control.</param>
public sealed record PdfRenderOptions(
    bool DisplayHeaderFooter,
    string HeaderHtml,
    string FooterHtml,
    PaperFormat Format,
    MarginOptions Margins,
    bool SuppressOnFirstPage = false);
