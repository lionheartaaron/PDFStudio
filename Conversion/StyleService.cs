using System.Text.Json;
using System.Text.RegularExpressions;

namespace PdfStudio.Conversion;

/// <summary>
/// Resolves a document's <c>style:</c> name to a concrete <see cref="DocumentStyle"/> and
/// persists user-created styles. Deliberately lives in <c>Conversion</c> (not the GUI) and
/// computes its own storage path so the CLI <c>convert</c> command resolves user styles
/// identically to the desktop app. Reads are best-effort: a malformed or unreadable style
/// file is skipped, never fatal (mirrors <c>AppSettings.Load</c>).
/// </summary>
public static partial class StyleService
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    /// <summary>Where user styles live: <c>%APPDATA%\PDFStudio\Styles</c>.</summary>
    public static string StylesDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PDFStudio", "Styles");

    /// <summary>The five shipped styles, in display order.</summary>
    public static IReadOnlyList<DocumentStyle> BuiltIns => DocumentStyle.BuiltIns;

    /// <summary>True when <paramref name="name"/> is one of the shipped styles (case-insensitive).</summary>
    public static bool IsBuiltIn(string? name) =>
        name is not null && BuiltIns.Any(s => NameEquals(s.Name, name));

    /// <summary>All selectable styles: the built-ins first, then user styles from disk
    /// (any whose name shadows a built-in is dropped — built-ins win).</summary>
    public static IReadOnlyList<DocumentStyle> All()
    {
        var list = new List<DocumentStyle>(BuiltIns);
        foreach (var user in LoadUserStyles())
            if (!list.Any(s => NameEquals(s.Name, user.Name)))
                list.Add(user);
        return list;
    }

    /// <summary>Resolves a frontmatter style name to a concrete style; falls back to
    /// <see cref="DocumentStyle.DefaultBlue"/> for a null/blank/unknown name.</summary>
    public static DocumentStyle Resolve(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return DocumentStyle.DefaultBlue;
        return All().FirstOrDefault(s => NameEquals(s.Name, name)) ?? DocumentStyle.DefaultBlue;
    }

    /// <summary>Saves a user style to <see cref="StylesDirectory"/> as <c>&lt;slug&gt;.json</c>.
    /// Built-in names are rejected (they can't be overwritten). Best-effort.</summary>
    public static void Save(DocumentStyle style)
    {
        if (string.IsNullOrWhiteSpace(style.Name) || IsBuiltIn(style.Name)) return;
        try
        {
            Directory.CreateDirectory(StylesDirectory);
            File.WriteAllText(PathFor(style.Name), JsonSerializer.Serialize(style, Json));
        }
        catch { /* persistence is best-effort */ }
    }

    /// <summary>Deletes a user style by name (built-ins are never touched). Best-effort.</summary>
    public static void Delete(string name)
    {
        if (IsBuiltIn(name)) return;
        try { var p = PathFor(name); if (File.Exists(p)) File.Delete(p); }
        catch { /* best-effort */ }
    }

    private static IEnumerable<DocumentStyle> LoadUserStyles()
    {
        if (!Directory.Exists(StylesDirectory)) yield break;
        string[] files;
        try { files = Directory.GetFiles(StylesDirectory, "*.json"); }
        catch { yield break; }

        foreach (var file in files)
        {
            DocumentStyle? style = null;
            try { style = JsonSerializer.Deserialize<DocumentStyle>(File.ReadAllText(file), Json); }
            catch { /* skip malformed files */ }
            if (style is not null && !string.IsNullOrWhiteSpace(style.Name))
                yield return style;
        }
    }

    private static string PathFor(string name) => Path.Combine(StylesDirectory, Slug(name) + ".json");

    private static string Slug(string name)
    {
        var s = SlugChars().Replace(name.Trim().ToLowerInvariant(), "-").Trim('-');
        return string.IsNullOrEmpty(s) ? "style" : s;
    }

    private static bool NameEquals(string a, string b) =>
        string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex(@"[^a-z0-9]+")]
    private static partial Regex SlugChars();
}
