using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using PdfStudio.Commands;
using PDFStudioTests.TestSupport;

namespace PDFStudioTests.Commands;

public class SplitCommandTests
{
    [Fact]
    public void OnePerPage_WritesOneFilePerPageInOrder()
    {
        using var dir = new TempDirectory();
        var input = PdfFixtures.CreateTaggedPdf(dir.File("in.pdf"), pageCount: 3);
        using var console = new ConsoleCapture();

        int code = SplitCommand.RunAsync([input, "-y"]);

        Assert.Equal(0, code);
        var outDir = dir.File("in_split");
        Assert.True(Directory.Exists(outDir));
        var files = Directory.GetFiles(outDir, "*.pdf").OrderBy(f => f, StringComparer.Ordinal).ToArray();
        Assert.Equal(3, files.Length);
        for (int i = 0; i < files.Length; i++)
        {
            using var doc = PdfReader.Open(files[i], PdfDocumentOpenMode.Import);
            Assert.Equal(1, doc.PageCount);
            Assert.Equal(i, PdfFixtures.TaggedIndexOf(doc.Pages[0]));
        }
    }

    [Fact]
    public void Every_ChunksPagesIntoGroups()
    {
        using var dir = new TempDirectory();
        var input = PdfFixtures.CreateTaggedPdf(dir.File("in.pdf"), pageCount: 5);
        var outDir = dir.File("chunks");
        using var console = new ConsoleCapture();

        int code = SplitCommand.RunAsync([input, "-y", "--every", "2", "-o", outDir]);

        Assert.Equal(0, code);
        var files = Directory.GetFiles(outDir, "*.pdf").OrderBy(f => f, StringComparer.Ordinal).ToArray();
        Assert.Equal(3, files.Length);

        using (var doc = PdfReader.Open(files[0], PdfDocumentOpenMode.Import))
        {
            Assert.Equal(2, doc.PageCount);
            Assert.Equal(0, PdfFixtures.TaggedIndexOf(doc.Pages[0]));
            Assert.Equal(1, PdfFixtures.TaggedIndexOf(doc.Pages[1]));
        }
        using (var doc = PdfReader.Open(files[2], PdfDocumentOpenMode.Import))
        {
            Assert.Equal(1, doc.PageCount);
            Assert.Equal(4, PdfFixtures.TaggedIndexOf(doc.Pages[0]));
        }
    }

    [Fact]
    public void Ranges_WritesOneFilePerRange()
    {
        using var dir = new TempDirectory();
        var input = PdfFixtures.CreateTaggedPdf(dir.File("in.pdf"), pageCount: 6);
        var outDir = dir.File("ranges");
        using var console = new ConsoleCapture();

        int code = SplitCommand.RunAsync([input, "-y", "--ranges", "1-2,3-4,5-6", "-o", outDir]);

        Assert.Equal(0, code);
        var files = Directory.GetFiles(outDir, "*.pdf").OrderBy(f => f, StringComparer.Ordinal).ToArray();
        Assert.Equal(3, files.Length);
        using var doc = PdfReader.Open(files[1], PdfDocumentOpenMode.Import);
        Assert.Equal(2, doc.PageCount);
        Assert.Equal(2, PdfFixtures.TaggedIndexOf(doc.Pages[0]));
        Assert.Equal(3, PdfFixtures.TaggedIndexOf(doc.Pages[1]));
    }

    [Fact]
    public void MissingInputFile_ReturnsNonZero()
    {
        using var dir = new TempDirectory();
        using var console = new ConsoleCapture();

        int code = SplitCommand.RunAsync([dir.File("nope.pdf"), "-y"]);

        Assert.Equal(1, code);
    }
}
