using PdfSharp.Pdf.IO;
using PdfStudio.Commands;
using PDFStudioTests.TestSupport;

namespace PDFStudioTests.Commands;

public class UnlockCommandTests
{
    [Fact]
    public void RemovesEncryption_WithCorrectPassword()
    {
        using var dir = new TempDirectory();
        var input = PdfFixtures.CreateEncryptedPdf(dir.File("in.pdf"), ownerPassword: "owner123", pageCount: 2);
        var output = dir.File("out.pdf");
        using var console = new ConsoleCapture();

        int code = UnlockCommand.RunAsync([input, "-p", "owner123", "-o", output, "-y"]);

        Assert.Equal(0, code);
        using var doc = PdfReader.Open(output, PdfDocumentOpenMode.Import);
        Assert.Equal(2, doc.PageCount);
    }

    [Fact]
    public void NotEncrypted_IsNoOp_ReturnsZero()
    {
        using var dir = new TempDirectory();
        var input = PdfFixtures.CreatePlainPdf(dir.File("in.pdf"), pageCount: 1);
        using var console = new ConsoleCapture();

        int code = UnlockCommand.RunAsync([input, "-y"]);

        Assert.Equal(0, code);
        Assert.Contains("not password-protected", console.Output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void WrongPassword_NonInteractive_ReturnsOne()
    {
        using var dir = new TempDirectory();
        var input = PdfFixtures.CreateEncryptedPdf(
            dir.File("in.pdf"), ownerPassword: "owner123", userPassword: "user123", pageCount: 1);
        using var console = new ConsoleCapture();

        int code = UnlockCommand.RunAsync([input, "-p", "wrong", "-y"]);

        Assert.Equal(1, code);
    }
}
