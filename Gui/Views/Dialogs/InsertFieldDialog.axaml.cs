using System.Globalization;
using System.Text.RegularExpressions;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using PdfStudio.Conversion;

namespace PdfStudio.Gui.Views.Dialogs;

/// <summary>
/// Configures one form field and returns the marker to drop into the document (e.g.
/// <c>[[text: full_name required]]</c>). The marker is shown live as you fill the dialog in, so
/// the syntax is learnable rather than hidden behind the UI.
/// </summary>
public partial class InsertFieldDialog : Window
{
    // The dialog's five rows, in ComboBox order. "Text area" is a text field that happens to be
    // multiline — the PDF has no separate kind for it.
    private static readonly (AuthoredFieldKind Kind, bool Multiline)[] Kinds =
    [
        (AuthoredFieldKind.Text, false),
        (AuthoredFieldKind.Text, true),
        (AuthoredFieldKind.CheckBox, false),
        (AuthoredFieldKind.Choice, false),
        (AuthoredFieldKind.Signature, false),
    ];

    private static readonly Regex ValidName = new(@"^[A-Za-z0-9_.\-]+$", RegexOptions.CultureInvariant);

    private readonly ComboBox _kind;
    private readonly TextBox _name, _options, _value, _width, _height;
    private readonly CheckBox _required, _readOnly, _checked;
    private readonly StackPanel _optionsPanel, _valuePanel, _flagsPanel;
    private readonly TextBlock _heading, _problem;
    private readonly SelectableTextBlock _preview;

    private bool _ready;

    public InsertFieldDialog() : this(AuthoredFieldKind.Text, false) { }

    /// <param name="initial">The kind to open on.</param>
    /// <param name="multiline">Selects the "text area" row — a text field that spans several lines.</param>
    public InsertFieldDialog(AuthoredFieldKind initial, bool multiline)
    {
        AvaloniaXamlLoader.Load(this);

        _kind = this.FindControl<ComboBox>("KindBox")!;
        _name = this.FindControl<TextBox>("NameBox")!;
        _options = this.FindControl<TextBox>("OptionsBox")!;
        _value = this.FindControl<TextBox>("ValueBox")!;
        _width = this.FindControl<TextBox>("WidthBox")!;
        _height = this.FindControl<TextBox>("HeightBox")!;
        _required = this.FindControl<CheckBox>("RequiredBox")!;
        _readOnly = this.FindControl<CheckBox>("ReadOnlyBox")!;
        _checked = this.FindControl<CheckBox>("CheckedBox")!;
        _optionsPanel = this.FindControl<StackPanel>("OptionsPanel")!;
        _valuePanel = this.FindControl<StackPanel>("ValuePanel")!;
        _flagsPanel = this.FindControl<StackPanel>("FlagsPanel")!;
        _heading = this.FindControl<TextBlock>("Heading")!;
        _problem = this.FindControl<TextBlock>("Problem")!;
        _preview = this.FindControl<SelectableTextBlock>("MarkerPreview")!;

        _kind.SelectedIndex = Array.FindIndex(Kinds, k => k.Kind == initial && k.Multiline == multiline);
        if (initial == AuthoredFieldKind.Signature)
        {
            Title = _heading.Text = "Insert Signature Block";
            _name.Text = "signature";
        }

        foreach (var box in new[] { _name, _options, _value, _width, _height })
            box.TextChanged += (_, _) => Refresh();
        foreach (var flag in new[] { _required, _readOnly, _checked })
            flag.IsCheckedChanged += (_, _) => Refresh();

        _ready = true;
        ApplyKind();
    }

    private (AuthoredFieldKind Kind, bool Multiline) Selected =>
        Kinds[Math.Clamp(_kind.SelectedIndex, 0, Kinds.Length - 1)];

    private void OnKindChanged(object? sender, SelectionChangedEventArgs e) => ApplyKind();

    /// <summary>Shows only the controls this kind of field actually has, and resets the size to
    /// the default for it (so switching to a checkbox doesn't leave a 240pt-wide box).</summary>
    private void ApplyKind()
    {
        if (!_ready) return;

        var (kind, multiline) = Selected;

        _optionsPanel.IsVisible = kind == AuthoredFieldKind.Choice;
        _valuePanel.IsVisible = kind is AuthoredFieldKind.Text or AuthoredFieldKind.Choice;
        _flagsPanel.IsVisible = kind != AuthoredFieldKind.Signature;
        _checked.IsVisible = kind == AuthoredFieldKind.CheckBox;

        var (w, h) = FieldMarkers.DefaultSize(kind, multiline);
        _width.Text = Num(w);
        _height.Text = Num(h);

        Refresh();
    }

    /// <summary>Rebuilds the live marker preview, or explains why the field isn't valid yet.</summary>
    private void Refresh()
    {
        if (!_ready) return;

        if (TryBuild(out var field, out string error))
        {
            _preview.Text = FieldMarkers.Build(field);
            _problem.IsVisible = false;
        }
        else
        {
            _preview.Text = "";
            _problem.Text = error;
            _problem.IsVisible = true;
        }
    }

    private bool TryBuild(out AuthoredField field, out string error)
    {
        field = null!;
        error = "";

        var (kind, multiline) = Selected;
        string name = (_name.Text ?? "").Trim();

        if (name.Length == 0)
        {
            error = "Give the field a name.";
            return false;
        }
        if (!ValidName.IsMatch(name))
        {
            error = "A field name can only contain letters, numbers, underscore, dot and hyphen.";
            return false;
        }

        var (dw, dh) = FieldMarkers.DefaultSize(kind, multiline);
        if (!TryNum(_width.Text, dw, out double w) || !TryNum(_height.Text, dh, out double h))
        {
            error = "Width and height must be numbers greater than zero.";
            return false;
        }

        List<string> options = [];
        if (kind == AuthoredFieldKind.Choice)
        {
            options = (_options.Text ?? "")
                .Split(['\n', '\r'], StringSplitOptions.RemoveEmptyEntries)
                .Select(o => o.Trim().TrimEnd(','))
                .Where(o => o.Length > 0)
                .ToList();

            if (options.Count == 0)
            {
                error = "A dropdown needs at least one choice.";
                return false;
            }
            // A comma separates the choices in the marker, so it can't appear inside one.
            if (options.Any(o => o.Contains(',')))
            {
                error = "A choice cannot contain a comma — put each choice on its own line.";
                return false;
            }
        }

        string? value = _valuePanel.IsVisible && !string.IsNullOrWhiteSpace(_value.Text)
            ? _value.Text!.Trim()
            : null;

        field = new AuthoredField(
            kind, name, w, h, options,
            Value: value,
            Required: _required.IsChecked == true && kind != AuthoredFieldKind.Signature,
            ReadOnly: _readOnly.IsChecked == true && kind != AuthoredFieldKind.Signature,
            Multiline: multiline,
            Checked: _checked.IsChecked == true && kind == AuthoredFieldKind.CheckBox);
        return true;
    }

    private void OnCancel(object? sender, RoutedEventArgs e) => Close(null);

    private void OnInsert(object? sender, RoutedEventArgs e)
    {
        if (!TryBuild(out var field, out string error))
        {
            _problem.Text = error;
            _problem.IsVisible = true;
            return;
        }
        Close(FieldMarkers.Build(field));
    }

    private static bool TryNum(string? text, double fallback, out double value)
    {
        if (string.IsNullOrWhiteSpace(text)) { value = fallback; return true; }
        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && value > 0;
    }

    private static string Num(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary>Shows the dialog. Returns the marker to insert, or <c>null</c> if cancelled.</summary>
    public static Task<string?> ShowAsync(
        Window owner, AuthoredFieldKind initial = AuthoredFieldKind.Text, bool multiline = false) =>
        new InsertFieldDialog(initial, multiline).ShowDialog<string?>(owner);
}
