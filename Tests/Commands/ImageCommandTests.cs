using PdfSharp.Pdf.IO;
using PdfStudio.Commands;
using PDFStudioTests.TestSupport;

namespace PDFStudioTests.Commands;

public class ImageCommandTests
{
    [Fact]
    public async Task SingleImage_ConvertsToOnePagePdf()
    {
        using var dir = new TempDirectory();
        var image = PdfFixtures.CreatePng(dir.File("photo.png"));
        var output = dir.File("out.pdf");
        using var console = new ConsoleCapture();

        int code = await ImageCommand.RunAsync([image, "-o", output]);

        Assert.Equal(0, code);
        using var doc = PdfReader.Open(output, PdfDocumentOpenMode.Import);
        Assert.Equal(1, doc.PageCount);
    }

    [Fact]
    public async Task MultipleImages_OnePagePerImage()
    {
        using var dir = new TempDirectory();
        var img1 = PdfFixtures.CreatePng(dir.File("one.png"), r: 200, g: 0, b: 0);
        var img2 = PdfFixtures.CreatePng(dir.File("two.png"), r: 0, g: 200, b: 0);
        var output = dir.File("out.pdf");
        using var console = new ConsoleCapture();

        int code = await ImageCommand.RunAsync([img1, img2, "-o", output]);

        Assert.Equal(0, code);
        using var doc = PdfReader.Open(output, PdfDocumentOpenMode.Import);
        Assert.Equal(2, doc.PageCount);
    }

    [Fact]
    public async Task FolderOfImages_ConvertsAll()
    {
        using var dir = new TempDirectory();
        var folder = dir.File("images");
        Directory.CreateDirectory(folder);
        PdfFixtures.CreatePng(Path.Combine(folder, "a.png"));
        PdfFixtures.CreatePng(Path.Combine(folder, "b.png"));
        var output = dir.File("out.pdf");
        using var console = new ConsoleCapture();

        int code = await ImageCommand.RunAsync([folder, "-o", output]);

        Assert.Equal(0, code);
        using var doc = PdfReader.Open(output, PdfDocumentOpenMode.Import);
        Assert.Equal(2, doc.PageCount);
    }

    [Fact]
    public async Task UnsupportedExtension_ReturnsOne()
    {
        using var dir = new TempDirectory();
        var notAnImage = dir.File("notes.txt");
        File.WriteAllText(notAnImage, "hello");
        using var console = new ConsoleCapture();

        int code = await ImageCommand.RunAsync([notAnImage, "-o", dir.File("out.pdf")]);

        Assert.Equal(1, code);
    }

    [Fact]
    public async Task MissingFile_ReturnsOne()
    {
        using var dir = new TempDirectory();
        using var console = new ConsoleCapture();

        int code = await ImageCommand.RunAsync([dir.File("nope.png"), "-o", dir.File("out.pdf")]);

        Assert.Equal(1, code);
    }

    [Fact]
    public async Task PageSizeOption_LetterPortrait_AppliesExpectedDimensions()
    {
        using var dir = new TempDirectory();
        var image = PdfFixtures.CreatePng(dir.File("photo.png"));
        var output = dir.File("out.pdf");
        using var console = new ConsoleCapture();

        int code = await ImageCommand.RunAsync([image, "--page", "letter", "--portrait", "-o", output]);

        Assert.Equal(0, code);
        using var doc = PdfReader.Open(output, PdfDocumentOpenMode.Import);
        Assert.True(Math.Abs(doc.Pages[0].Width.Point - 612) < 1);
        Assert.True(Math.Abs(doc.Pages[0].Height.Point - 792) < 1);
    }
}
