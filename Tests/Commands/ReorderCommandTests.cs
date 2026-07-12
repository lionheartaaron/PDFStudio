using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using PdfStudio.Commands;
using PDFStudioTests.TestSupport;

namespace PDFStudioTests.Commands;

public class ReorderCommandTests
{
    [Fact]
    public void RewritesPagesInGivenOrder()
    {
        using var dir = new TempDirectory();
        var input = PdfFixtures.CreateTaggedPdf(dir.File("in.pdf"), pageCount: 3);
        var output = dir.File("out.pdf");
        using var console = new ConsoleCapture();

        int code = ReorderCommand.RunAsync([input, "--order", "3,1,2", "-o", output, "-y"]);

        Assert.Equal(0, code);
        using var doc = PdfReader.Open(output, PdfDocumentOpenMode.Import);
        Assert.Equal(3, doc.PageCount);
        Assert.Equal(2, PdfFixtures.TaggedIndexOf(doc.Pages[0]));
        Assert.Equal(0, PdfFixtures.TaggedIndexOf(doc.Pages[1]));
        Assert.Equal(1, PdfFixtures.TaggedIndexOf(doc.Pages[2]));
    }

    [Fact]
    public void PartialOrder_IsRejected()
    {
        using var dir = new TempDirectory();
        var input = PdfFixtures.CreateTaggedPdf(dir.File("in.pdf"), pageCount: 3);
        using var console = new ConsoleCapture();

        int code = ReorderCommand.RunAsync([input, "--order", "1,2", "-y"]);

        Assert.Equal(1, code);
        Assert.Contains("must list all 3 pages exactly once", console.Output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void DuplicatePageInOrder_IsRejected()
    {
        using var dir = new TempDirectory();
        var input = PdfFixtures.CreateTaggedPdf(dir.File("in.pdf"), pageCount: 3);
        using var console = new ConsoleCapture();

        int code = ReorderCommand.RunAsync([input, "--order", "1,1,2", "-y"]);

        Assert.Equal(1, code);
    }
}
