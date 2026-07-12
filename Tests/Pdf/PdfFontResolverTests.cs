using PdfSharp.Drawing;
using PdfStudio.Pdf;

namespace PDFStudioTests.Pdf;

/// <summary>
/// The exact bug this resolver fixes only reproduces on Linux/macOS (see PdfFontResolver's own
/// doc comment), which this suite can't run on. What it can verify on any OS: that resolving a
/// name nothing on the machine actually has — standing in for every hardcoded font name
/// (Arial, Segoe Script, …) on a platform that simply doesn't have it — never throws and always
/// yields real, non-empty font bytes via the bundled fallback, which is the same code path
/// Linux/macOS take for those names today.
/// </summary>
public class PdfFontResolverTests
{
    private static readonly PdfFontResolver Resolver = new();

    // A sfnt font file starts with one of a handful of well-known 4-byte tags: TrueType
    // (00 01 00 00), OpenType/CFF ("OTTO"), old-style Mac TrueType ("true"), or a TrueType
    // collection ("ttcf"). Checking for one of these is enough to know GetFont returned a real
    // font program, not an empty or garbage stand-in.
    private static readonly byte[][] KnownSfntTags =
    [
        [0x00, 0x01, 0x00, 0x00],
        "OTTO"u8.ToArray(),
        "true"u8.ToArray(),
        "ttcf"u8.ToArray(),
    ];

    [Theory]
    [InlineData("Arial", false, false)]
    [InlineData("Arial", true, false)]
    [InlineData("Segoe Script", false, false)]
    [InlineData("Brush Script MT", false, false)]
    [InlineData("Lucida Handwriting", false, false)]
    [InlineData("Gabriola", false, false)]
    [InlineData("Times New Roman", false, false)]
    [InlineData("Courier New", true, true)]
    [InlineData("Totally-Bogus-Font-Name-Xyz123", false, false)]
    [InlineData("Totally-Bogus-Font-Name-Xyz123", true, true)]
    public void ResolveAndGetFont_NeverThrows_AndReturnsRealBytes(string family, bool bold, bool italic)
    {
        var info = Resolver.ResolveTypeface(family, bold, italic);
        Assert.NotNull(info.FaceName);

        byte[] bytes = Resolver.GetFont(info.FaceName);

        Assert.True(bytes.Length > 4);
        byte[] head = bytes[..4];
        Assert.Contains(KnownSfntTags, tag => tag.SequenceEqual(head));
    }

    [Fact]
    public void UnknownFamily_FallsBackWithoutThrowing_AcrossRepeatedCalls()
    {
        // GetFont is called once per glyph run in practice — confirm the fallback path is stable
        // and cached, not a one-shot fluke.
        for (int i = 0; i < 3; i++)
        {
            var info = Resolver.ResolveTypeface("Nothing-Like-A-Real-Font", bold: i % 2 == 0, italic: i % 2 == 1);
            var bytes = Resolver.GetFont(info.FaceName);
            Assert.True(bytes.Length > 4);
        }
    }

    [Fact]
    public void EndToEnd_ConstructingAndMeasuringAnXFont_NeverThrows()
    {
        // The actual integration point that used to throw on Linux/macOS: PdfSharp resolves the
        // font as soon as an XFont asking for it is built, to compute its metrics.
        PdfFonts.UseInstalledFonts();

        var font = new XFont("Some-Font-Nobody-Has-Installed", 12, XFontStyleEx.BoldItalic);

        Assert.True(font.Height > 0);
    }
}
