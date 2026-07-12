using PdfStudio.Commands;
using PdfStudio.Pdf.Signing;
using PDFStudioTests.TestSupport;

namespace PDFStudioTests.Commands;

public class SignCommandTests
{
    [Fact]
    public async Task SignsNewField_ProducesAnIntactSelfSignedSignature()
    {
        using var dir = new TempDirectory();
        var input = PdfFixtures.CreatePlainPdf(dir.File("in.pdf"), pageCount: 1);
        var (_, pfx) = PdfFixtures.CreateCertificate(dir.Path, name: "Aaron Signer", password: "cert-pw");
        var output = dir.File("signed.pdf");
        using var console = new ConsoleCapture();

        int code = await SignCommand.RunAsync(
            [input, "--cert", pfx, "--cert-password", "cert-pw", "--reason", "Testing", "-o", output, "-y"]);

        Assert.Equal(0, code);
        var sigs = PdfSignatureInspector.Read(output);
        Assert.Single(sigs);
        Assert.True(sigs[0].Intact);
        Assert.True(sigs[0].SelfSigned);
        Assert.Equal("Aaron Signer", sigs[0].SignerName);
    }

    [Fact]
    public async Task SignsExistingSignatureField_Incrementally()
    {
        using var dir = new TempDirectory();
        var input = PdfFixtures.CreateFormPdf(dir.File("form.pdf"), includeSignatureField: true);
        var (_, pfx) = PdfFixtures.CreateCertificate(dir.Path, password: "cert-pw");
        var output = dir.File("signed.pdf");
        using var console = new ConsoleCapture();

        int code = await SignCommand.RunAsync(
            [input, "--cert", pfx, "--cert-password", "cert-pw", "-o", output, "-y"]);

        Assert.Equal(0, code);
        var sigs = PdfSignatureInspector.Read(output);
        Assert.Single(sigs);
        Assert.Equal("Signature1", sigs[0].FieldName);
        Assert.True(sigs[0].Intact);
        Assert.True(sigs[0].CoversWholeDocument);
    }

    [Fact]
    public async Task InvisibleSignature_IsStillCryptographicallyIntact()
    {
        using var dir = new TempDirectory();
        var input = PdfFixtures.CreatePlainPdf(dir.File("in.pdf"), pageCount: 1);
        var (_, pfx) = PdfFixtures.CreateCertificate(dir.Path, password: "cert-pw");
        var output = dir.File("signed.pdf");
        using var console = new ConsoleCapture();

        int code = await SignCommand.RunAsync(
            [input, "--cert", pfx, "--cert-password", "cert-pw", "--invisible", "-o", output, "-y"]);

        Assert.Equal(0, code);
        var sigs = PdfSignatureInspector.Read(output);
        Assert.True(sigs[0].Intact);
    }

    [Fact]
    public async Task ListIds_ReturnsZero_WithoutRequiringAnInputFile()
    {
        using var console = new ConsoleCapture();

        int code = await SignCommand.RunAsync(["--list-ids"]);

        Assert.Equal(0, code);
    }

    [Fact]
    public async Task NoCertOrId_NonInteractive_ReturnsOne()
    {
        using var dir = new TempDirectory();
        var input = PdfFixtures.CreatePlainPdf(dir.File("in.pdf"), pageCount: 1);
        using var console = new ConsoleCapture();

        int code = await SignCommand.RunAsync([input, "-y"]);

        Assert.Equal(1, code);
    }

    [Fact]
    public async Task UnknownFieldName_ReturnsOne()
    {
        using var dir = new TempDirectory();
        var input = PdfFixtures.CreatePlainPdf(dir.File("in.pdf"), pageCount: 1);
        var (_, pfx) = PdfFixtures.CreateCertificate(dir.Path, password: "cert-pw");
        using var console = new ConsoleCapture();

        int code = await SignCommand.RunAsync(
            [input, "--field", "NoSuchField", "--cert", pfx, "--cert-password", "cert-pw", "-y"]);

        Assert.Equal(1, code);
    }
}
