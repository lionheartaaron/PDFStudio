using PdfSharp.Pdf.IO;
using PdfStudio.Commands;
using PdfStudio.Conversion;
using PDFStudioTests.TestSupport;

namespace PDFStudioTests.Commands;

public class ConvertCommandTests
{
    [Fact]
    public async Task MissingInputFile_ReturnsOne_WithoutNeedingChromium()
    {
        // ConvertCommand checks File.Exists(mdPath) before ever touching PuppeteerSharp, so this
        // is safe to run even where Chromium isn't installed and there's no network to fetch it.
        using var dir = new TempDirectory();
        using var console = new ConsoleCapture();

        int code = await ConvertCommand.RunAsync([dir.File("nope.md"), "-o", dir.File("out.pdf")]);

        Assert.Equal(1, code);
    }

    [Fact]
    public async Task ConvertsMarkdownToPdf()
    {
        if (!PdfExporter.IsBrowserInstalled())
        {
            Assert.Skip("Chromium is not installed locally and this test suite does not download " +
                        "it (large, one-time, network-dependent) — run `pdfstudio convert` once to fetch it.");
        }

        using var dir = new TempDirectory();
        var input = PdfFixtures.CreateMarkdown(dir.File("doc.md"), title: "Convert Test");
        var output = dir.File("doc.pdf");
        using var console = new ConsoleCapture();

        int code = await ConvertCommand.RunAsync([input, "-o", output]);

        Assert.Equal(0, code);
        using var doc = PdfReader.Open(output, PdfDocumentOpenMode.Import);
        Assert.True(doc.PageCount >= 1);
    }
}
