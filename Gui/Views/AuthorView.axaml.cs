using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Styling;
using AvaloniaEdit;
using AvaloniaEdit.Document;
using AvaloniaEdit.TextMate;
using PdfStudio.Conversion;
using PdfStudio.Gui.Services;
using PdfStudio.Gui.ViewModels;
using PdfStudio.Gui.Views.Dialogs;
using TextMateSharp.Grammars;

namespace PdfStudio.Gui.Views;

/// <summary>
/// Code-behind for the Author tab. Hosts an <see cref="TextEditor"/> (AvalonEdit) with
/// TextMate-based Markdown syntax highlighting and keeps its text in sync with the
/// <see cref="AuthorViewModel.MarkdownText"/> string.
///
/// It also implements the Markdown formatting toolbar and Insert/Format menus: every
/// button and menu item carries a <c>Tag</c> naming an action, which <see cref="OnEditorAction"/>
/// routes to <see cref="RunEditorActionAsync"/>. Actions manipulate the editor document
/// directly (so caret/selection are respected); the resulting text change flows back to the
/// view model through the normal <see cref="OnEditorTextChanged"/> bridge.
/// </summary>
public partial class AuthorView : UserControl
{
    private readonly TextEditor _editor;
    private readonly TextMate.Installation _textMate;
    private readonly RegistryOptions _registryOptions;
    private readonly Base64ImageElementGenerator _imageGenerator;
    private readonly FontAreaElementGenerator _fontGenerator;
    // Swaps embedded base64 data URIs for short sentinel tokens in the editor text (keeping the real
    // blobs, and the real Markdown, in the view model). Shared with the chip generator.
    private readonly EmbeddedDataStore _embedded = new();

    private AuthorViewModel? _vm;
    private bool _syncing;   // guards the editor⇄view-model text bridge against re-entrancy

    public AuthorView()
    {
        AvaloniaXamlLoader.Load(this);
        _editor = this.FindControl<TextEditor>("Editor")!;

        // A few VS Code-like editing conveniences.
        _editor.Options.HighlightCurrentLine = true;
        _editor.Options.ConvertTabsToSpaces = true;
        _editor.Options.IndentationSize = 2;
        _editor.Options.EnableHyperlinks = true;
        _editor.Options.EnableEmailHyperlinks = true;
        _editor.Options.AllowScrollBelowDocument = true;

        // Markdown highlighting via TextMate; theme colours follow the app light/dark theme.
        _registryOptions = new RegistryOptions(ThemeNameForVariant());
        _textMate = _editor.InstallTextMate(_registryOptions);
        _textMate.SetGrammar(_registryOptions.GetScopeByLanguageId("markdown"));
        ApplyEditorTheme();

        // Render each embedded-image token as a compact, clickable chip. The blob itself is held by
        // _embedded (and in the view model's real Markdown), so it saves/exports unchanged.
        _imageGenerator = new Base64ImageElementGenerator(_embedded);
        _imageGenerator.ChipClicked += OnImageChipClicked;
        _editor.TextArea.TextView.ElementGenerators.Add(_imageGenerator);

        // Render each font-area marker as a clickable chip; clicking a start chip reopens the picker.
        _fontGenerator = new FontAreaElementGenerator();
        _fontGenerator.ChipClicked += OnFontChipClicked;
        _editor.TextArea.TextView.ElementGenerators.Add(_fontGenerator);

        _editor.TextChanged += OnEditorTextChanged;
        ActualThemeVariantChanged += (_, _) => ApplyEditorTheme();

        // Formatting keyboard shortcuts that the editor itself doesn't own. Tunnel so we
        // intercept before AvalonEdit's own key handling.
        _editor.AddHandler(KeyDownEvent, OnEditorKeyDown, RoutingStrategies.Tunnel);

        // Re-seed the editor when the Settings toggle for frontmatter visibility flips, so the
        // block appears or disappears at once. One long-lived Author view, so no unsubscribe.
        AppSettings.FrontmatterVisibilityChanged += OnFrontmatterVisibilityChanged;
    }

    private void OnFrontmatterVisibilityChanged()
    {
        if (_vm is not null) SetEditorText(_vm.MarkdownText);
    }

    private ThemeName ThemeNameForVariant() =>
        ActualThemeVariant == ThemeVariant.Dark ? ThemeName.DarkPlus : ThemeName.LightPlus;

    /// <summary>Applies the matching VS Code TextMate theme plus a surface/foreground pair
    /// tuned for it, so token colours read correctly against the editor background.</summary>
    private void ApplyEditorTheme()
    {
        bool dark = ActualThemeVariant == ThemeVariant.Dark;
        _textMate.SetTheme(_registryOptions.LoadTheme(ThemeNameForVariant()));
        _editor.Background = new SolidColorBrush(Color.Parse(dark ? "#1E1E1E" : "#FFFFFF"));
        _editor.Foreground = new SolidColorBrush(Color.Parse(dark ? "#D4D4D4" : "#1F1F1F"));
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);

        if (_vm is not null)
            _vm.PropertyChanged -= OnViewModelPropertyChanged;

        _vm = DataContext as AuthorViewModel;
        if (_vm is null) return;

        _vm.PropertyChanged += OnViewModelPropertyChanged;
        SetEditorText(_vm.MarkdownText);   // seed with the current document
    }

    // View model → editor (Open / New / Load Example / programmatic changes). The view model holds
    // the real, complete document; the editor shows it with embedded blobs collapsed to tokens and
    // (unless the setting is on) with the frontmatter block hidden — so compare on the reconstructed
    // document form to decide whether a reset is actually needed.
    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(AuthorViewModel.MarkdownText) || _syncing) return;
        if (_vm is not null && !string.Equals(EditorAsDocument(), _vm.MarkdownText, StringComparison.Ordinal))
            SetEditorText(_vm.MarkdownText);
    }

    // Editor → view model (user typing / paste / toolbar edits). Reconstruct the complete document
    // so what the view model saves and renders is whole, regardless of what the editor is showing.
    private void OnEditorTextChanged(object? sender, EventArgs e)
    {
        if (_vm is null || _syncing) return;
        _syncing = true;
        _vm.MarkdownText = EditorAsDocument();
        _syncing = false;
    }

    /// <summary>The editor's content expressed as the complete document the view model holds:
    /// embedded blobs expanded back to base64, and — when the frontmatter block is hidden from the
    /// editor — the document's frontmatter spliced back on top of the edited body.</summary>
    private string EditorAsDocument()
    {
        string body = _embedded.Expand(_editor.Text);
        if (App.Settings.ShowFrontmatterInEditor) return body;
        // The editor shows the body only; carry the frontmatter (read from the view model's
        // full document) forward so configuring it via the modals survives every edit.
        var frontmatter = FrontmatterService.Parse(_vm?.MarkdownText).Frontmatter;
        return FrontmatterService.Write(body, frontmatter);
    }

    /// <summary>Loads the complete document into the editor: collapses embedded blobs to tokens, and
    /// hides the leading frontmatter block unless the Settings toggle asks to show it. A full-document
    /// replacement, so the embedded store is reset to keep it from growing across loads.</summary>
    private void SetEditorText(string? document)
    {
        string shown = App.Settings.ShowFrontmatterInEditor
            ? document ?? ""
            : FrontmatterService.StripFrontmatter(document);
        _syncing = true;
        _editor.Document.Text = _embedded.CollapseFresh(shown);
        _syncing = false;
    }

    // ── Toolbar / menu action routing ─────────────────────────────────────────────

    // The window that owns modal dialogs. Prefer this control's own top-level, but fall
    // back to the app's registered main window: when an action is raised from a Menu or
    // MenuFlyout item (which live in a popup, not this control's visual tree) the
    // VisualRoot lookup can come back null, which previously made every dialog silently
    // no-op. FilePicker.Owner is set once by MainWindow and is always available.
    private Window? OwnerWindow =>
        TopLevel.GetTopLevel(this) as Window ?? FilePicker.Owner as Window;

    private async void OnEditorKeyDown(object? sender, KeyEventArgs e)
    {
        // Alt+Z toggles word wrap (VS Code parity), matching the View menu and toolbar toggle.
        if (e.KeyModifiers == KeyModifiers.Alt && e.Key == Key.Z)
        {
            if (_vm is not null) _vm.WordWrap = !_vm.WordWrap;
            e.Handled = true;
            return;
        }

        if (e.KeyModifiers != KeyModifiers.Control) return;
        string? action = e.Key switch
        {
            Key.B => "bold",
            Key.I => "italic",
            Key.K => "link",
            _ => null,
        };
        if (action is null) return;
        e.Handled = true;
        await RunEditorActionAsync(action);
    }

    // Every toolbar Button and Insert/Format MenuItem carries its action in Tag.
    private async void OnEditorAction(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { Tag: string action })
            await RunEditorActionAsync(action);
    }

    // An embedded-image chip was clicked: open the viewer/replace dialog. On replacement we only
    // repoint the token at the new blob — the editor text (the token) is unchanged — then push the
    // freshly-expanded Markdown to the view model and redraw so the chip shows the new size.
    private async void OnImageChipClicked(int id)
    {
        if (OwnerWindow is not { } owner) return;
        string? current = _embedded.Get(id);
        if (current is null) return;

        string? replacement = await ImageDataDialog.ShowAsync(owner, current);
        if (string.IsNullOrEmpty(replacement) || _vm is null) return;

        _embedded.Set(id, replacement);
        _syncing = true;
        _vm.MarkdownText = EditorAsDocument();
        _syncing = false;
        _editor.TextArea.TextView.Redraw();
        _editor.Focus();
    }

    // A font-area chip was clicked. For a start chip, reopen the picker and replace the marker at
    // the captured offset with the newly-chosen font (end chips are inert). The offset is re-matched
    // against the live document because edits elsewhere may have shifted it since the chip was built.
    private async void OnFontChipClicked(int offset)
    {
        if (OwnerWindow is not { } owner || _vm is null) return;
        var doc = _editor.Document;
        if (offset < 0 || offset >= doc.TextLength) return;

        int lineEnd = doc.GetLineByOffset(offset).EndOffset;
        var m = FontMarkers.Marker.Match(doc.GetText(offset, lineEnd - offset));
        if (!m.Success || m.Index != 0 || m.Groups["end"].Success) return;   // only start markers are editable

        double? currentSize = m.Groups["size"].Success
            && double.TryParse(m.Groups["size"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double sz)
            ? sz : null;
        var current = new FontPickerDialog.Result(m.Groups["name"].Value, m.Groups["src"].Value, m.Groups["cat"].Value, currentSize);

        var picked = await FontPickerDialog.ShowAsync(owner, current);
        if (picked is null) return;

        _syncing = true;
        doc.Replace(offset, m.Length, FontMarkers.Start(picked.Name, picked.Source, picked.Category, picked.SizePt));
        _vm.MarkdownText = EditorAsDocument();
        _syncing = false;
        _editor.TextArea.TextView.Redraw();
        _editor.Focus();
    }

    private async Task RunEditorActionAsync(string action)
    {
        switch (action)
        {
            // Inline emphasis (wrap the selection, or drop a placeholder to type over).
            case "bold":      WrapSelection("**", "**", "bold text"); break;
            case "italic":    WrapSelection("*", "*", "italic text"); break;
            case "strike":    WrapSelection("~~", "~~", "struck text"); break;
            case "highlight": WrapSelection("==", "==", "highlighted"); break;
            case "code":      WrapSelection("`", "`", "code"); break;
            case "sup":       WrapSelection("^", "^", "sup"); break;
            case "sub":       WrapSelection("~", "~", "sub"); break;
            case "math":      WrapSelection("$", "$", "x^2"); break;

            // Headings (0 = clear back to a paragraph).
            case "h1": SetHeading(1); break;
            case "h2": SetHeading(2); break;
            case "h3": SetHeading(3); break;
            case "h4": SetHeading(4); break;
            case "h5": SetHeading(5); break;
            case "h6": SetHeading(6); break;
            case "paragraph": SetHeading(0); break;

            // Line-prefixed blocks.
            case "ul":    PrefixSelectedLines("- ", ordered: false); break;
            case "ol":    PrefixSelectedLines("", ordered: true); break;
            case "task":  PrefixSelectedLines("- [ ] ", ordered: false); break;
            case "quote": PrefixSelectedLines("> ", ordered: false); break;

            // Standalone blocks.
            case "hr":        InsertBlock("---"); break;
            case "pagebreak": InsertBlock("<div class=\"page-break\"></div>"); break;
            case "footnote":  InsertFootnote(); break;

            // Font areas: open the picker, then drop a start marker; "fontend" closes the area.
            case "font" when OwnerWindow is { } wf:
                var picked = await FontPickerDialog.ShowAsync(wf);
                if (picked is not null)
                    InsertBlock(FontMarkers.Start(picked.Name, picked.Source, picked.Category, picked.SizePt));
                break;
            case "fontend": InsertBlock(FontMarkers.End); break;

            // Dialog-driven inserts.
            case "table" when OwnerWindow is { } w1:
                await InsertBlockFromDialog(TableDialog.ShowAsync(w1)); break;
            case "mermaid" when OwnerWindow is { } w2:
                await InsertBlockFromDialog(MermaidDialog.ShowAsync(w2)); break;
            case "codeblock" when OwnerWindow is { } w3:
                await InsertBlockFromDialog(CodeBlockDialog.ShowAsync(w3, SelectedText())); break;
            case "link" when OwnerWindow is { } w4:
                await InsertInlineFromDialog(InsertLinkDialog.ShowLinkAsync(w4, SelectedText())); break;
            case "image" when OwnerWindow is { } w5:
                await InsertInlineFromDialog(InsertLinkDialog.ShowImageAsync(w5, SelectedText())); break;

            // Form fields. They flow with the text, so they're inserted inline — the browser
            // decides where each box lands, and the exporter turns it into a real PDF field.
            case "field" when OwnerWindow is { } w6:
                await InsertInlineFromDialog(InsertFieldDialog.ShowAsync(w6, AuthoredFieldKind.Text)); break;
            case "fieldarea" when OwnerWindow is { } w7:
                await InsertInlineFromDialog(InsertFieldDialog.ShowAsync(w7, AuthoredFieldKind.Text, multiline: true)); break;
            case "fieldcheck" when OwnerWindow is { } w8:
                await InsertInlineFromDialog(InsertFieldDialog.ShowAsync(w8, AuthoredFieldKind.CheckBox)); break;
            case "fieldchoice" when OwnerWindow is { } w9:
                await InsertInlineFromDialog(InsertFieldDialog.ShowAsync(w9, AuthoredFieldKind.Choice)); break;
            case "signblock" when OwnerWindow is { } w10:
                await InsertInlineFromDialog(InsertFieldDialog.ShowAsync(w10, AuthoredFieldKind.Signature)); break;

            // Editor clipboard / history.
            case "undo":      _editor.Undo(); break;
            case "redo":      _editor.Redo(); break;
            case "cut":       _editor.Cut(); break;
            case "copy":      _editor.Copy(); break;
            case "paste":     _editor.Paste(); break;
            case "selectall": _editor.SelectAll(); break;

            // Misc.
            case "exit":        OwnerWindow?.Close(); return;
            case "guide":       OpenUrl("https://www.markdownguide.org/basic-syntax/"); return;
            case "mermaidhelp": OpenUrl("https://mermaid.js.org/intro/"); return;
            case "about" when OwnerWindow is { } wa:
                await AboutDialog.ShowAsync(wa); return;
        }

        // Return focus to the editor after a toolbar/menu edit so typing continues seamlessly.
        _editor.Focus();
    }

    // ── Editor manipulation helpers ───────────────────────────────────────────────

    private string SelectedText() => _editor.SelectedText ?? string.Empty;

    /// <summary>Wraps the selection in <paramref name="prefix"/>/<paramref name="suffix"/>, or inserts
    /// the wrapped <paramref name="placeholder"/> (left selected) when nothing is selected.</summary>
    private void WrapSelection(string prefix, string suffix, string placeholder)
    {
        var doc = _editor.Document;
        int len = _editor.SelectionLength;
        int start = len > 0 ? _editor.SelectionStart : _editor.CaretOffset;
        string inner = len > 0 ? doc.GetText(start, len) : placeholder;
        doc.Replace(start, len, prefix + inner + suffix);
        _editor.Select(start + prefix.Length, inner.Length);
    }

    /// <summary>Sets (or with level 0, clears) the ATX heading level on the caret's line.</summary>
    private void SetHeading(int level)
    {
        var doc = _editor.Document;
        var line = doc.GetLineByOffset(_editor.CaretOffset);
        string text = doc.GetText(line.Offset, line.Length);
        string stripped = Regex.Replace(text, @"^\s*#{1,6}\s+", "");
        string prefix = level == 0 ? "" : new string('#', level) + " ";
        doc.Replace(line.Offset, line.Length, prefix + stripped);
        _editor.CaretOffset = line.Offset + prefix.Length + stripped.Length;
    }

    /// <summary>Prefixes every line the selection touches. When <paramref name="ordered"/> the prefix
    /// is a running <c>1. 2. 3.</c> counter instead of a fixed marker.</summary>
    private void PrefixSelectedLines(string prefix, bool ordered)
    {
        var doc = _editor.Document;
        int len = _editor.SelectionLength;
        int a = len > 0 ? _editor.SelectionStart : _editor.CaretOffset;
        int b = len > 0 ? a + len : a;
        var first = doc.GetLineByOffset(a);
        var last = doc.GetLineByOffset(b);

        doc.BeginUpdate();
        try
        {
            // Insert from the last line upward so earlier offsets stay valid.
            for (int ln = last.LineNumber; ln >= first.LineNumber; ln--)
            {
                DocumentLine line = doc.GetLineByNumber(ln);
                string p = ordered ? $"{ln - first.LineNumber + 1}. " : prefix;
                doc.Insert(line.Offset, p);
            }
        }
        finally { doc.EndUpdate(); }
    }

    /// <summary>Inserts a standalone block below the caret's line, guaranteeing blank-line
    /// separation on both sides (so e.g. a raw-HTML page break doesn't swallow the next paragraph).</summary>
    private void InsertBlock(string block)
    {
        block = _embedded.Collapse(block);   // collapse any embedded blob to a token before it lands
        var doc = _editor.Document;
        var line = doc.GetLineByOffset(_editor.CaretOffset);
        int at = line.EndOffset;
        bool hasFollowing = at < doc.TextLength;
        string before = doc.TextLength == 0 ? "" : "\n\n";
        string after = hasFollowing ? "\n\n" : "\n";
        string text = before + block + after;
        doc.Insert(at, text);
        _editor.CaretOffset = at + text.Length;
    }

    /// <summary>Replaces the selection (or inserts at the caret) with inline text.</summary>
    private void InsertInline(string text)
    {
        text = _embedded.Collapse(text);   // collapse any embedded blob to a token before it lands
        var doc = _editor.Document;
        int len = _editor.SelectionLength;
        int start = len > 0 ? _editor.SelectionStart : _editor.CaretOffset;
        doc.Replace(start, len, text);
        _editor.CaretOffset = start + text.Length;
    }

    /// <summary>Inserts a numbered footnote reference at the caret and appends its definition.</summary>
    private void InsertFootnote()
    {
        var doc = _editor.Document;
        var used = Regex.Matches(doc.Text, @"\[\^(\d+)\]")
            .Select(m => int.TryParse(m.Groups[1].Value, out var n) ? n : 0);
        int next = used.Any() ? used.Max() + 1 : 1;

        InsertInline($"[^{next}]");
        string def = (doc.TextLength > 0 ? "\n\n" : "") + $"[^{next}]: Footnote text.";
        doc.Insert(doc.TextLength, def);
    }

    private async Task InsertBlockFromDialog(Task<string?> dialog)
    {
        var md = await dialog;
        if (!string.IsNullOrEmpty(md)) InsertBlock(md);
    }

    private async Task InsertInlineFromDialog(Task<string?> dialog)
    {
        var md = await dialog;
        if (!string.IsNullOrEmpty(md)) InsertInline(md);
    }

    private static void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch { /* opening a browser is best-effort */ }
    }
}
