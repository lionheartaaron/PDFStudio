using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using PdfStudio.Conversion;

namespace PdfStudio.Gui.Views.Dialogs;

/// <summary>
/// Picks the document's visual <see cref="DocumentStyle"/> from the built-ins plus any
/// user-saved styles, each shown with a palette swatch. Doubles as the entry point for
/// creating, editing and deleting user styles (via <see cref="StyleEditorDialog"/>).
/// Returns the chosen style's name, which the caller stores in frontmatter.
/// </summary>
public partial class StylePickerDialog : Window
{
    /// <summary>The picked style name.</summary>
    public sealed record Result(string StyleName);

    /// <summary>A row in the list — exposes the style's palette as brushes so the item
    /// template needs no value converter.</summary>
    public sealed class StyleRow
    {
        public required DocumentStyle Style { get; init; }
        public string Name => Style.Name;
        public bool IsUser => !StyleService.IsBuiltIn(Style.Name);
        public string Badge => IsUser ? "Custom" : "Built-in";
        public string FontLabel => $"{Style.BodyFontName} · {Style.BaseFontPt:0.#} pt";
        public IBrush Accent => B(Style.Accent);
        public IBrush AccentLight => B(Style.AccentLight);
        public IBrush Quote => B(Style.QuoteBar);
        public IBrush CodeBg => B(Style.CodeBg);
        public IBrush Swatch => B(Style.TextPrimary);
        public IBrush BorderColor => B(Style.Border);
        private static IBrush B(string hex) => Color.TryParse(hex, out var c) ? new SolidColorBrush(c) : Brushes.Transparent;
    }

    private readonly ListBox _list;
    private readonly Button _edit, _delete;

    public StylePickerDialog() : this(null) { }

    public StylePickerDialog(string? current)
    {
        AvaloniaXamlLoader.Load(this);
        _list = this.FindControl<ListBox>("StyleList")!;
        _edit = this.FindControl<Button>("EditButton")!;
        _delete = this.FindControl<Button>("DeleteButton")!;
        Refresh(current ?? DocumentStyle.DefaultBlue.Name);
    }

    private void Refresh(string? select)
    {
        var rows = StyleService.All().Select(s => new StyleRow { Style = s }).ToList();
        _list.ItemsSource = rows;
        _list.SelectedItem =
            rows.FirstOrDefault(r => string.Equals(r.Name, select, StringComparison.OrdinalIgnoreCase))
            ?? rows.FirstOrDefault();
    }

    private StyleRow? Selected => _list.SelectedItem as StyleRow;

    private void OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        bool user = Selected?.IsUser == true;
        _edit.IsEnabled = user;
        _delete.IsEnabled = user;
    }

    private async void OnNew(object? sender, RoutedEventArgs e)
    {
        var created = await StyleEditorDialog.ShowAsync(this, null);
        if (created is not null) Refresh(created.Name);
    }

    private async void OnEdit(object? sender, RoutedEventArgs e)
    {
        if (Selected is not { IsUser: true } row) return;
        var edited = await StyleEditorDialog.ShowAsync(this, row.Style);
        if (edited is not null) Refresh(edited.Name);
    }

    private void OnDelete(object? sender, RoutedEventArgs e)
    {
        if (Selected is not { IsUser: true } row) return;
        StyleService.Delete(row.Name);
        Refresh(DocumentStyle.DefaultBlue.Name);
    }

    private void OnCancel(object? sender, RoutedEventArgs e) => Close(null);

    private void OnApply(object? sender, RoutedEventArgs e) =>
        Close(Selected is { } row ? new Result(row.Name) : null);

    /// <summary>Shows the picker with <paramref name="current"/> pre-selected. Returns the
    /// chosen style name, or <c>null</c> if cancelled.</summary>
    public static Task<Result?> ShowAsync(Window owner, string? current) =>
        new StylePickerDialog(current).ShowDialog<Result?>(owner);
}
