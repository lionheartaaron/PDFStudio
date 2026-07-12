using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using PdfStudio.Pdf.Forms;

namespace PdfStudio.Gui.Views.Dialogs;

/// <summary>Configures a form field the user has just drawn on the page.</summary>
public partial class FormFieldDialog : Window
{
    /// <summary>The configured field.</summary>
    public sealed record Result(
        FormFieldKind Kind,
        string Name,
        string? DefaultValue,
        IReadOnlyList<string>? Options,
        bool Required,
        bool ReadOnly,
        bool Multiline);

    private static readonly (FormFieldKind Kind, string Label)[] Kinds =
    [
        (FormFieldKind.Text,      "Text field"),
        (FormFieldKind.CheckBox,  "Checkbox"),
        (FormFieldKind.ComboBox,  "Dropdown"),
        (FormFieldKind.ListBox,   "List box"),
        (FormFieldKind.Signature, "Signature field"),
    ];

    private readonly ComboBox _kind;
    private readonly TextBox _name, _options, _default;
    private readonly StackPanel _optionsPanel, _defaultPanel;
    private readonly CheckBox _required, _readOnly, _multiline;
    private readonly TextBlock _problem;

    public FormFieldDialog() : this(FormFieldKind.Text, "Text1") { }

    public FormFieldDialog(FormFieldKind kind, string suggestedName)
    {
        AvaloniaXamlLoader.Load(this);

        _kind = this.FindControl<ComboBox>("KindBox")!;
        _name = this.FindControl<TextBox>("NameBox")!;
        _options = this.FindControl<TextBox>("OptionsBox")!;
        _default = this.FindControl<TextBox>("DefaultBox")!;
        _optionsPanel = this.FindControl<StackPanel>("OptionsPanel")!;
        _defaultPanel = this.FindControl<StackPanel>("DefaultPanel")!;
        _required = this.FindControl<CheckBox>("RequiredBox")!;
        _readOnly = this.FindControl<CheckBox>("ReadOnlyBox")!;
        _multiline = this.FindControl<CheckBox>("MultilineBox")!;
        _problem = this.FindControl<TextBlock>("Problem")!;

        _kind.ItemsSource = Kinds.Select(k => k.Label).ToList();
        _kind.SelectedIndex = Math.Max(0, Array.FindIndex(Kinds, k => k.Kind == kind));
        _name.Text = suggestedName;

        UpdateVisibility();
    }

    private FormFieldKind SelectedKind =>
        Kinds[_kind.SelectedIndex < 0 ? 0 : _kind.SelectedIndex].Kind;

    private void OnKindChanged(object? sender, SelectionChangedEventArgs e) => UpdateVisibility();

    private void UpdateVisibility()
    {
        // Guard: SelectionChanged fires during XAML load, before the fields are wired up.
        if (_optionsPanel is null) return;

        var kind = SelectedKind;
        bool isChoice = kind is FormFieldKind.ComboBox or FormFieldKind.ListBox;

        _optionsPanel.IsVisible = isChoice;
        _defaultPanel.IsVisible = kind is not FormFieldKind.Signature;
        _multiline.IsVisible = kind is FormFieldKind.Text;
    }

    private void OnCancel(object? sender, RoutedEventArgs e) => Close(null);

    private void OnAdd(object? sender, RoutedEventArgs e)
    {
        var name = (_name.Text ?? "").Trim();
        if (string.IsNullOrEmpty(name))
        {
            Fail("Give the field a name.");
            return;
        }

        var kind = SelectedKind;
        List<string>? options = null;

        if (kind is FormFieldKind.ComboBox or FormFieldKind.ListBox)
        {
            options = (_options.Text ?? "")
                .Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .ToList();
            if (options.Count == 0)
            {
                Fail("A dropdown needs at least one option.");
                return;
            }
        }

        Close(new Result(
            Kind: kind,
            Name: name,
            DefaultValue: string.IsNullOrWhiteSpace(_default.Text) ? null : _default.Text!.Trim(),
            Options: options,
            Required: _required.IsChecked == true,
            ReadOnly: _readOnly.IsChecked == true,
            Multiline: _multiline.IsChecked == true));

        void Fail(string message)
        {
            _problem.Text = message;
            _problem.IsVisible = true;
        }
    }

    /// <summary>Shows the dialog. Returns the field, or <c>null</c> if cancelled.</summary>
    public static Task<Result?> ShowAsync(Window owner, FormFieldKind kind, string suggestedName) =>
        new FormFieldDialog(kind, suggestedName).ShowDialog<Result?>(owner);
}
