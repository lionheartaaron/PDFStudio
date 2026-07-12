using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using PdfStudio.Commands;
using PdfStudio.Pdf;
using PDFStudioTests.TestSupport;

namespace PDFStudioTests.Commands;

public class MetadataCommandTests
{
    [Fact]
    public void ViewMode_NoEdits_ReturnsZero_AndWritesNoOutput()
    {
        using var dir = new TempDirectory();
        var input = PdfFixtures.CreatePlainPdf(dir.File("in.pdf"), pageCount: 1);
        using var console = new ConsoleCapture();

        int code = MetadataCommand.RunAsync([input, "-y"]);

        Assert.Equal(0, code);
        Assert.False(File.Exists(dir.File("in (edited).pdf")));
    }

    [Fact]
    public void SetsStandardFields()
    {
        using var dir = new TempDirectory();
        var input = PdfFixtures.CreatePlainPdf(dir.File("in.pdf"), pageCount: 1);
        var output = dir.File("out.pdf");
        using var console = new ConsoleCapture();

        int code = MetadataCommand.RunAsync(
            [input, "--title", "My Title", "--author", "Aaron", "--subject", "Testing",
             "-o", output, "-y"]);

        Assert.Equal(0, code);
        using var doc = PdfReader.Open(output, PdfDocumentOpenMode.Import);
        var meta = PdfMetadataService.Read(doc);
        Assert.Equal("My Title", meta.Title);
        Assert.Equal("Aaron", meta.Author);
        Assert.Equal("Testing", meta.Subject);
    }

    [Fact]
    public void ClearAll_BlanksStandardFields()
    {
        using var dir = new TempDirectory();
        var withTitle = dir.File("titled.pdf");
        using var console = new ConsoleCapture();

        Assert.Equal(0, MetadataCommand.RunAsync(
            [PdfFixtures.CreatePlainPdf(dir.File("in.pdf"), pageCount: 1), "--title", "Keep Me", "-o", withTitle, "-y"]));

        var output = dir.File("cleared.pdf");
        int code = MetadataCommand.RunAsync([withTitle, "--clear", "-o", output, "-y"]);

        Assert.Equal(0, code);
        using var doc = PdfReader.Open(output, PdfDocumentOpenMode.Import);
        var meta = PdfMetadataService.Read(doc);
        Assert.Equal("", meta.Title);
    }

    [Fact]
    public void SetAndRemoveCustomKey_RoundTrips()
    {
        using var dir = new TempDirectory();
        var input = PdfFixtures.CreatePlainPdf(dir.File("in.pdf"), pageCount: 1);
        var withCustom = dir.File("with-custom.pdf");
        using var console = new ConsoleCapture();

        Assert.Equal(0, MetadataCommand.RunAsync([input, "--set", "Department=Engineering", "-o", withCustom, "-y"]));

        using (var doc = PdfReader.Open(withCustom, PdfDocumentOpenMode.Import))
        {
            var custom = PdfMetadataService.CustomKeys(doc);
            Assert.Contains(custom, kv => kv.Key == "/Department" && kv.Value == "Engineering");
        }

        var removed = dir.File("removed.pdf");
        int code = MetadataCommand.RunAsync([withCustom, "--remove", "Department", "-o", removed, "-y"]);

        Assert.Equal(0, code);
        using var doc2 = PdfReader.Open(removed, PdfDocumentOpenMode.Import);
        Assert.DoesNotContain(PdfMetadataService.CustomKeys(doc2), kv => kv.Key == "/Department");
    }

    [Fact]
    public void InvalidCreatedDate_Throws()
    {
        using var dir = new TempDirectory();
        var input = PdfFixtures.CreatePlainPdf(dir.File("in.pdf"), pageCount: 1);
        using var console = new ConsoleCapture();

        Assert.Throws<FormatException>(() =>
            MetadataCommand.RunAsync([input, "--created", "not-a-date", "-y"]));
    }
}
