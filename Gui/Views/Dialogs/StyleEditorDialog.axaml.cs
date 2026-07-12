using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using PdfStudio.Conversion;

namespace PdfStudio.Gui.Views.Dialogs;

/// <summary>
/// Creates or edits a user <see cref="DocumentStyle"/>: pick a base to inherit from, a body
/// font (a bundled family or an installed system font) and a base size, then tune the color
/// palette. On save the style is written to <see cref="StyleService.StylesDirectory"/> and
/// returned so the picker can select it. Built-in styles can be used as a base but not
/// overwritten (their names are reserved).
/// </summary>
public partial class StyleEditorDialog : Window
{
    // Palette tokens exposed for editing, in a sensible visual order. Everything else
    // (fonts beyond the body choice, the mermaid palette, the code theme) is inherited
    // from the selected base style.
    private static readonly (string Key, string Label)[] Tokens =
    [
        ("Accent", "Accent"), ("AccentSoft", "Accent soft"), ("AccentLight", "Accent light"),
        ("TextPrimary", "Text primary"), ("TextSecondary", "Text secondary"), ("TextMuted", "Text muted"),
        ("Border", "Border"), ("QuoteBar", "Quote bar"),
        ("CodeBg", "Code bg"), ("CodeBorder", "Code border"), ("CodeText", "Code text"), ("PreBg", "Pre bg"),
        ("TableStripe", "Table stripe"), ("TheadText", "Header text"),
    ];

    private const string KeepBase = "(keep base font)";

    private readonly TextBox _name;
    private readonly NumericUpDown _size;
    private readonly ComboBox _base, _bodyFont;
    private readonly TextBlock _error;
    private readonly WrapPanel _colorFields;
    private readonly Dictionary<string, TextBox> _colors = new();

    private DocumentStyle _baseStyle;
    private readonly string? _editingName;   // set when editing an existing user style (for rename cleanup)

    public StyleEditorDialog() : this(null) { }

    public StyleEditorDialog(DocumentStyle? seed)
    {
        AvaloniaXamlLoader.Load(this);

        _name = this.FindControl<TextBox>("NameBox")!;
        _size = this.FindControl<NumericUpDown>("SizeBox")!;
        _base = this.FindControl<ComboBox>("BaseBox")!;
        _bodyFont = this.FindControl<ComboBox>("BodyFontBox")!;
        _error = this.FindControl<TextBlock>("ErrorText")!;
        _colorFields = this.FindControl<WrapPanel>("ColorFields")!;

        _baseStyle = seed ?? DocumentStyle.DefaultBlue;
        _editingName = seed is { Builtin: false } ? seed.Name : null;

        BuildColorFields();
        BuildFontChoices();

        // Base dropdown: the built-ins to seed from (a user style edits its own colors, so we
        // seed the base list from built-ins only — simplest and avoids self-reference cycles).
        _base.ItemsSource = DocumentStyle.BuiltIns.Select(s => s.Name).ToList();
        // Pick a sensible base selection without triggering a repopulate over the seed's values.
        _base.SelectionChanged -= OnBaseChanged;
        _base.SelectedIndex = 0;
        _base.SelectionChanged += OnBaseChanged;

        _name.Text = seed?.Name ?? "";
        Populate(_baseStyle);
    }

    private void BuildColorFields()
    {
        foreach (var (key, label) in Tokens)
        {
            var box = new TextBox { Width = 120 };
            _colors[key] = box;
            _colorFields.Children.Add(new StackPanel
            {
                Margin = new Avalonia.Thickness(0, 0, 14, 8),
                Children =
                {
                    new TextBlock { Text = label, Classes = { "label" } },
                    box,
                },
            });
        }
    }

    private void BuildFontChoices()
    {
        var items = new List<string> { KeepBase };
        items.AddRange(FontAssets.Curated.Select(c => c.Family));   // bundled families
        // Installed system fonts (deduped, sorted) — referenced by name at render time.
        var system = FontManager.Current.SystemFonts
            .Select(f => f.Name)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase);
        items.AddRange(system);
        _bodyFont.ItemsSource = items;
        _bodyFont.SelectedIndex = 0;   // keep base font
    }

    // Re-seed all fields from the chosen base style. Overwrites current edits (that's the point).
    private void OnBaseChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_base.SelectedItem is not string name) return;
        _baseStyle = DocumentStyle.BuiltIns.FirstOrDefault(s => s.Name == name) ?? DocumentStyle.DefaultBlue;
        _bodyFont.SelectedIndex = 0;   // reset to the base's own font
        Populate(_baseStyle);
    }

    private void Populate(DocumentStyle s)
    {
        _size.Value = (decimal)s.BaseFontPt;
        foreach (var (key, _) in Tokens)
            _colors[key].Text = TokenValue(s, key);
    }

    private static string TokenValue(DocumentStyle s, string key) => key switch
    {
        "Accent" => s.Accent,
        "AccentSoft" => s.AccentSoft,
        "AccentLight" => s.AccentLight,
        "TextPrimary" => s.TextPrimary,
        "TextSecondary" => s.TextSecondary,
        "TextMuted" => s.TextMuted,
        "Border" => s.Border,
        "QuoteBar" => s.QuoteBar,
        "CodeBg" => s.CodeBg,
        "CodeBorder" => s.CodeBorder,
        "CodeText" => s.CodeText,
        "PreBg" => s.PreBg,
        "TableStripe" => s.TableStripe,
        "TheadText" => s.TheadText,
        _ => "#000000",
    };

    private void OnCancel(object? sender, RoutedEventArgs e) => Close(null);

    private void OnSave(object? sender, RoutedEventArgs e)
    {
        var name = (_name.Text ?? "").Trim();
        if (name.Length == 0) { Fail("Please enter a name."); return; }
        if (StyleService.IsBuiltIn(name)) { Fail($"\"{name}\" is a built-in style name — choose another."); return; }

        // Body font + the font refs needed to load it. "(keep base)" inherits the base outright.
        string fontBody = _baseStyle.FontBody;
        var fonts = _baseStyle.Fonts.ToList();
        if (_bodyFont.SelectedItem is string fam && fam != KeepBase)
        {
            string category = FontAssets.Curated
                .FirstOrDefault(c => string.Equals(c.Family, fam, StringComparison.OrdinalIgnoreCase)).Category ?? "sans";
            fontBody = DocumentStyle.FontStack(fam, category);
            // Keep the base's mono/emoji fonts (so code + emoji still render), prepend the new body.
            fonts = _baseStyle.Fonts.Where(f => f.Category is "mono" or "emoji").ToList();
            if (FontAssets.IsBundled(fam))
                fonts.Insert(0, new FontRef(fam, Bundled: true, null, category));
            // A system font needs no FontRef — it's referenced by name and picked up if installed.
        }

        var style = new DocumentStyle
        {
            Name = name,
            FontBody = fontBody,
            FontSerif = _baseStyle.FontSerif,
            FontMono = _baseStyle.FontMono,
            BaseFontPt = (double)(_size.Value ?? 9.5m),
            Accent = C("Accent"), AccentSoft = C("AccentSoft"), AccentLight = C("AccentLight"),
            TextPrimary = C("TextPrimary"), TextSecondary = C("TextSecondary"), TextMuted = C("TextMuted"),
            Border = C("Border"), QuoteBar = C("QuoteBar"),
            CodeBg = C("CodeBg"), CodeBorder = C("CodeBorder"), CodeText = C("CodeText"), PreBg = C("PreBg"),
            TableStripe = C("TableStripe"), TheadText = C("TheadText"),
            HighlightThemeUrl = _baseStyle.HighlightThemeUrl,
            Fonts = fonts,
            Mermaid = _baseStyle.Mermaid,
        };

        StyleService.Save(style);
        // If an edit renamed the style, drop the file under the old name.
        if (_editingName is not null && !string.Equals(_editingName, name, StringComparison.OrdinalIgnoreCase))
            StyleService.Delete(_editingName);

        Close(style);

        string C(string key) => (_colors[key].Text ?? "").Trim();
    }

    private void Fail(string message) => _error.Text = message;

    /// <summary>Shows the editor seeded from <paramref name="seed"/> (null ⇒ a new style based on
    /// Default Blue). Returns the saved style, or <c>null</c> if cancelled.</summary>
    public static Task<DocumentStyle?> ShowAsync(Window owner, DocumentStyle? seed = null) =>
        new StyleEditorDialog(seed).ShowDialog<DocumentStyle?>(owner);
}
