using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using PdfStudio.Conversion;

namespace PdfStudio.Gui.Views.Dialogs;

/// <summary>
/// Picks a font for an author-inserted "font area". Two tabs: <b>Bundled</b> — the curated
/// Google families that ship with the app (<see cref="FontAssets.Curated"/>), previewed in their
/// own face via <c>avares://</c> and embedded into the PDF so they render offline — and
/// <b>System</b> — the machine's installed fonts, referenced by name. Returns the chosen font's
/// name, source (<c>google</c>/<c>system</c>), category and optional size, which the caller
/// writes as a <see cref="FontMarkers"/> start marker. Reopening on an existing marker (see
/// <see cref="ShowAsync"/>'s <c>initial</c> parameter) preselects what it already says.
/// </summary>
public partial class FontPickerDialog : Window
{
    /// <summary>The picked font: <paramref name="Name"/> family, <paramref name="Source"/>
    /// (<c>google</c> or <c>system</c>), <paramref name="Category"/> (<c>sans</c>/<c>serif</c>/<c>mono</c>)
    /// and an optional <paramref name="SizePt"/> body-text size override, in points.</summary>
    public sealed record Result(string Name, string Source, string Category, double? SizePt);

    /// <summary>A row in either list — carries its own in-face preview font.</summary>
    public sealed class FontRow
    {
        public required string Family { get; init; }
        public required string Category { get; init; }   // sans | serif | mono
        public required bool Bundled { get; init; }
        public required FontFamily Preview { get; init; }
        public string Badge => Bundled ? "Bundled · offline" : "System";
        public string Sample => "The quick brown fox — AaBbCc 0123";
    }

    private static readonly string[] CategoryCodes = ["sans", "serif", "mono"];

    private readonly TextBlock _heading;
    private readonly ListBox _bundled;
    private readonly ListBox _system;
    private readonly ComboBox _type;
    private readonly CheckBox _overrideSize;
    private readonly NumericUpDown _size;
    private readonly Button _insert;

    private FontRow? _selected;
    private string _selectedSource = "google";

    public FontPickerDialog() : this(null) { }

    /// <param name="initial">When reopening the picker on an existing marker, the font it
    /// currently names — preselects the matching row, category and size instead of starting
    /// blank, and relabels the dialog "Edit" rather than "Insert".</param>
    public FontPickerDialog(Result? initial)
    {
        AvaloniaXamlLoader.Load(this);
        _heading = this.FindControl<TextBlock>("Heading")!;
        _bundled = this.FindControl<ListBox>("BundledList")!;
        _system = this.FindControl<ListBox>("SystemList")!;
        _type = this.FindControl<ComboBox>("TypeBox")!;
        _overrideSize = this.FindControl<CheckBox>("OverrideSizeBox")!;
        _size = this.FindControl<NumericUpDown>("SizeBox")!;
        _insert = this.FindControl<Button>("InsertButton")!;
        _type.SelectedIndex = 0;

        _bundled.ItemsSource = BuildBundledRows();
        _system.ItemsSource = BuildSystemRows();

        if (initial is not null) Preselect(initial);
    }

    /// <summary>Restores a previously-chosen font (and, if set, its size override) so editing a
    /// marker starts from what it already says rather than a blank picker. The row match is
    /// best-effort — a font no longer installed (a system font from another machine, say) just
    /// leaves the picker on its default blank state for that part.</summary>
    private void Preselect(Result initial)
    {
        Title = _heading.Text = "Edit Font Area";
        _insert.Content = "Update";

        bool isSystem = string.Equals(initial.Source, "system", StringComparison.OrdinalIgnoreCase);
        var list = isSystem ? _system : _bundled;
        var rows = (List<FontRow>)list.ItemsSource!;
        var match = rows.FirstOrDefault(r => string.Equals(r.Family, initial.Name, StringComparison.OrdinalIgnoreCase));
        if (match is not null)
        {
            list.SelectedItem = match;   // fires OnBundledSelected/OnSystemSelected
            list.ScrollIntoView(match);
        }

        // The marker's own recorded category is authoritative — a system font's real category
        // isn't knowable from the machine, so OnSystemSelected never touches Type, and even for a
        // bundled font this just re-affirms what its row already implied.
        int i = Array.IndexOf(CategoryCodes, initial.Category);
        _type.SelectedIndex = i >= 0 ? i : 0;

        if (initial.SizePt is { } pt)
        {
            _overrideSize.IsChecked = true;
            _size.Value = (decimal)pt;
        }
    }

    private static List<FontRow> BuildBundledRows() =>
        FontAssets.Curated
            .Select(c => new FontRow
            {
                Family = c.Family,
                Category = c.Category,
                Bundled = true,
                Preview = PreviewFor(c.Family, bundled: true),
            })
            .OrderBy(r => r.Family, StringComparer.OrdinalIgnoreCase)
            .ToList();

    private static List<FontRow> BuildSystemRows() =>
        FontManager.Current.SystemFonts
            .Select(f => f.Name)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            .Select(n => new FontRow
            {
                Family = n,
                Category = "sans",   // the machine can't tell us; the user sets Type explicitly
                Bundled = false,
                Preview = PreviewFor(n, bundled: false),
            })
            .ToList();

    /// <summary>The face to preview a family in: a bundled family uses its embedded
    /// <c>avares://</c> TTF; a system family is referenced by name. Best-effort — a face that
    /// can't be resolved simply falls back to the default UI font (cosmetic only).</summary>
    private static FontFamily PreviewFor(string family, bool bundled)
    {
        if (bundled && FontAssets.PrimaryFaceFile(family) is { } file)
        {
            try { return new FontFamily($"avares://pdfstudio/Assets/Fonts/{file}#{family}"); }
            catch { /* fall through to by-name */ }
        }
        try { return new FontFamily(family); }
        catch { return FontFamily.Default; }
    }

    private void OnBundledSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (_bundled.SelectedItem is not FontRow row) return;
        _system.SelectedItem = null;              // one active selection across both tabs
        _selected = row;
        _selectedSource = "google";
        _type.SelectedIndex = Math.Max(0, Array.IndexOf(CategoryCodes, row.Category));   // reflect the known category
        _insert.IsEnabled = true;
    }

    private void OnSystemSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (_system.SelectedItem is not FontRow row) return;
        _bundled.SelectedItem = null;
        _selected = row;
        _selectedSource = "system";
        // Leave Type as the user set it — a system font's nature isn't known to us.
        _insert.IsEnabled = true;
    }

    private void OnOverrideSizeChanged(object? sender, RoutedEventArgs e) =>
        _size.IsEnabled = _overrideSize.IsChecked == true;

    private void OnCancel(object? sender, RoutedEventArgs e) => Close(null);

    private void OnInsert(object? sender, RoutedEventArgs e)
    {
        if (_selected is not { } row) return;
        int i = _type.SelectedIndex;
        string category = i >= 0 && i < CategoryCodes.Length ? CategoryCodes[i] : "sans";
        // Checked but not yet re-parsed (e.g. Insert clicked straight after typing, before the
        // box commits on blur) still needs a number — fall back to its raw text rather than
        // silently dropping the override the checkbox promised.
        double? sizePt = _overrideSize.IsChecked == true
            ? (double?)(_size.Value ?? ParseSizeText())
            : null;
        Close(new Result(row.Family, _selectedSource, category, sizePt));
    }

    private decimal? ParseSizeText() =>
        decimal.TryParse(_size.Text, System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.CurrentCulture, out var v)
            ? v
            : null;

    /// <summary>Shows the picker, optionally preselecting an existing marker's font (see
    /// <see cref="Preselect"/>). Returns the chosen font, or <c>null</c> if cancelled.</summary>
    public static Task<Result?> ShowAsync(Window owner, Result? initial = null) =>
        new FontPickerDialog(initial).ShowDialog<Result?>(owner);
}
