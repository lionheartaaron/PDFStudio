using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using PdfStudio.Commands;
using PDFStudioTests.TestSupport;

namespace PDFStudioTests.Commands;

public class RotateCommandTests
{
    [Fact]
    public void NoPagesSpec_RotatesEveryPage()
    {
        using var dir = new TempDirectory();
        var input = PdfFixtures.CreatePlainPdf(dir.File("in.pdf"), pageCount: 3);
        var output = dir.File("out.pdf");
        using var console = new ConsoleCapture();

        int code = RotateCommand.RunAsync([input, "90", "-o", output, "-y"]);

        Assert.Equal(0, code);
        using var doc = PdfReader.Open(output, PdfDocumentOpenMode.Import);
        Assert.All(Enumerable.Range(0, doc.PageCount), i => Assert.Equal(90, doc.Pages[i].Rotate));
    }

    [Fact]
    public void PagesSpec_RotatesOnlySelectedPages()
    {
        using var dir = new TempDirectory();
        var input = PdfFixtures.CreatePlainPdf(dir.File("in.pdf"), pageCount: 3);
        var output = dir.File("out.pdf");
        using var console = new ConsoleCapture();

        int code = RotateCommand.RunAsync([input, "180", "--pages", "2", "-o", output, "-y"]);

        Assert.Equal(0, code);
        using var doc = PdfReader.Open(output, PdfDocumentOpenMode.Import);
        Assert.Equal(0, doc.Pages[0].Rotate);
        Assert.Equal(180, doc.Pages[1].Rotate);
        Assert.Equal(0, doc.Pages[2].Rotate);
    }

    [Fact]
    public void NegativeDegrees_Normalizes()
    {
        using var dir = new TempDirectory();
        var input = PdfFixtures.CreatePlainPdf(dir.File("in.pdf"), pageCount: 1);
        var output = dir.File("out.pdf");
        using var console = new ConsoleCapture();

        int code = RotateCommand.RunAsync([input, "-90", "-o", output, "-y"]);

        Assert.Equal(0, code);
        using var doc = PdfReader.Open(output, PdfDocumentOpenMode.Import);
        Assert.Equal(270, doc.Pages[0].Rotate);
    }

    [Fact]
    public void NonMultipleOf90_IsRejected()
    {
        using var dir = new TempDirectory();
        var input = PdfFixtures.CreatePlainPdf(dir.File("in.pdf"), pageCount: 1);
        using var console = new ConsoleCapture();

        int code = RotateCommand.RunAsync([input, "45", "-y"]);

        Assert.Equal(1, code);
    }

    [Fact]
    public void NonNumericDegrees_Throws()
    {
        using var dir = new TempDirectory();
        var input = PdfFixtures.CreatePlainPdf(dir.File("in.pdf"), pageCount: 1);
        using var console = new ConsoleCapture();

        Assert.Throws<FormatException>(() => RotateCommand.RunAsync([input, "sideways", "-y"]));
    }

    [Fact]
    public void MissingDegrees_NonInteractive_ReturnsOne()
    {
        using var dir = new TempDirectory();
        var input = PdfFixtures.CreatePlainPdf(dir.File("in.pdf"), pageCount: 1);
        using var console = new ConsoleCapture();

        int code = RotateCommand.RunAsync([input, "-y"]);

        Assert.Equal(1, code);
    }
}
