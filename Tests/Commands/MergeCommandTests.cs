using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using PdfStudio.Commands;
using PdfStudio.Pdf;
using PDFStudioTests.TestSupport;

namespace PDFStudioTests.Commands;

public class MergeCommandTests
{
    private static string CreateSizedPdf(string path, int pageCount, double height)
    {
        using var doc = new PdfDocument();
        for (int i = 0; i < pageCount; i++)
        {
            var page = doc.AddPage();
            page.Width = PdfSharp.Drawing.XUnit.FromPoint(400);
            page.Height = PdfSharp.Drawing.XUnit.FromPoint(height);
        }
        doc.Save(path);
        return path;
    }

    [Fact]
    public async Task FileMode_CombinesFilesInTheGivenOrder()
    {
        using var dir = new TempDirectory();
        var a = CreateSizedPdf(dir.File("a.pdf"), pageCount: 2, height: 300);
        var b = CreateSizedPdf(dir.File("b.pdf"), pageCount: 3, height: 350);
        var output = dir.File("out.pdf");
        using var console = new ConsoleCapture();

        int code = await MergeCommand.RunAsync([b, a, "-o", output, "-y"]);

        Assert.Equal(0, code);
        using var doc = PdfReader.Open(output, PdfDocumentOpenMode.Import);
        Assert.Equal(5, doc.PageCount);
        for (int i = 0; i < 3; i++) Assert.Equal(350, doc.Pages[i].Height.Point);
        for (int i = 3; i < 5; i++) Assert.Equal(300, doc.Pages[i].Height.Point);
    }

    [Fact]
    public async Task FileMode_StripsMetadata()
    {
        using var dir = new TempDirectory();
        var a = dir.File("a.pdf");
        using (var doc = new PdfDocument())
        {
            doc.AddPage();
            doc.Info.Title = "Secret Title";
            doc.Info.Author = "Someone";
            doc.Save(a);
        }
        var output = dir.File("out.pdf");
        using var console = new ConsoleCapture();

        int code = await MergeCommand.RunAsync([a, "-o", output, "-y"]);

        Assert.Equal(0, code);
        using var doc2 = PdfReader.Open(output, PdfDocumentOpenMode.Import);
        var meta = PdfMetadataService.Read(doc2);
        Assert.Equal("", meta.Title);
        Assert.Equal("", meta.Author);
    }

    [Fact]
    public async Task FolderMode_NonInteractive_UsesAlphabeticalOrder()
    {
        using var dir = new TempDirectory();
        var folder = dir.File("pdfs");
        Directory.CreateDirectory(folder);
        CreateSizedPdf(Path.Combine(folder, "1-first.pdf"), pageCount: 1, height: 300);
        CreateSizedPdf(Path.Combine(folder, "2-second.pdf"), pageCount: 2, height: 350);
        using var console = new ConsoleCapture();

        int code = await MergeCommand.RunAsync([folder, "-y"]);

        Assert.Equal(0, code);
        var output = Path.Combine(folder, "merged.pdf");
        using var doc = PdfReader.Open(output, PdfDocumentOpenMode.Import);
        Assert.Equal(3, doc.PageCount);
        Assert.Equal(300, doc.Pages[0].Height.Point);
        Assert.Equal(350, doc.Pages[1].Height.Point);
    }

    [Fact]
    public async Task FolderMode_NoPdfFiles_Throws()
    {
        using var dir = new TempDirectory();
        var empty = dir.File("empty");
        Directory.CreateDirectory(empty);
        using var console = new ConsoleCapture();

        await Assert.ThrowsAsync<InvalidOperationException>(() => MergeCommand.RunAsync([empty, "-y"]));
    }

    [Fact]
    public async Task FileMode_MissingFile_ReturnsOne()
    {
        using var dir = new TempDirectory();
        var a = CreateSizedPdf(dir.File("a.pdf"), pageCount: 1, height: 300);
        using var console = new ConsoleCapture();

        int code = await MergeCommand.RunAsync([a, dir.File("missing.pdf"), "-y"]);

        Assert.Equal(1, code);
    }
}
