using System.Collections.Concurrent;
using PdfSharp.Fonts;
using SkiaSharp;

namespace PdfStudio.Pdf;

/// <summary>
/// Resolves any <c>XFont</c> request — the machine's own installed fonts, or one of the exact
/// Windows font names this app hardcodes for watermarks and signatures (Arial, Segoe Script, …)
/// — to real font bytes on every OS PDFStudio ships for. PdfSharp 6.x has no font store of its
/// own off Windows, so without a resolver, constructing an <c>XFont</c> throws on Linux/macOS —
/// breaking <c>watermark</c>, <c>sign</c>'s visible appearance, and <c>form flatten</c> there.
///
/// <para>The requested family is looked up via SkiaSharp (already a hard dependency, with native
/// asset packages for Win32/Linux/macOS — see <c>PDFStudio.csproj</c>), so a real match — Arial
/// on Windows, its fontconfig alias (often Liberation Sans) on Linux, and so on — always wins
/// when the machine actually has it, keeping today's Windows behaviour unchanged. When it
/// doesn't, one of the app's own bundled TTFs (the same faces <see cref="Conversion.FontAssets"/>
/// embeds for the Markdown pipeline) stands in instead, so drawing never fails even on a
/// bare-bones machine — including the exotic script faces (Segoe Script, Gabriola, …) this app
/// asks for by name for the typed-signature fallback, which plainly don't exist off Windows.</para>
/// </summary>
internal sealed class PdfFontResolver : IFontResolver
{
    private enum Fallback { Sans, Serif, Mono }

    public FontResolverInfo ResolveTypeface(string familyName, bool bold, bool italic)
    {
        var (fallback, forceItalic) = FallbackFor(familyName);
        bool wantItalic = italic || forceItalic;   // a "script" name should look script-ish even if asked upright

        using var sys = MatchSystemFamily(familyName, bold, wantItalic);
        bool realMatch = sys is not null
            && string.Equals(sys.FamilyName, familyName, StringComparison.OrdinalIgnoreCase);

        if (realMatch)
        {
            bool simBold = bold && !sys!.IsBold;
            bool simItalic = wantItalic && !sys!.IsItalic;
            return new FontResolverInfo(Encode("sys", familyName, fallback, bold, wantItalic), simBold, simItalic);
        }

        // Sans/Mono ship every weight/style combination as its own static face (see FontAssets);
        // Serif (Lora) ships only one, so it always leans on PdfSharp's simulation for bold/italic.
        bool bundledSimBold = fallback == Fallback.Serif && bold;
        bool bundledSimItalic = fallback == Fallback.Serif && wantItalic;
        return new FontResolverInfo(
            Encode("bundled", familyName, fallback, bold, wantItalic), bundledSimBold, bundledSimItalic);
    }

    public byte[] GetFont(string faceName)
    {
        var (kind, family, fallback, bold, italic) = Decode(faceName);
        if (kind == "sys" && TryReadSystemFont(family, bold, italic) is { } bytes)
            return bytes;
        return ReadBundled(fallback, bold, italic);
    }

    // ---- system font lookup ----

    private static SKTypeface? MatchSystemFamily(string family, bool bold, bool italic) =>
        SKFontManager.Default.MatchFamily(family, new SKFontStyle(
            bold ? SKFontStyleWeight.Bold : SKFontStyleWeight.Normal,
            SKFontStyleWidth.Normal,
            italic ? SKFontStyleSlant.Italic : SKFontStyleSlant.Upright));

    // A font Skia can enumerate but not open (locked, exotic container, …) must never crash a
    // draw — null here just falls through to the bundled face in GetFont.
    private static byte[]? TryReadSystemFont(string family, bool bold, bool italic)
    {
        try
        {
            using var typeface = MatchSystemFamily(family, bold, italic);
            if (typeface is null) return null;
            using var stream = typeface.OpenStream(out _);
            if (stream is null || stream.Length <= 0) return null;
            var buffer = new byte[stream.Length];
            int read = stream.Read(buffer, buffer.Length);
            return read == buffer.Length ? buffer : buffer[..Math.Max(read, 0)];
        }
        catch
        {
            return null;
        }
    }

    // ---- bundled fallback ----

    private static readonly ConcurrentDictionary<string, byte[]?> BundledCache = new();

    private static byte[] ReadBundled(Fallback fallback, bool bold, bool italic)
    {
        string resource = fallback switch
        {
            Fallback.Mono => (bold, italic) switch
            {
                (true, true) => "JetBrainsMono-BoldItalic.ttf",
                (true, false) => "JetBrainsMono-Bold.ttf",
                (false, true) => "JetBrainsMono-Italic.ttf",
                _ => "JetBrainsMono-Regular.ttf",
            },
            Fallback.Serif => "Lora.ttf",   // one face; bold/italic are simulated by PdfSharp
            _ => (bold, italic) switch      // Fallback.Sans
            {
                (true, true) => "Inter-BoldItalic.ttf",
                (true, false) => "Inter-Bold.ttf",
                (false, true) => "Inter-Italic.ttf",
                _ => "Inter-Regular.ttf",
            },
        };
        return ReadEmbedded(resource) ?? ReadEmbedded("Inter-Regular.ttf")
            ?? throw new InvalidOperationException("PDFStudio's own bundled Inter font is missing from the assembly.");
    }

    private static byte[]? ReadEmbedded(string resource) => BundledCache.GetOrAdd(resource, static r =>
    {
        using var s = typeof(PdfFontResolver).Assembly.GetManifestResourceStream(r);
        if (s is null) return null;
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    });

    // ---- family-name heuristics for the fallback path ----

    private static (Fallback Fallback, bool ForceItalic) FallbackFor(string familyName)
    {
        string n = familyName.ToLowerInvariant();
        if (ContainsAny(n, "script", "brush", "handwriting", "cursive", "gabriola", "comic"))
            return (Fallback.Serif, true);   // no bundled script face — italic serif is the closest look
        if (ContainsAny(n, "times", "georgia", "garamond", "cambria", "palatino", "book", "serif", "minion", "constantia"))
            return (Fallback.Serif, false);
        if (ContainsAny(n, "mono", "courier", "console", "consolas", "code"))
            return (Fallback.Mono, false);
        return (Fallback.Sans, false);
    }

    private static bool ContainsAny(string haystack, params string[] needles) =>
        Array.Exists(needles, haystack.Contains);

    // ---- face-name token: carries everything GetFont needs, since PdfSharp hands it back verbatim ----

    private static string Encode(string kind, string family, Fallback fallback, bool bold, bool italic) =>
        $"{kind}|{family}|{(int)fallback}|{(bold ? 1 : 0)}{(italic ? 1 : 0)}";

    private static (string Kind, string Family, Fallback Fallback, bool Bold, bool Italic) Decode(string token)
    {
        var parts = token.Split('|', 4);
        string flags = parts[3];
        return (parts[0], parts[1], (Fallback)int.Parse(parts[2]), flags[0] == '1', flags[1] == '1');
    }
}
