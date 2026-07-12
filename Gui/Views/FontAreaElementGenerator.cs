using System;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using AvaloniaEdit.Rendering;
using PdfStudio.Conversion;

namespace PdfStudio.Gui.Views;

/// <summary>
/// Paints each <see cref="FontMarkers"/> in the editor as a compact, clickable chip — a start
/// marker shows the font name (e.g. <c>🅰 Lora</c>), an end marker shows <c>END FONT</c> — so the
/// raw comment syntax never clutters the text. Clicking a <b>start</b> chip raises
/// <see cref="ChipClicked"/> with the marker's document offset, letting the view reopen the font
/// picker and swap the font in place. Mirrors <see cref="Base64ImageElementGenerator"/>.
/// </summary>
internal sealed class FontAreaElementGenerator : VisualLineElementGenerator
{
    /// <summary>Raised when a chip is clicked, with the document offset of the marker behind it.</summary>
    public event Action<int>? ChipClicked;

    private Match FindMarker(int startOffset)
    {
        int lineEnd = CurrentContext.VisualLine.LastDocumentLine.EndOffset;
        if (startOffset >= lineEnd) return Match.Empty;
        string text = CurrentContext.Document.GetText(startOffset, lineEnd - startOffset);
        return FontMarkers.Marker.Match(text);
    }

    public override int GetFirstInterestedOffset(int startOffset)
    {
        var m = FindMarker(startOffset);
        return m.Success ? startOffset + m.Index : -1;
    }

    public override VisualLineElement? ConstructElement(int offset)
    {
        var m = FindMarker(offset);
        // GetFirstInterestedOffset points us straight at the marker, so it must start here.
        if (!m.Success || m.Index != 0) return null;

        bool isEnd = m.Groups["end"].Success;
        string name = isEnd ? "END FONT AREA" : m.Groups["name"].Value;
        string? size = !isEnd && m.Groups["size"].Success ? m.Groups["size"].Value : null;
        var chip = BuildChip(isEnd, name, size);
        chip.PointerPressed += (_, e) =>
        {
            e.Handled = true;   // don't let the click start a text selection in the editor
            ChipClicked?.Invoke(offset);
        };
        return new InlineObjectElement(m.Length, chip);
    }

    /// <summary>Builds the inline chip. A start chip is an accent pill naming the font (and hints
    /// that it's clickable); an end chip is a quieter, muted outline. Colours bind to the app's
    /// theme resources so both track light/dark. <paramref name="size"/>, when set, is appended so
    /// the size override (which applies to everything in the area, headings included) is visible
    /// without opening the raw marker.</summary>
    private static Control BuildChip(bool isEnd, string name, string? size)
    {
        string text = isEnd
            ? "⌐ END FONT AREA"
            : size is null ? $"🅰 {name}" : $"🅰 {name} · {size}pt";
        var label = new TextBlock
        {
            Text = text,
            FontSize = 12,
            FontWeight = FontWeight.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
        };

        var chip = new Border
        {
            Child = label,
            Padding = new Thickness(7, 1),
            CornerRadius = new CornerRadius(4),
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Center,
            Cursor = new Cursor(isEnd ? StandardCursorType.Arrow : StandardCursorType.Hand),
        };

        if (isEnd)
        {
            label.Bind(TextBlock.ForegroundProperty, label.GetResourceObservable("MutedBrush"));
            chip.Bind(Border.BorderBrushProperty, chip.GetResourceObservable("BorderBrush"));
            chip.Bind(Border.BackgroundProperty, chip.GetResourceObservable("CardBrush"));
            chip[ToolTip.TipProperty] = "End of the font area — text after this returns to the document font";
        }
        else
        {
            label.Bind(TextBlock.ForegroundProperty, label.GetResourceObservable("AccentBrush"));
            chip.Bind(Border.BorderBrushProperty, chip.GetResourceObservable("AccentBrush"));
            chip.Bind(Border.BackgroundProperty, chip.GetResourceObservable("AccentSoftBrush"));
            chip[ToolTip.TipProperty] = size is null
                ? $"Font area · {name} — click to change the font"
                : $"Font area · {name}, {size}pt (overrides everything in this area, headings included) — click to change";
        }
        return chip;
    }
}
