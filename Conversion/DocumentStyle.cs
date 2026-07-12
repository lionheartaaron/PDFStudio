using System.Text.Json.Serialization;

namespace PdfStudio.Conversion;

/// <summary>
/// A named visual style for a rendered document: the fonts, the color palette, the code
/// theme and the mermaid palette used by <see cref="HtmlTemplate"/>. A document names its
/// style in YAML frontmatter (<c>style: Autumn</c>); <see cref="StyleService"/> resolves the
/// name to one of these — a built-in or a user-saved style — before the PDF is generated.
///
/// <para>Every color is a hex string so user styles round-trip through JSON. The color
/// tokens mirror the CSS custom properties the template's <c>:root</c> block used to hardcode,
/// so <see cref="DefaultBlue"/> reproduces the app's original look exactly.</para>
/// </summary>
public sealed record DocumentStyle
{
    /// <summary>The emoji font fallbacks appended to text stacks so 🎉 renders in color.</summary>
    public const string EmojiFallback =
        "'Noto Color Emoji', 'Segoe UI Emoji', 'Apple Color Emoji', 'Twemoji Mozilla'";

    /// <summary>Builds a CSS font-family stack for a chosen family and category
    /// (<c>serif</c> / <c>mono</c> / anything else = sans), with sensible system fallbacks and
    /// the emoji fonts. Shared by the style editor and font picker so stacks stay consistent.</summary>
    public static string FontStack(string family, string category) => category switch
    {
        "serif" => $"'{family}', Georgia, 'Times New Roman', {EmojiFallback}, serif",
        "mono" => $"'{family}', 'Cascadia Code', {EmojiFallback}, monospace",
        _ => $"'{family}', 'Segoe UI', system-ui, {EmojiFallback}, sans-serif",
    };

    private const string HljsLight =
        "https://cdnjs.cloudflare.com/ajax/libs/highlight.js/11.9.0/styles/atom-one-light.min.css";
    private const string HljsGrayscale =
        "https://cdnjs.cloudflare.com/ajax/libs/highlight.js/11.9.0/styles/grayscale.min.css";

    public required string Name { get; init; }

    /// <summary>True for the five shipped styles; user styles leave this false. Not serialized —
    /// built-in status is decided by <see cref="StyleService.IsBuiltIn"/> (name match).</summary>
    [JsonIgnore] public bool Builtin { get; init; }

    // ── Fonts (CSS font-family stacks) ───────────────────────────────────────────
    public string FontBody { get; init; } = $"'Inter', 'Noto Sans', {EmojiFallback}, system-ui, sans-serif";
    public string FontSerif { get; init; } = "'Merriweather', Georgia, serif";
    public string FontMono { get; init; } = "'JetBrains Mono', 'Fira Code', 'Cascadia Code', monospace";

    /// <summary>Base body font size in points (the template scales headings/code from it).</summary>
    public double BaseFontPt { get; init; } = 9.5;

    // ── Color tokens (hex) — one per CSS custom property in the template :root ────
    public string TextPrimary { get; init; } = "#1a1a2e";
    public string TextSecondary { get; init; } = "#4a4a6a";
    public string TextMuted { get; init; } = "#7a7a9a";
    public string Accent { get; init; } = "#2d6a9f";
    public string AccentSoft { get; init; } = "#a8c8e8";
    public string AccentLight { get; init; } = "#eaf3fb";
    public string Border { get; init; } = "#e2e8f0";
    public string CodeBg { get; init; } = "#f7f8fc";
    public string CodeBorder { get; init; } = "#dde3ef";
    public string CodeText { get; init; } = "#c0392b";
    public string PreBg { get; init; } = "#f8f9fb";
    public string QuoteBar { get; init; } = "#2d6a9f";
    public string TableStripe { get; init; } = "#f7f9fc";
    public string TheadText { get; init; } = "#ffffff";

    /// <summary>The highlight.js stylesheet URL used for fenced code blocks.</summary>
    public string HighlightThemeUrl { get; init; } = HljsLight;

    /// <summary>The web fonts this style needs (bundled → embedded; otherwise Google CDN).
    /// Locally-installed system fonts are referenced by name in the stacks and are not listed.</summary>
    public IReadOnlyList<FontRef> Fonts { get; init; } = [];

    /// <summary>The bits of the mermaid palette that don't derive cleanly from the color tokens.</summary>
    public MermaidPalette Mermaid { get; init; } = MermaidPalette.Default;

    /// <summary>The first (primary) family name in <see cref="FontBody"/>, unquoted — for a
    /// compact "font" label in the style picker.</summary>
    [JsonIgnore]
    public string BodyFontName
    {
        get
        {
            var first = FontBody.Split(',')[0].Trim().Trim('\'', '"');
            return string.IsNullOrWhiteSpace(first) ? "Sans-serif" : first;
        }
    }

    // ── Font-stack helpers for the non-default built-ins ─────────────────────────
    private static string Sans(string primary) => $"'{primary}', 'Segoe UI', system-ui, {EmojiFallback}, sans-serif";
    private static string Serif(string primary) => $"'{primary}', Georgia, 'Times New Roman', {EmojiFallback}, serif";
    private static string Mono(string primary, string fallbacks = "") =>
        $"'{primary}', {fallbacks}{EmojiFallback}, monospace";

    // Shared font refs the built-ins reuse. JetBrains Mono sets every code block in every style,
    // so it ships with the app as static faces — see FontAssets on why static matters.
    private static FontRef JetBrainsMono => new("JetBrains Mono", Bundled: true, "wght@400;500", "mono");
    private static FontRef MerriweatherCdn => new("Merriweather", Bundled: false, "ital,wght@0,300;0,400;0,700;1,400", "serif");

    // ── The five built-in styles ─────────────────────────────────────────────────

    /// <summary>The app's original look, reproduced token-for-token. Inter — the body font every
    /// document gets unless it says otherwise — is bundled, so the default style needs no network.</summary>
    public static DocumentStyle DefaultBlue { get; } = new()
    {
        Name = "Default Blue",
        Builtin = true,
        Fonts =
        [
            new FontRef("Inter", Bundled: true, "wght@300;400;500;600;700", "sans"),
            JetBrainsMono,
            MerriweatherCdn,
            new FontRef("Noto Sans", Bundled: false, "wght@400;600", "sans"),
            new FontRef("Noto Color Emoji", Bundled: false, null, "emoji"),
        ],
        // All defaults above already equal the original values.
    };

    /// <summary>Warm autumnal palette (rust/amber on cream) with a Lora serif body.</summary>
    public static DocumentStyle Autumn { get; } = new()
    {
        Name = "Autumn",
        Builtin = true,
        FontBody = Serif("Lora"),
        FontSerif = "'Lora', Georgia, serif",
        FontMono = Mono("JetBrains Mono", "'Cascadia Code', "),
        TextPrimary = "#3a2318", TextSecondary = "#6b4a34", TextMuted = "#9a7b64",
        Accent = "#b5531d", AccentSoft = "#e0b48c", AccentLight = "#faf0e2",
        Border = "#e8d9c5", CodeBg = "#f7efe2", CodeBorder = "#e3d2bb", CodeText = "#a8380d",
        PreBg = "#f9f2e7", QuoteBar = "#c9761f", TableStripe = "#f7eede", TheadText = "#fff8ef",
        Fonts = [new FontRef("Lora", Bundled: true, null, "serif"), JetBrainsMono],
        Mermaid = new MermaidPalette
        {
            NoteBg = "#fbedd6", NoteBorder = "#d9a15a",
            Pie = ["#b5531d", "#c9761f", "#e0a458", "#9a7b64", "#e0b48c", "#faf0e2"],
        },
    };

    /// <summary>Restrained corporate navy/slate with a clean Source Sans 3 body.</summary>
    public static DocumentStyle Corporate { get; } = new()
    {
        Name = "Corporate",
        Builtin = true,
        FontBody = Sans("Source Sans 3"),
        FontSerif = "'Merriweather', Georgia, serif",
        FontMono = Mono("JetBrains Mono", "'Cascadia Code', "),
        TextPrimary = "#1c2733", TextSecondary = "#45525f", TextMuted = "#7b8794",
        Accent = "#1f4e79", AccentSoft = "#9db8d2", AccentLight = "#eaf1f8",
        Border = "#dce3ea", CodeBg = "#f4f6f8", CodeBorder = "#dbe1e8", CodeText = "#a33a2a",
        PreBg = "#f6f8fa", QuoteBar = "#1f4e79", TableStripe = "#f3f6f9", TheadText = "#ffffff",
        Fonts = [new FontRef("Source Sans 3", Bundled: true, null, "sans"), JetBrainsMono, MerriweatherCdn],
        Mermaid = new MermaidPalette
        {
            NoteBg = "#eef3f8", NoteBorder = "#9db8d2",
            Pie = ["#1f4e79", "#3a6ea5", "#6f9bc7", "#9db8d2", "#c3d5e6", "#7b8794"],
        },
    };

    /// <summary>Vibrant, playful palette (magenta/violet) with a rounded Nunito body.</summary>
    public static DocumentStyle Festival { get; } = new()
    {
        Name = "Festival",
        Builtin = true,
        FontBody = Sans("Nunito"),
        FontSerif = "Georgia, 'Times New Roman', serif",
        FontMono = Mono("JetBrains Mono", "'Cascadia Code', "),
        TextPrimary = "#2b2140", TextSecondary = "#5b4b73", TextMuted = "#8b7ba3",
        Accent = "#e5397f", AccentSoft = "#ffb3d1", AccentLight = "#ffeef5",
        Border = "#f0dce8", CodeBg = "#fdf2f8", CodeBorder = "#f6d9e8", CodeText = "#c81d6b",
        PreBg = "#fef4fa", QuoteBar = "#7b3ff2", TableStripe = "#fdf0f7", TheadText = "#ffffff",
        Fonts = [new FontRef("Nunito", Bundled: true, null, "sans"), JetBrainsMono],
        Mermaid = new MermaidPalette
        {
            NoteBg = "#fff5cc", NoteBorder = "#f5a623",
            Pie = ["#e5397f", "#7b3ff2", "#f5a623", "#2ec4b6", "#ff6b6b", "#4d96ff"],
        },
    };

    /// <summary>Monospaced, near-grayscale, fax-like — a Space Mono body with Japanese fallbacks.</summary>
    public static DocumentStyle JapanBusiness { get; } = new()
    {
        Name = "Japan Business",
        Builtin = true,
        FontBody = $"'Space Mono', 'MS Gothic', 'Yu Gothic', 'Noto Sans JP', {EmojiFallback}, monospace",
        FontSerif = "'Space Mono', 'MS Gothic', monospace",
        FontMono = "'Space Mono', 'MS Gothic', 'Yu Gothic', monospace",
        TextPrimary = "#1a1a1a", TextSecondary = "#3d3d3d", TextMuted = "#6b6b6b",
        Accent = "#2b2b2b", AccentSoft = "#b0b0b0", AccentLight = "#f0f0f0",
        Border = "#cfcfcf", CodeBg = "#f4f4f4", CodeBorder = "#d0d0d0", CodeText = "#1a1a1a",
        PreBg = "#f6f6f6", QuoteBar = "#2b2b2b", TableStripe = "#f2f2f2", TheadText = "#ffffff",
        HighlightThemeUrl = HljsGrayscale,
        Fonts = [new FontRef("Space Mono", Bundled: true, null, "mono")],
        Mermaid = new MermaidPalette
        {
            NoteBg = "#ececec", NoteBorder = "#b0b0b0",
            Pie = ["#2b2b2b", "#5a5a5a", "#8a8a8a", "#b0b0b0", "#d0d0d0", "#eaeaea"],
        },
    };

    /// <summary>The shipped styles, in display order.</summary>
    public static IReadOnlyList<DocumentStyle> BuiltIns { get; } =
        [DefaultBlue, Autumn, Corporate, Festival, JapanBusiness];
}

/// <summary>
/// A web font a rendered document needs that isn't a locally-installed system font. When
/// <see cref="Bundled"/> is true the family ships with the app (an embedded TTF that
/// <see cref="FontAssets"/> inlines as an <c>@font-face</c>); otherwise it's fetched from the
/// Google Fonts CDN using <see cref="Axis"/> (e.g. <c>wght@400;700</c>). Installed system
/// fonts are referenced by name in the font stacks and never appear here.
/// </summary>
public sealed record FontRef(string Family, bool Bundled, string? Axis = null, string Category = "sans");

/// <summary>
/// The parts of a mermaid theme that don't derive cleanly from a style's color tokens: the
/// warm "note" callout pair and the categorical pie-slice ramp (auto-tinting a single accent
/// yields low-contrast, hard-to-read slices). Everything else the template derives from the
/// style's core colors.
/// </summary>
public sealed record MermaidPalette
{
    public string NoteBg { get; init; } = "#fff7e6";
    public string NoteBorder { get; init; } = "#e0c078";
    public IReadOnlyList<string> Pie { get; init; } =
        ["#2d6a9f", "#5b8fbf", "#a8c8e8", "#7a7a9a", "#c7dcf0", "#eaf3fb"];

    public static MermaidPalette Default { get; } = new();
}
