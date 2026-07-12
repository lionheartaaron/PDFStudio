using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using AvaloniaEdit.Rendering;

namespace PdfStudio.Gui.Views;

/// <summary>
/// Paints a compact, clickable chip — e.g. <c>🖼 IMAGE DATA (72 KB)</c> — over the sentinel tokens
/// that <see cref="EmbeddedDataStore"/> substitutes for embedded base64 <c>data:</c> URIs. The blob
/// itself lives only in the store (and in the real Markdown the view model holds), never in the
/// editor document, so lines stay short — which is what lets this generator run at all: AvaloniaEdit
/// skips element generation entirely for lines over 3000 characters. Clicking a chip raises
/// <see cref="ChipClicked"/> with the token's id so the view can open the view/replace dialog.
/// </summary>
internal sealed class Base64ImageElementGenerator : VisualLineElementGenerator
{
    private readonly EmbeddedDataStore _store;

    public Base64ImageElementGenerator(EmbeddedDataStore store) => _store = store;

    /// <summary>Raised when a chip is clicked, with the id of the token behind it.</summary>
    public event Action<int>? ChipClicked;

    private System.Text.RegularExpressions.Match FindToken(int startOffset)
    {
        int lineEnd = CurrentContext.VisualLine.LastDocumentLine.EndOffset;
        if (startOffset >= lineEnd) return System.Text.RegularExpressions.Match.Empty;
        string text = CurrentContext.Document.GetText(startOffset, lineEnd - startOffset);
        return EmbeddedDataStore.Tokens.Match(text);
    }

    public override int GetFirstInterestedOffset(int startOffset)
    {
        var m = FindToken(startOffset);
        return m.Success ? startOffset + m.Index : -1;
    }

    public override VisualLineElement? ConstructElement(int offset)
    {
        var m = FindToken(offset);
        // GetFirstInterestedOffset points us straight at the token, so it must start here.
        if (!m.Success || m.Index != 0) return null;
        if (!int.TryParse(m.Groups[1].Value, out int id)) return null;

        string? uri = _store.Get(id);
        var (mime, bytes) = uri is null ? ("", 0L) : EmbeddedDataStore.Describe(uri);

        var chip = BuildChip(mime, bytes);
        chip.PointerPressed += (_, e) =>
        {
            e.Handled = true;   // don't let the click start a text selection in the editor
            ChipClicked?.Invoke(id);
        };
        return new InlineObjectElement(m.Length, chip);
    }

    /// <summary>Builds the inline chip control. Colours bind to the app's accent resources so the
    /// chip tracks the light/dark theme; a non-null background keeps it hit-testable.</summary>
    private static Control BuildChip(string mime, long bytes)
    {
        bool isImage = mime.StartsWith("image/", StringComparison.OrdinalIgnoreCase);
        string kind = isImage ? "IMAGE DATA" : "EMBEDDED DATA";
        string glyph = isImage ? "🖼" : "📦";

        var label = new TextBlock
        {
            Text = $"{glyph}  {kind} ({FormatBytes(bytes)})",
            FontSize = 12,
            FontWeight = FontWeight.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
        };
        label.Bind(TextBlock.ForegroundProperty, label.GetResourceObservable("AccentBrush"));

        var chip = new Border
        {
            Child = label,
            Padding = new Thickness(7, 1),
            CornerRadius = new CornerRadius(4),
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Center,
            Cursor = new Cursor(StandardCursorType.Hand),
        };
        chip[ToolTip.TipProperty] = "Embedded image data — click to view or replace";
        chip.Bind(Border.BackgroundProperty, chip.GetResourceObservable("AccentSoftBrush"));
        chip.Bind(Border.BorderBrushProperty, chip.GetResourceObservable("AccentBrush"));
        return chip;
    }

    private static string FormatBytes(long bytes) =>
        bytes >= 1024 * 1024 ? $"{bytes / (1024.0 * 1024.0):0.0} MB" : $"{bytes / 1024.0:0.#} KB";
}
