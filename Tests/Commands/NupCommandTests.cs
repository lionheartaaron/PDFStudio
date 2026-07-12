using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using PdfStudio.Commands;
using PDFStudioTests.TestSupport;

namespace PDFStudioTests.Commands;

public class NupCommandTests
{
    [Fact]
    public void Per2_HalvesPageCount()
    {
        using var dir = new TempDirectory();
        var input = PdfFixtures.CreatePlainPdf(dir.File("in.pdf"), pageCount: 4);
        var output = dir.File("out.pdf");
        using var console = new ConsoleCapture();

        int code = NupCommand.RunAsync([input, "--per", "2", "-o", output, "-y"]);

        Assert.Equal(0, code);
        using var doc = PdfReader.Open(output, PdfDocumentOpenMode.Import);
        Assert.Equal(2, doc.PageCount);
    }

    [Fact]
    public void Per4_QuartersPageCount_RoundingUp()
    {
        using var dir = new TempDirectory();
        var input = PdfFixtures.CreatePlainPdf(dir.File("in.pdf"), pageCount: 5);
        var output = dir.File("out.pdf");
        using var console = new ConsoleCapture();

        int code = NupCommand.RunAsync([input, "--per", "4", "-o", output, "-y"]);

        Assert.Equal(0, code);
        using var doc = PdfReader.Open(output, PdfDocumentOpenMode.Import);
        Assert.Equal(2, doc.PageCount);
    }

    [Fact]
    public void InvalidPer_IsRejected()
    {
        using var dir = new TempDirectory();
        var input = PdfFixtures.CreatePlainPdf(dir.File("in.pdf"), pageCount: 2);
        using var console = new ConsoleCapture();

        int code = NupCommand.RunAsync([input, "--per", "3", "-y"]);

        Assert.Equal(1, code);
    }

    [Fact]
    public void DefaultOutput_UsesPerUpSuffix()
    {
        using var dir = new TempDirectory();
        var input = PdfFixtures.CreatePlainPdf(dir.File("in.pdf"), pageCount: 2);
        using var console = new ConsoleCapture();

        int code = NupCommand.RunAsync([input, "-y"]);

        Assert.Equal(0, code);
        Assert.True(File.Exists(dir.File("in (2up).pdf")));
    }
}
