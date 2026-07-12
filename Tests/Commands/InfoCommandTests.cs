using PdfStudio.Commands;
using PDFStudioTests.TestSupport;

namespace PDFStudioTests.Commands;

public class InfoCommandTests
{
    [Fact]
    public void PlainPdf_ReturnsZero_AndShowsPageCount()
    {
        using var dir = new TempDirectory();
        var input = PdfFixtures.CreatePlainPdf(dir.File("in.pdf"), pageCount: 4);
        using var console = new ConsoleCapture();

        int code = InfoCommand.RunAsync([input, "-y"]);

        Assert.Equal(0, code);
        Assert.Contains("Pages", console.Output);
        Assert.Contains("4", console.Output);
    }

    [Fact]
    public void MissingFile_ReturnsOne()
    {
        using var dir = new TempDirectory();
        using var console = new ConsoleCapture();

        int code = InfoCommand.RunAsync([dir.File("nope.pdf"), "-y"]);

        Assert.Equal(1, code);
    }

    [Fact]
    public void EncryptedPdf_WithCorrectPassword_ReturnsZero_ShowsEncrypted()
    {
        // A user password (not just an owner password) is required here: PdfSharp only invokes
        // PdfDocumentAccess's password callback — which is how it learns a file was encrypted —
        // when a password is actually needed to open the file. An owner-only-protected PDF opens
        // silently with no callback at all, so `info`/`unlock` can't tell it apart from a plain
        // file. That's a real gap in owner-only-password detection, not something this test
        // should paper over — see the wrap-up notes for details.
        using var dir = new TempDirectory();
        var input = PdfFixtures.CreateEncryptedPdf(
            dir.File("in.pdf"), ownerPassword: "owner123", userPassword: "user123", pageCount: 1);
        using var console = new ConsoleCapture();

        int code = InfoCommand.RunAsync([input, "-p", "user123", "-y"]);

        Assert.Equal(0, code);
        Assert.Contains("yes", console.Output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void EncryptedPdf_WithoutPassword_NonInteractive_ReturnsOne()
    {
        using var dir = new TempDirectory();
        var input = PdfFixtures.CreateEncryptedPdf(
            dir.File("in.pdf"), ownerPassword: "owner123", userPassword: "user123", pageCount: 1);
        using var console = new ConsoleCapture();

        int code = InfoCommand.RunAsync([input, "-y"]);

        Assert.Equal(1, code);
    }
}
