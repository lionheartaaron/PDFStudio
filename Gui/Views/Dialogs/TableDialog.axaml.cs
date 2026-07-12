using System.Text;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;

namespace PdfStudio.Gui.Views.Dialogs;

/// <summary>Builds a GitHub-flavored Markdown pipe table from a row/column/alignment choice.</summary>
public partial class TableDialog : Window
{
    private readonly NumericUpDown _columns;
    private readonly NumericUpDown _rows;
    private readonly ComboBox _align;
    private readonly CheckBox _header;

    public TableDialog()
    {
        AvaloniaXamlLoader.Load(this);
        _columns = this.FindControl<NumericUpDown>("ColumnsBox")!;
        _rows = this.FindControl<NumericUpDown>("RowsBox")!;
        _align = this.FindControl<ComboBox>("AlignBox")!;
        _header = this.FindControl<CheckBox>("HeaderBox")!;
    }

    private void OnCancel(object? sender, RoutedEventArgs e) => Close(null);

    private void OnInsert(object? sender, RoutedEventArgs e) => Close(BuildTable());

    private string BuildTable()
    {
        int cols = (int)(_columns.Value ?? 3);
        int rows = (int)(_rows.Value ?? 3);
        bool header = _header.IsChecked == true;

        // Alignment marker for the divider row.
        string divider = _align.SelectedIndex switch
        {
            1 => ":---:",   // center
            2 => "---:",    // right
            _ => ":---",    // left
        };

        var sb = new StringBuilder();

        Row(sb, i => header ? $"Column {i + 1}" : "   ", cols);
        sb.Append('|');
        for (int c = 0; c < cols; c++) sb.Append(' ').Append(divider).Append(" |");
        sb.Append('\n');

        for (int r = 0; r < rows; r++)
            Row(sb, _ => "   ", cols);

        return sb.ToString().TrimEnd('\n');
    }

    private static void Row(StringBuilder sb, Func<int, string> cell, int cols)
    {
        sb.Append('|');
        for (int c = 0; c < cols; c++) sb.Append(' ').Append(cell(c)).Append(" |");
        sb.Append('\n');
    }

    /// <summary>Shows the dialog and returns the Markdown table, or <c>null</c> if cancelled.</summary>
    public static Task<string?> ShowAsync(Window owner) =>
        new TableDialog().ShowDialog<string?>(owner);
}
