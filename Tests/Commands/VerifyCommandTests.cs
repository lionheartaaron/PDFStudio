using PdfStudio.Commands;
using PDFStudioTests.TestSupport;

namespace PDFStudioTests.Commands;

public class VerifyCommandTests
{
    [Fact]
    public void UnsignedPdf_ReturnsZero_SaysNotSigned()
    {
        using var dir = new TempDirectory();
        var input = PdfFixtures.CreatePlainPdf(dir.File("in.pdf"), pageCount: 1);
        using var console = new ConsoleCapture();

        int code = VerifyCommand.RunAsync([input, "-y"]);

        Assert.Equal(0, code);
        Assert.Contains("not digitally signed", console.Output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task IntactSignedPdf_ReturnsZero()
    {
        using var dir = new TempDirectory();
        var input = PdfFixtures.CreatePlainPdf(dir.File("in.pdf"), pageCount: 1);
        var (_, pfx) = PdfFixtures.CreateCertificate(dir.Path, password: "cert-pw");
        var signed = dir.File("signed.pdf");

        using (var signConsole = new ConsoleCapture())
            Assert.Equal(0, await SignCommand.RunAsync(
                [input, "--cert", pfx, "--cert-password", "cert-pw", "-o", signed, "-y"]));

        using var console = new ConsoleCapture();
        int code = VerifyCommand.RunAsync([signed, "-y"]);

        Assert.Equal(0, code);
        Assert.Contains("intact", console.Output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task TamperedSignedPdf_ReturnsOne()
    {
        using var dir = new TempDirectory();
        var input = PdfFixtures.CreatePlainPdf(dir.File("in.pdf"), pageCount: 1);
        var (_, pfx) = PdfFixtures.CreateCertificate(dir.Path, password: "cert-pw");
        var signed = dir.File("signed.pdf");

        using (var signConsole = new ConsoleCapture())
            Assert.Equal(0, await SignCommand.RunAsync(
                [input, "--cert", pfx, "--cert-password", "cert-pw", "-o", signed, "-y"]));

        var bytes = await File.ReadAllBytesAsync(signed, TestContext.Current.CancellationToken);
        bytes[bytes.Length / 2] ^= 0xFF;
        await File.WriteAllBytesAsync(signed, bytes, TestContext.Current.CancellationToken);

        using var console = new ConsoleCapture();
        int code = VerifyCommand.RunAsync([signed, "-y"]);

        Assert.Equal(1, code);
    }

    [Fact]
    public void MissingInputFile_ReturnsOne()
    {
        using var dir = new TempDirectory();
        using var console = new ConsoleCapture();

        int code = VerifyCommand.RunAsync([dir.File("nope.pdf"), "-y"]);

        Assert.Equal(1, code);
    }
}
