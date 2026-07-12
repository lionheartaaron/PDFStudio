using System.Collections.ObjectModel;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using PdfStudio.Conversion;

namespace PdfStudio.Gui.Views.Dialogs;

/// <summary>
/// Edits a document's metadata (title/author/subject/keywords/creator + custom key/value
/// fields). Reads from and writes back into the document's <see cref="DocumentFrontmatter"/>;
/// other sections (header/footer/page) are left untouched.
/// </summary>
public partial class MetadataDialog : Window
{
    /// <summary>One editable custom metadata row. Plain settable props are enough for the
    /// two-way TextBox bindings (edits flow target → source).</summary>
    public sealed class CustomField
    {
        public string Key { get; set; } = "";
        public string Value { get; set; } = "";
    }

    private readonly TextBox _title, _author, _subject, _keywords, _creator;
    private readonly ItemsControl _customList;
    private readonly ObservableCollection<CustomField> _custom = [];
    private readonly DocumentFrontmatter _frontmatter;

    public MetadataDialog() : this(new DocumentFrontmatter()) { }

    public MetadataDialog(DocumentFrontmatter frontmatter)
    {
        AvaloniaXamlLoader.Load(this);
        _frontmatter = frontmatter;

        _title = this.FindControl<TextBox>("TitleBox")!;
        _author = this.FindControl<TextBox>("AuthorBox")!;
        _subject = this.FindControl<TextBox>("SubjectBox")!;
        _keywords = this.FindControl<TextBox>("KeywordsBox")!;
        _creator = this.FindControl<TextBox>("CreatorBox")!;
        _customList = this.FindControl<ItemsControl>("CustomList")!;

        _title.Text = frontmatter.Title ?? "";
        _author.Text = frontmatter.Author ?? "";
        _subject.Text = frontmatter.Subject ?? "";
        _keywords.Text = frontmatter.Keywords ?? "";
        _creator.Text = frontmatter.Creator ?? "";

        if (frontmatter.Custom is not null)
            foreach (var (k, v) in frontmatter.Custom)
                _custom.Add(new CustomField { Key = k, Value = v });

        _customList.ItemsSource = _custom;
    }

    private void OnAddCustom(object? sender, RoutedEventArgs e) => _custom.Add(new CustomField());

    private void OnRemoveCustom(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: CustomField field })
            _custom.Remove(field);
    }

    private void OnCancel(object? sender, RoutedEventArgs e) => Close(null);

    private void OnSave(object? sender, RoutedEventArgs e)
    {
        _frontmatter.Title = Nn(_title.Text);
        _frontmatter.Author = Nn(_author.Text);
        _frontmatter.Subject = Nn(_subject.Text);
        _frontmatter.Keywords = Nn(_keywords.Text);
        _frontmatter.Creator = Nn(_creator.Text);

        // Collect valid custom rows (a key is required); null out the section when empty
        // so it isn't serialized at all.
        var map = new Dictionary<string, string>();
        foreach (var f in _custom)
        {
            var key = (f.Key ?? "").Trim();
            if (key.Length == 0) continue;
            map[key] = f.Value ?? "";
        }
        _frontmatter.Custom = map.Count > 0 ? map : null;

        Close(_frontmatter);

        static string? Nn(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    }

    /// <summary>Shows the dialog and returns the updated frontmatter, or <c>null</c> if cancelled.</summary>
    public static Task<DocumentFrontmatter?> ShowAsync(Window owner, DocumentFrontmatter current) =>
        new MetadataDialog(current).ShowDialog<DocumentFrontmatter?>(owner);
}
