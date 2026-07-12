using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using PdfStudio.Commands;
using PDFStudioTests.TestSupport;

namespace PDFStudioTests.Commands;

public class WatermarkCommandTests
{
    [Fact]
    public void TextMode_Default_SucceedsAndAddsContent()
    {
        using var dir = new TempDirectory();
        var input = PdfFixtures.CreatePlainPdf(dir.File("in.pdf"), pageCount: 3);
        var output = dir.File("out.pdf");
        using var console = new ConsoleCapture();

        int code = WatermarkCommand.RunAsync([input, "--text", "DRAFT", "-o", output, "-y"]);

        Assert.Equal(0, code);
        using var doc = PdfReader.Open(output, PdfDocumentOpenMode.Import);
        Assert.Equal(3, doc.PageCount);
        Assert.True(new FileInfo(output).Length > new FileInfo(input).Length);
    }

    [Fact]
    public void TextMode_CustomStyleOptions_Succeeds()
    {
        using var dir = new TempDirectory();
        var input = PdfFixtures.CreatePlainPdf(dir.File("in.pdf"), pageCount: 1);
        var output = dir.File("out.pdf");
        using var console = new ConsoleCapture();

        int code = WatermarkCommand.RunAsync(
            [input, "--text", "CONFIDENTIAL", "--color", "blue", "--opacity", "0.3",
             "--size", "36", "--angle", "0", "-o", output, "-y"]);

        Assert.Equal(0, code);
        Assert.True(File.Exists(output));
    }

    [Fact]
    public void PagesSpec_LimitsToSelectedPages_PageCountUnchanged()
    {
        using var dir = new TempDirectory();
        var input = PdfFixtures.CreatePlainPdf(dir.File("in.pdf"), pageCount: 3);
        var output = dir.File("out.pdf");
        using var console = new ConsoleCapture();

        int code = WatermarkCommand.RunAsync([input, "--text", "DRAFT", "--pages", "2", "-o", output, "-y"]);

        Assert.Equal(0, code);
        using var doc = PdfReader.Open(output, PdfDocumentOpenMode.Import);
        Assert.Equal(3, doc.PageCount);
        Assert.Contains("Pages stamped", console.Output);
    }

    [Fact]
    public void ImageMode_StampsImageOntoPages()
    {
        using var dir = new TempDirectory();
        var input = PdfFixtures.CreatePlainPdf(dir.File("in.pdf"), pageCount: 2);
        var image = PdfFixtures.CreatePng(dir.File("logo.png"));
        var output = dir.File("out.pdf");
        using var console = new ConsoleCapture();

        int code = WatermarkCommand.RunAsync([input, "--image", image, "--position", "topright", "-o", output, "-y"]);

        Assert.Equal(0, code);
        using var doc = PdfReader.Open(output, PdfDocumentOpenMode.Import);
        Assert.Equal(2, doc.PageCount);
        Assert.True(new FileInfo(output).Length > new FileInfo(input).Length);
    }

    [Fact]
    public void ImageMode_MissingImageFile_ReturnsOne()
    {
        using var dir = new TempDirectory();
        var input = PdfFixtures.CreatePlainPdf(dir.File("in.pdf"), pageCount: 1);
        using var console = new ConsoleCapture();

        int code = WatermarkCommand.RunAsync([input, "--image", dir.File("missing.png"), "-y"]);

        Assert.Equal(1, code);
    }
}
