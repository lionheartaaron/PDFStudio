using PdfStudio.Commands;
using PdfStudio.Pdf.Signing;
using PDFStudioTests.TestSupport;

namespace PDFStudioTests.Commands;

public class CertCommandTests
{
    [Fact]
    public void New_CreatesPfxAndCompanionCer()
    {
        using var dir = new TempDirectory();
        var pfx = dir.File("signer.pfx");
        using var console = new ConsoleCapture();

        int code = CertCommand.RunAsync(["new", "--name", "Test Signer", "--password", "pw123", "-o", pfx, "-y"]);

        Assert.Equal(0, code);
        Assert.True(File.Exists(pfx));
        Assert.True(File.Exists(Path.ChangeExtension(pfx, ".cer")));

        var cert = CertificateService.LoadPfx(pfx, "pw123");
        Assert.Equal("Test Signer", CertificateService.CommonNameOf(cert));
        Assert.True(cert.HasPrivateKey);
    }

    [Fact]
    public void New_MissingName_NonInteractive_ReturnsOne()
    {
        using var console = new ConsoleCapture();

        int code = CertCommand.RunAsync(["new", "--password", "pw123", "-y"]);

        Assert.Equal(1, code);
    }

    [Fact]
    public void New_MissingPassword_NonInteractive_ReturnsOne()
    {
        using var console = new ConsoleCapture();

        int code = CertCommand.RunAsync(["new", "--name", "Test Signer", "-y"]);

        Assert.Equal(1, code);
    }

    [Fact]
    public void Info_DescribesExistingCertificate()
    {
        using var dir = new TempDirectory();
        var (_, pfx) = PdfFixtures.CreateCertificate(dir.Path, name: "Info Test Signer", password: "cert-pw");
        using var console = new ConsoleCapture();

        int code = CertCommand.RunAsync(["info", pfx, "--password", "cert-pw", "-y"]);

        Assert.Equal(0, code);
        Assert.Contains("Info Test Signer", console.Output);
    }

    [Fact]
    public void Export_WritesPublicCertificate()
    {
        using var dir = new TempDirectory();
        var (_, pfx) = PdfFixtures.CreateCertificate(dir.Path, password: "cert-pw");
        var cer = dir.File("public.cer");
        using var console = new ConsoleCapture();

        int code = CertCommand.RunAsync(["export", pfx, "--password", "cert-pw", "-o", cer, "-y"]);

        Assert.Equal(0, code);
        Assert.True(File.Exists(cer));
    }

    [Fact]
    public void UnknownSubcommand_ReturnsOne()
    {
        using var console = new ConsoleCapture();

        int code = CertCommand.RunAsync(["bogus", "-y"]);

        Assert.Equal(1, code);
    }
}
