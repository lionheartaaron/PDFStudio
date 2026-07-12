using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using PdfStudio.Commands;
using PDFStudioTests.TestSupport;

namespace PDFStudioTests.Commands;

public class OptimizeCommandTests
{
    [Fact]
    public void Optimize_PreservesPageCount_AndWritesOutput()
    {
        using var dir = new TempDirectory();
        var input = PdfFixtures.CreatePlainPdf(dir.File("in.pdf"), pageCount: 3);
        var output = dir.File("out.pdf");
        using var console = new ConsoleCapture();

        int code = OptimizeCommand.RunAsync([input, "-o", output, "-y"]);

        Assert.Equal(0, code);
        using var doc = PdfReader.Open(output, PdfDocumentOpenMode.Import);
        Assert.Equal(3, doc.PageCount);
    }

    [Fact]
    public void Optimize_InPlace_OverwritesOriginal()
    {
        using var dir = new TempDirectory();
        var input = PdfFixtures.CreatePlainPdf(dir.File("in.pdf"), pageCount: 2);
        using var console = new ConsoleCapture();

        int code = OptimizeCommand.RunAsync([input, "-i", "-y"]);

        Assert.Equal(0, code);
        using var doc = PdfReader.Open(input, PdfDocumentOpenMode.Import);
        Assert.Equal(2, doc.PageCount);
    }

    [Fact]
    public void Optimize_MissingInputFile_ReturnsOne()
    {
        using var dir = new TempDirectory();
        using var console = new ConsoleCapture();

        int code = OptimizeCommand.RunAsync([dir.File("nope.pdf"), "-y"]);

        Assert.Equal(1, code);
        Assert.Contains("File not found", console.Output, StringComparison.OrdinalIgnoreCase);
    }
}
