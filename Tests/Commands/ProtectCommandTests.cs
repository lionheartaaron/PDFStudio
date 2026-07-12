using PdfSharp.Pdf.IO;
using PdfStudio.Commands;
using PDFStudioTests.TestSupport;

namespace PDFStudioTests.Commands;

public class ProtectCommandTests
{
    [Fact]
    public void EncryptsWithOwnerPassword_AndAppliesDeniedPermissions()
    {
        using var dir = new TempDirectory();
        var input = PdfFixtures.CreatePlainPdf(dir.File("in.pdf"), pageCount: 2);
        var output = dir.File("out.pdf");
        using var console = new ConsoleCapture();

        int code = ProtectCommand.RunAsync(
            [input, "--owner", "owner123", "--no-print", "--no-copy", "-o", output, "-y"]);

        Assert.Equal(0, code);
        using var doc = PdfOpen.WithPassword(output, "owner123");
        Assert.Equal(2, doc.PageCount);
        Assert.False(doc.SecuritySettings.PermitPrint);
        Assert.False(doc.SecuritySettings.PermitExtractContent);
    }

    [Fact]
    public void EncryptsWithUserPassword_RequiredToOpen()
    {
        using var dir = new TempDirectory();
        var input = PdfFixtures.CreatePlainPdf(dir.File("in.pdf"), pageCount: 1);
        var output = dir.File("out.pdf");
        using var console = new ConsoleCapture();

        int code = ProtectCommand.RunAsync(
            [input, "--owner", "owner123", "--user", "user123", "-o", output, "-y"]);

        Assert.Equal(0, code);
        using var doc = PdfOpen.WithPassword(output, "user123");
        Assert.Equal(1, doc.PageCount);
    }

    [Fact]
    public void Aes256Option_Succeeds()
    {
        using var dir = new TempDirectory();
        var input = PdfFixtures.CreatePlainPdf(dir.File("in.pdf"), pageCount: 1);
        var output = dir.File("out.pdf");
        using var console = new ConsoleCapture();

        int code = ProtectCommand.RunAsync([input, "--owner", "owner123", "--aes256", "-o", output, "-y"]);

        Assert.Equal(0, code);
        using var doc = PdfOpen.WithPassword(output, "owner123");
        Assert.Equal(1, doc.PageCount);
    }

    [Fact]
    public void NoPasswordProvided_NonInteractive_ReturnsOne()
    {
        using var dir = new TempDirectory();
        var input = PdfFixtures.CreatePlainPdf(dir.File("in.pdf"), pageCount: 1);
        using var console = new ConsoleCapture();

        int code = ProtectCommand.RunAsync([input, "-y"]);

        Assert.Equal(1, code);
        Assert.Contains("Provide --owner", console.Output);
    }
}
