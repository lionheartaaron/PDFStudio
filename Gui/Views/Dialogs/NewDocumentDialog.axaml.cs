using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using PdfStudio.Conversion;

namespace PdfStudio.Gui.Views.Dialogs;

/// <summary>
/// The Word-like "New" dialog: a searchable gallery of starter templates plus a style dropdown.
/// On Create it composes the chosen template's Markdown with the selected style written into the
/// document's frontmatter, ready to load straight into the editor.
/// </summary>
public partial class NewDocumentDialog : Window
{
    /// <summary>The composed document (template body + <c>style:</c> frontmatter) and the chosen
    /// style's display name (for a status message).</summary>
    public sealed record Result(string Markdown, string StyleName);

    private readonly ListBox _gallery;
    private readonly TextBox _search;
    private readonly ComboBox _styleBox;

    public NewDocumentDialog()
    {
        AvaloniaXamlLoader.Load(this);
        _gallery = this.FindControl<ListBox>("Gallery")!;
        _search = this.FindControl<TextBox>("SearchBox")!;
        _styleBox = this.FindControl<ComboBox>("StyleBox")!;

        _styleBox.ItemsSource = StyleService.All().Select(s => s.Name).ToList();
        _styleBox.SelectedItem = DocumentStyle.DefaultBlue.Name;

        Populate(TemplateCatalog.All);
    }

    private void Populate(IEnumerable<TemplateInfo> templates)
    {
        var list = templates.ToList();
        _gallery.ItemsSource = list;
        _gallery.SelectedItem = list.FirstOrDefault();
    }

    private void OnSearchChanged(object? sender, TextChangedEventArgs e) =>
        Populate(TemplateCatalog.Search(_search.Text));

    private TemplateInfo? Selected => _gallery.SelectedItem as TemplateInfo;

    // When the template changes, preselect the style that best fits it — the user can still
    // override via the dropdown before creating.
    private void OnTemplateChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (Selected is not { } t) return;
        var names = (_styleBox.ItemsSource as IEnumerable<string>) ?? [];
        if (names.Any(n => string.Equals(n, t.SuggestedStyle, StringComparison.OrdinalIgnoreCase)))
            _styleBox.SelectedItem = t.SuggestedStyle;
    }

    private void OnCancel(object? sender, RoutedEventArgs e) => Close(null);

    private void OnCreate(object? sender, RoutedEventArgs e)
    {
        if (Selected is not { } template) return;
        string styleName = _styleBox.SelectedItem as string ?? DocumentStyle.DefaultBlue.Name;

        string body = TemplateCatalog.LoadBody(template);
        var (fm, _) = FrontmatterService.Parse(body);

        // Default Blue is the implicit default — leave the field unset so a fresh document keeps
        // a clean, block-free frontmatter (mirrors the style picker's behaviour).
        fm.Style = string.Equals(styleName, DocumentStyle.DefaultBlue.Name, StringComparison.OrdinalIgnoreCase)
            ? null
            : styleName;

        Close(new Result(FrontmatterService.Write(body, fm), styleName));
    }

    /// <summary>Shows the dialog. Returns the composed document + style, or <c>null</c> if cancelled.</summary>
    public static Task<Result?> ShowAsync(Window owner) =>
        new NewDocumentDialog().ShowDialog<Result?>(owner);
}
