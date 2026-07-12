using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using PdfStudio.Commands;
using PDFStudioTests.TestSupport;

namespace PDFStudioTests.Commands;

public class RemoveCommandTests
{
    [Fact]
    public void DropsSpecifiedPages_KeepsRestInOrder()
    {
        using var dir = new TempDirectory();
        var input = PdfFixtures.CreateTaggedPdf(dir.File("in.pdf"), pageCount: 3);
        var output = dir.File("out.pdf");
        using var console = new ConsoleCapture();

        int code = RemoveCommand.RunAsync([input, "--pages", "2", "-o", output, "-y"]);

        Assert.Equal(0, code);
        using var doc = PdfReader.Open(output, PdfDocumentOpenMode.Import);
        Assert.Equal(2, doc.PageCount);
        Assert.Equal(0, PdfFixtures.TaggedIndexOf(doc.Pages[0]));
        Assert.Equal(2, PdfFixtures.TaggedIndexOf(doc.Pages[1]));
    }

    [Fact]
    public void RemovingEveryPage_FailsAndWritesNothing()
    {
        using var dir = new TempDirectory();
        var input = PdfFixtures.CreateTaggedPdf(dir.File("in.pdf"), pageCount: 3);
        var output = dir.File("out.pdf");
        using var console = new ConsoleCapture();

        int code = RemoveCommand.RunAsync([input, "--pages", "1-3", "-o", output, "-y"]);

        Assert.Equal(1, code);
        Assert.False(File.Exists(output));
        Assert.Contains("would remove every page", console.Output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void DefaultOutput_UsesTrimmedSuffix()
    {
        using var dir = new TempDirectory();
        var input = PdfFixtures.CreateTaggedPdf(dir.File("in.pdf"), pageCount: 3);
        using var console = new ConsoleCapture();

        int code = RemoveCommand.RunAsync([input, "--pages", "1", "-y"]);

        Assert.Equal(0, code);
        Assert.True(File.Exists(dir.File("in (trimmed).pdf")));
    }
}
