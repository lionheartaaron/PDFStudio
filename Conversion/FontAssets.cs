using System.Collections.Concurrent;
using System.Text;

namespace PdfStudio.Conversion;

/// <summary>
/// The curated web fonts that ship inside the app as embedded TrueType files. It turns a set
/// of <see cref="FontRef"/>s into the two things the template's <c>&lt;head&gt;</c> needs:
/// an <c>@font-face</c> block (bundled families inlined as base64 <c>data:</c> URIs, so they
/// render offline and embed into the exported PDF) and a single Google-Fonts <c>&lt;link&gt;</c>
/// for any non-bundled family. A bundled family whose file is somehow missing degrades to the
/// CDN by name rather than disappearing.
/// </summary>
public static class FontAssets
{
    private sealed record Face(string Resource, string Weight, string Style);
    private sealed record Bundled(string Family, string Category, Face[] Faces);

    // Embedded with LogicalName = filename in PDFStudio.csproj. Variable fonts declare a weight
    // range in one face; static families declare one face per weight/style file.
    //
    // Prefer STATIC faces. Skia's PDF backend cannot embed a variable font, so Chromium falls
    // back to drawing each glyph as a Type 3 outline procedure: the page looks right, but the
    // text is no longer text — it cannot be selected, searched, copied, or read aloud. A static
    // face is embedded as a real font program instead. Inter carries the whole default style,
    // so it ships as the six faces the template actually asks for (400/500/600/700 + italics).
    private static readonly Bundled[] Registry =
    [
        new("Inter", "sans",
        [
            new("Inter-Regular.ttf", "400", "normal"),
            new("Inter-Medium.ttf", "500", "normal"),
            new("Inter-SemiBold.ttf", "600", "normal"),
            new("Inter-Bold.ttf", "700", "normal"),
            new("Inter-Italic.ttf", "400", "italic"),
            new("Inter-BoldItalic.ttf", "700", "italic"),
        ]),
        new("JetBrains Mono", "mono",
        [
            new("JetBrainsMono-Regular.ttf", "400", "normal"),
            new("JetBrainsMono-Bold.ttf", "700", "normal"),
            new("JetBrainsMono-Italic.ttf", "400", "italic"),
            new("JetBrainsMono-BoldItalic.ttf", "700", "italic"),
        ]),
        new("Lora", "serif", [new("Lora.ttf", "400 700", "normal")]),
        new("Source Sans 3", "sans", [new("SourceSans3.ttf", "200 900", "normal")]),
        new("Nunito", "sans", [new("Nunito.ttf", "200 1000", "normal")]),
        new("Space Mono", "mono",
        [
            new("SpaceMono-Regular.ttf", "400", "normal"),
            new("SpaceMono-Bold.ttf", "700", "normal"),
            new("SpaceMono-Italic.ttf", "400", "italic"),
            new("SpaceMono-BoldItalic.ttf", "700", "italic"),
        ]),
    ];

    /// <summary>The bundled families, for a font picker's "curated" list.</summary>
    public static IReadOnlyList<(string Family, string Category)> Curated { get; } =
        Registry.Select(b => (b.Family, b.Category)).ToList();

    private static Bundled? Find(string family) =>
        Registry.FirstOrDefault(b => string.Equals(b.Family, family, StringComparison.OrdinalIgnoreCase));

    /// <summary>The bundled TTF filename for a family's primary (regular) face — e.g.
    /// <c>"Lora.ttf"</c> — or <c>null</c> if the family isn't bundled. Lets the desktop font
    /// picker build an <c>avares://…/Assets/Fonts/&lt;file&gt;#&lt;Family&gt;</c> URI to preview the
    /// face in-app without hard-coding the file-name map twice.</summary>
    public static string? PrimaryFaceFile(string family) => Find(family)?.Faces[0].Resource;

    /// <summary>True when the family ships with the app and its file is actually present.</summary>
    public static bool IsBundled(string family)
    {
        var b = Find(family);
        return b is not null && Base64Of(b.Faces[0].Resource) is not null;
    }

    /// <summary>The <c>@font-face</c> CSS and the CDN <c>&lt;link&gt;</c> for a set of fonts.</summary>
    public sealed record FontCss(string FontFaceCss, string CdnLinkHtml);

    /// <summary>Partitions <paramref name="used"/> (deduped by family) into embedded
    /// <c>@font-face</c> rules and a single combined Google-Fonts stylesheet link.</summary>
    public static FontCss BuildFontCss(IEnumerable<FontRef> used)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var faces = new StringBuilder();
        var cdn = new List<FontRef>();

        foreach (var f in used)
        {
            if (!seen.Add(f.Family)) continue;
            var b = f.Bundled ? Find(f.Family) : null;

            if (b is not null && Base64Of(b.Faces[0].Resource) is not null)
            {
                foreach (var face in b.Faces)
                {
                    var b64 = Base64Of(face.Resource);
                    if (b64 is null) continue;
                    faces.Append("@font-face{font-family:'").Append(b.Family)
                         .Append("';font-style:").Append(face.Style)
                         .Append(";font-weight:").Append(face.Weight)
                         .Append(";font-display:swap;src:url(data:font/ttf;base64,").Append(b64)
                         .Append(") format('truetype');}\n");
                }
            }
            else
            {
                cdn.Add(f); // CDN font, or a bundled font whose file is missing → CDN by name
            }
        }

        string link = cdn.Count == 0
            ? ""
            : $"<link href=\"https://fonts.googleapis.com/css2?{string.Join("&", cdn.Select(CdnParam))}&display=swap\" rel=\"stylesheet\" />";
        return new FontCss(faces.ToString(), link);
    }

    private static string CdnParam(FontRef f) =>
        "family=" + f.Family.Replace(" ", "+") + (string.IsNullOrEmpty(f.Axis) ? "" : ":" + f.Axis);

    // Base64 of an embedded font, cached (fonts are read once and reused across every render).
    // null means the resource isn't present in the assembly.
    private static readonly ConcurrentDictionary<string, string?> B64 = new();

    private static string? Base64Of(string resource) => B64.GetOrAdd(resource, static r =>
    {
        using var s = typeof(FontAssets).Assembly.GetManifestResourceStream(r);
        if (s is null) return null;
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return Convert.ToBase64String(ms.ToArray());
    });
}
