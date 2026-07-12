using System.Collections.Concurrent;

namespace PdfStudio.Conversion;

/// <summary>
/// The bundled highlight.js runtime and its two curated theme stylesheets, embedded in the app
/// and served from the same loopback HTTP server as the rendered document (see
/// <see cref="PdfExporter"/>) instead of being fetched from a CDN on every render. Code blocks
/// appear in most Markdown documents, so this was a real, unconditional external dependency on
/// the hot path of both the Author preview and every export. See
/// <c>Assets/Highlight/README.md</c>.
/// </summary>
internal static class HighlightAssets
{
    /// <summary>Always-local path for the highlighter script — it isn't user-configurable, so
    /// there's no CDN fallback to preserve.</summary>
    public const string ScriptPath = "/hljs.min.js";

    private const string ScriptResource = "highlight.min.js";

    // Keyed by the literal cdnjs URL a DocumentStyle still carries in HighlightThemeUrl, so
    // existing saved custom styles on disk keep deserializing and resolving unchanged — see
    // DocumentStyle.HighlightThemeUrl. Each theme gets its own fixed local path.
    private static readonly Dictionary<string, (string Path, string Resource)> ThemesByUrl = new(StringComparer.Ordinal)
    {
        ["https://cdnjs.cloudflare.com/ajax/libs/highlight.js/11.9.0/styles/atom-one-light.min.css"]
            = ("/hljs-atom-one-light.min.css", "atom-one-light.min.css"),
        ["https://cdnjs.cloudflare.com/ajax/libs/highlight.js/11.9.0/styles/grayscale.min.css"]
            = ("/hljs-grayscale.min.css", "grayscale.min.css"),
    };

    /// <summary>The local path to reference for <paramref name="themeUrl"/>, or <c>null</c> if
    /// it isn't one of the two bundled themes — a custom style naming some other stylesheet URL
    /// keeps fetching it live rather than losing its theme.</summary>
    public static string? TryGetLocalThemePath(string themeUrl) =>
        ThemesByUrl.TryGetValue(themeUrl, out var t) ? t.Path : null;

    // Cached (each resource is read from the assembly manifest once and reused across renders).
    // Must be declared — and therefore initialized — before Routes below: field initializers run
    // in declaration order, and Routes's initializer calls Load(), which needs Cache to exist.
    private static readonly ConcurrentDictionary<string, byte[]> Cache = new();

    private static byte[] Load(string resource) => Cache.GetOrAdd(resource, static r =>
    {
        using var s = typeof(HighlightAssets).Assembly.GetManifestResourceStream(r)
            ?? throw new InvalidOperationException($"Missing embedded resource '{r}'.");
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    });

    /// <summary>Every local asset path this app can serve, mapped to its bytes and content
    /// type — the full route table <see cref="PdfExporter"/>'s loopback server hosts alongside
    /// the document itself on every render. Small files (a few KB each), built once and reused.</summary>
    public static IReadOnlyDictionary<string, (byte[] Body, string ContentType)> Routes { get; } = BuildRoutes();

    private static IReadOnlyDictionary<string, (byte[] Body, string ContentType)> BuildRoutes()
    {
        var routes = new Dictionary<string, (byte[] Body, string ContentType)>
        {
            [ScriptPath] = (Load(ScriptResource), "application/javascript"),
        };
        foreach (var (path, resource) in ThemesByUrl.Values)
            routes[path] = (Load(resource), "text/css");
        return routes;
    }
}
