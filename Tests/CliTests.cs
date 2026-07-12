using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using PdfStudio.App;
using PDFStudioTests.TestSupport;

namespace PDFStudioTests;

/// <summary>
/// Tests for the top-level dispatcher: command aliases, unknown-command handling, the
/// drag-and-drop "smart routing" for bare paths, and — importantly — that exceptions a
/// Command lets propagate (see e.g. ExtractCommandTests) are actually caught and turned
/// into a clean exit code here, since every real invocation goes through Cli, not through
/// a Command class directly.
/// </summary>
public class CliTests
{
    [Theory]
    [InlineData("gui")]
    [InlineData("app")]
    [InlineData("desktop")]
    [InlineData("open")]
    [InlineData("view")]
    [InlineData("GUI")]
    [InlineData("Open")]
    public void IsGuiCommand_RecognizesGuiCommandNames_CaseInsensitively(string name) =>
        Assert.True(Cli.IsGuiCommand([name]));

    [Fact]
    public void IsGuiCommand_FalseForCliCommandsAndEmptyArgs()
    {
        Assert.False(Cli.IsGuiCommand(["info"]));
        Assert.False(Cli.IsGuiCommand([]));
    }

    [Theory]
    [InlineData("-h")]
    [InlineData("--help")]
    [InlineData("/?")]
    public void WantsHelp_RecognizesHelpTokens(string token) =>
        Assert.True(Cli.WantsHelp([token]));

    [Fact]
    public async Task Help_PrintsUsageAndReturnsZero()
    {
        using var console = new ConsoleCapture();

        int code = await Cli.RunAsync(["--help"]);

        Assert.Equal(0, code);
        Assert.Contains("Usage", console.Output);
    }

    [Fact]
    public async Task Version_PrintsVersionAndReturnsZero()
    {
        using var console = new ConsoleCapture();

        int code = await Cli.RunAsync(["--version"]);

        Assert.Equal(0, code);
        Assert.Contains(Cli.Version, console.Output);
    }

    [Fact]
    public async Task UnknownCommand_ReturnsOne_AndSaysSo()
    {
        using var console = new ConsoleCapture();

        int code = await Cli.RunAsync(["bogosort"]);

        Assert.Equal(1, code);
        Assert.Contains("Unknown command", console.Output);
    }

    [Theory]
    [InlineData("rm")]
    [InlineData("delete")]
    public async Task RemoveAliases_RouteToRemoveCommand(string alias)
    {
        using var dir = new TempDirectory();
        var input = PdfFixtures.CreateTaggedPdf(dir.File("in.pdf"), pageCount: 3);
        var output = dir.File("out.pdf");
        using var console = new ConsoleCapture();

        int code = await Cli.RunAsync([alias, input, "--pages", "2", "-o", output, "-y"]);

        Assert.Equal(0, code);
        using var doc = PdfReader.Open(output, PdfDocumentOpenMode.Import);
        Assert.Equal(2, doc.PageCount);
    }

    [Fact]
    public async Task PickAlias_RoutesToExtractCommand()
    {
        using var dir = new TempDirectory();
        var input = PdfFixtures.CreateTaggedPdf(dir.File("in.pdf"), pageCount: 3);
        var output = dir.File("out.pdf");
        using var console = new ConsoleCapture();

        int code = await Cli.RunAsync(["pick", input, "--pages", "1,3", "-o", output, "-y"]);

        Assert.Equal(0, code);
        using var doc = PdfReader.Open(output, PdfDocumentOpenMode.Import);
        Assert.Equal(2, doc.PageCount);
    }

    [Fact]
    public async Task StampAlias_RoutesToWatermarkCommand()
    {
        using var dir = new TempDirectory();
        var input = PdfFixtures.CreatePlainPdf(dir.File("in.pdf"), pageCount: 1);
        var output = dir.File("out.pdf");
        using var console = new ConsoleCapture();

        int code = await Cli.RunAsync(["stamp", input, "--text", "DRAFT", "-o", output, "-y"]);

        Assert.Equal(0, code);
        Assert.True(File.Exists(output));
    }

    [Fact]
    public async Task CompressAlias_RoutesToOptimizeCommand()
    {
        using var dir = new TempDirectory();
        var input = PdfFixtures.CreatePlainPdf(dir.File("in.pdf"), pageCount: 2);
        var output = dir.File("out.pdf");
        using var console = new ConsoleCapture();

        int code = await Cli.RunAsync(["compress", input, "-o", output, "-y"]);

        Assert.Equal(0, code);
        using var doc = PdfReader.Open(output, PdfDocumentOpenMode.Import);
        Assert.Equal(2, doc.PageCount);
    }

    [Fact]
    public async Task DecryptAlias_RoutesToUnlockCommand()
    {
        using var dir = new TempDirectory();
        var input = PdfFixtures.CreateEncryptedPdf(dir.File("in.pdf"), ownerPassword: "owner123", pageCount: 1);
        var output = dir.File("out.pdf");
        using var console = new ConsoleCapture();

        int code = await Cli.RunAsync(["decrypt", input, "-p", "owner123", "-o", output, "-y"]);

        Assert.Equal(0, code);
        using var doc = PdfReader.Open(output, PdfDocumentOpenMode.Import);
        Assert.Equal(1, doc.PageCount);
    }

    [Fact]
    public async Task IAlias_RoutesToInfoCommand()
    {
        using var dir = new TempDirectory();
        var input = PdfFixtures.CreatePlainPdf(dir.File("in.pdf"), pageCount: 2);
        using var console = new ConsoleCapture();

        int code = await Cli.RunAsync(["i", input, "-y"]);

        Assert.Equal(0, code);
        Assert.Contains("Pages", console.Output);
    }

    [Fact]
    public async Task FormatException_FromInnerCommand_IsCaughtAndReturnsOne()
    {
        // ExtractCommandTests asserts this same bad-page-spec input throws FormatException when
        // ExtractCommand.RunAsync is called directly. Every real invocation goes through Cli
        // instead, so the important behavior to verify here is that Cli's top-level catch
        // converts it into a clean exit code and message rather than an unhandled exception.
        using var dir = new TempDirectory();
        var input = PdfFixtures.CreateTaggedPdf(dir.File("in.pdf"), pageCount: 2);
        using var console = new ConsoleCapture();

        int code = await Cli.RunAsync(["extract", input, "--pages", "9", "-y"]);

        Assert.Equal(1, code);
        Assert.Contains("out of range", console.Output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task BareFolderPath_RoutesToMerge()
    {
        using var dir = new TempDirectory();
        var folder = dir.File("pdfs");
        Directory.CreateDirectory(folder);
        PdfFixtures.CreatePlainPdf(Path.Combine(folder, "a.pdf"), pageCount: 1);
        PdfFixtures.CreatePlainPdf(Path.Combine(folder, "b.pdf"), pageCount: 2);
        using var console = new ConsoleCapture();

        int code = await Cli.RunAsync([folder, "-y"]);

        Assert.Equal(0, code);
        using var doc = PdfReader.Open(Path.Combine(folder, "merged.pdf"), PdfDocumentOpenMode.Import);
        Assert.Equal(3, doc.PageCount);
    }

    [Fact]
    public async Task BareMultiplePdfPaths_RouteToMerge()
    {
        using var dir = new TempDirectory();
        var a = PdfFixtures.CreatePlainPdf(dir.File("a.pdf"), pageCount: 1);
        var b = PdfFixtures.CreatePlainPdf(dir.File("b.pdf"), pageCount: 2);
        var output = dir.File("out.pdf");
        using var console = new ConsoleCapture();

        int code = await Cli.RunAsync([a, b, "-o", output, "-y"]);

        Assert.Equal(0, code);
        using var doc = PdfReader.Open(output, PdfDocumentOpenMode.Import);
        Assert.Equal(3, doc.PageCount);
    }

    [Fact]
    public async Task BareImagesOnly_RouteToImageConversion()
    {
        using var dir = new TempDirectory();
        var img1 = PdfFixtures.CreatePng(dir.File("one.png"));
        var img2 = PdfFixtures.CreatePng(dir.File("two.png"));
        var output = dir.File("out.pdf");
        using var console = new ConsoleCapture();

        int code = await Cli.RunAsync([img1, img2, "-o", output]);

        Assert.Equal(0, code);
        using var doc = PdfReader.Open(output, PdfDocumentOpenMode.Import);
        Assert.Equal(2, doc.PageCount);
    }

    [Fact]
    public async Task BareImageAndPdfMixed_RouteToMerge()
    {
        using var dir = new TempDirectory();
        var pdf = PdfFixtures.CreatePlainPdf(dir.File("a.pdf"), pageCount: 1);
        var img = PdfFixtures.CreatePng(dir.File("cover.png"));
        var output = dir.File("out.pdf");
        using var console = new ConsoleCapture();

        int code = await Cli.RunAsync([img, pdf, "-o", output, "-y"]);

        Assert.Equal(0, code);
        using var doc = PdfReader.Open(output, PdfDocumentOpenMode.Import);
        Assert.Equal(2, doc.PageCount); // one image page + one original page
    }

    [Fact]
    public async Task BareSinglePdfWithNoOtherArgs_FallsBackToInteractiveMenu_FailsCleanlyRatherThanHanging()
    {
        // With exactly one PDF and nothing else, Cli treats this as a drag-and-drop launch and
        // shows a per-file action menu (AnsiConsole.Prompt). ConsoleCapture's console reports no
        // interactive support, so Prompt throws instead of blocking on stdin — Cli's outer
        // catch-all must turn that into exit code 1, not an unhandled exception or a hang.
        using var dir = new TempDirectory();
        var input = PdfFixtures.CreatePlainPdf(dir.File("in.pdf"), pageCount: 1);
        using var console = new ConsoleCapture();

        int code = await Cli.RunAsync([input]);

        Assert.Equal(1, code);
    }
}
