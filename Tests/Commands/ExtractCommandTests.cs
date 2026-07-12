using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using PdfStudio.Commands;
using PDFStudioTests.TestSupport;

namespace PDFStudioTests.Commands;

public class ExtractCommandTests
{
    [Fact]
    public void WritesSelectedPagesInSpecifiedOrder()
    {
        using var dir = new TempDirectory();
        var input = PdfFixtures.CreateTaggedPdf(dir.File("in.pdf"), pageCount: 3);
        var output = dir.File("out.pdf");
        using var console = new ConsoleCapture();

        int code = ExtractCommand.RunAsync([input, "--pages", "3,1", "-o", output, "-y"]);

        Assert.Equal(0, code);
        using var doc = PdfReader.Open(output, PdfDocumentOpenMode.Import);
        Assert.Equal(2, doc.PageCount);
        Assert.Equal(2, PdfFixtures.TaggedIndexOf(doc.Pages[0]));
        Assert.Equal(0, PdfFixtures.TaggedIndexOf(doc.Pages[1]));
    }

    [Fact]
    public void BarePositionalIsAcceptedAsPageSpec()
    {
        using var dir = new TempDirectory();
        var input = PdfFixtures.CreateTaggedPdf(dir.File("in.pdf"), pageCount: 3);
        var output = dir.File("out.pdf");
        using var console = new ConsoleCapture();

        int code = ExtractCommand.RunAsync([input, "2-3", "-o", output, "-y"]);

        Assert.Equal(0, code);
        using var doc = PdfReader.Open(output, PdfDocumentOpenMode.Import);
        Assert.Equal(2, doc.PageCount);
    }

    [Fact]
    public void DefaultOutput_UsesExtractSuffix()
    {
        using var dir = new TempDirectory();
        var input = PdfFixtures.CreateTaggedPdf(dir.File("in.pdf"), pageCount: 2);
        using var console = new ConsoleCapture();

        int code = ExtractCommand.RunAsync([input, "--pages", "1", "-y"]);

        Assert.Equal(0, code);
        Assert.True(File.Exists(dir.File("in (extract).pdf")));
    }

    [Fact]
    public void OutOfRangePageSpec_Throws()
    {
        using var dir = new TempDirectory();
        var input = PdfFixtures.CreateTaggedPdf(dir.File("in.pdf"), pageCount: 2);
        using var console = new ConsoleCapture();

        Assert.Throws<FormatException>(() =>
            ExtractCommand.RunAsync([input, "--pages", "9", "-y"]));
    }
}
