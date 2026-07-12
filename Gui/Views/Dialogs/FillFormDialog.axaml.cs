using System.Globalization;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Layout;
using PdfStudio.Pdf.Forms;

namespace PdfStudio.Gui.Views.Dialogs;

/// <summary>
/// Fills an existing form: one editor per field, chosen to suit the field's kind.
/// Signature fields and push buttons are shown but not editable — a signature is applied by
/// signing, not by typing into it.
/// </summary>
public partial class FillFormDialog : Window
{
    /// <summary>The values entered, and whether to flatten afterwards.</summary>
    public sealed record Result(IReadOnlyDictionary<string, string> Values, bool Flatten);

    private readonly ItemsControl _list;
    private readonly CheckBox _flatten;
    private readonly TextBlock _subtitle;

    /// <summary>Field name → a function reading the current editor value.</summary>
    private readonly List<(string Name, Func<string?> Read)> _readers = [];

    public FillFormDialog() : this([]) { }

    public FillFormDialog(IReadOnlyList<FormField> fields)
    {
        AvaloniaXamlLoader.Load(this);

        _list = this.FindControl<ItemsControl>("FieldList")!;
        _flatten = this.FindControl<CheckBox>("FlattenBox")!;
        _subtitle = this.FindControl<TextBlock>("Subtitle")!;

        var editable = fields
            .Where(f => f.Kind is not (FormFieldKind.Signature or FormFieldKind.PushButton) && !f.ReadOnly)
            .ToList();

        int skipped = fields.Count - editable.Count;
        _subtitle.Text = editable.Count == 0
            ? "This form has no fillable fields."
            : $"{editable.Count} fillable field(s)" +
              (skipped > 0 ? $" · {skipped} read-only or signature field(s) not shown" : "");

        var rows = new List<Control>();
        foreach (var f in editable) rows.Add(BuildRow(f));
        _list.ItemsSource = rows;
    }

    private Control BuildRow(FormField f)
    {
        var panel = new StackPanel { Spacing = 5 };

        var label = new TextBlock { Text = f.Name };
        label.Classes.Add("label");
        if (f.Required)
        {
            label.Text = f.Name + "  (required)";
        }
        panel.Children.Add(label);

        switch (f.Kind)
        {
            case FormFieldKind.CheckBox:
                {
                    var box = new CheckBox
                    {
                        Content = "Checked",
                        IsChecked = string.Equals(f.Value, "Yes", StringComparison.OrdinalIgnoreCase),
                    };
                    panel.Children.Add(box);
                    _readers.Add((f.Name, () => box.IsChecked == true ? "Yes" : "Off"));
                    break;
                }

            case FormFieldKind.ComboBox or FormFieldKind.ListBox or FormFieldKind.RadioGroup
                when f.Options.Count > 0:
                {
                    var combo = new ComboBox
                    {
                        ItemsSource = f.Options,
                        HorizontalAlignment = HorizontalAlignment.Stretch,
                        SelectedIndex = Math.Max(0, f.Options.ToList().FindIndex(
                            o => string.Equals(o, f.Value, StringComparison.OrdinalIgnoreCase))),
                    };
                    panel.Children.Add(combo);
                    _readers.Add((f.Name, () => combo.SelectedItem as string));
                    break;
                }

            default:
                {
                    bool multiline = f.Rect is { Height: > 30 };
                    var box = new TextBox
                    {
                        Text = f.Value ?? "",
                        AcceptsReturn = multiline,
                        Height = multiline ? 80 : double.NaN,
                        MinHeight = 34,
                        HorizontalAlignment = HorizontalAlignment.Stretch,
                        TextWrapping = multiline ? Avalonia.Media.TextWrapping.Wrap : Avalonia.Media.TextWrapping.NoWrap,
                    };
                    _readers.Add((f.Name, () => box.Text));

                    bool looksLikeDate = new string(f.Name.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray())
                        is var n && (n.Contains("date") || n.Contains("dob"));
                    if (looksLikeDate && !multiline)
                    {
                        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
                        Grid.SetColumn(box, 0);
                        row.Children.Add(box);

                        var today = new Button { Content = "Today", Margin = new Avalonia.Thickness(8, 0, 0, 0) };
                        today.Click += (_, _) => box.Text = DateTime.Now.ToString("d", CultureInfo.CurrentCulture);
                        Grid.SetColumn(today, 1);
                        row.Children.Add(today);

                        panel.Children.Add(row);
                    }
                    else
                    {
                        panel.Children.Add(box);
                    }
                    break;
                }
        }

        return panel;
    }

    private void OnCancel(object? sender, RoutedEventArgs e) => Close(null);

    private void OnFill(object? sender, RoutedEventArgs e)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (name, read) in _readers)
        {
            var v = read();
            if (v is not null) values[name] = v;
        }

        Close(new Result(values, _flatten.IsChecked == true));
    }

    /// <summary>Shows the dialog. Returns the values, or <c>null</c> if cancelled.</summary>
    public static Task<Result?> ShowAsync(Window owner, IReadOnlyList<FormField> fields) =>
        new FillFormDialog(fields).ShowDialog<Result?>(owner);
}
