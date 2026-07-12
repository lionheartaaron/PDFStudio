using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using PdfStudio.Conversion;

namespace PdfStudio.Gui.Views.Dialogs;

/// <summary>
/// Configures the running header and footer (three cells each, with show toggles). Prefilled
/// from the document's effective header/footer — whether default or already configured — and
/// writes the result back into its <see cref="DocumentFrontmatter"/>.
/// </summary>
public partial class HeaderFooterDialog : Window
{
    private readonly CheckBox _headerShow, _footerShow, _hideFirstPage;
    private readonly TextBox _hl, _hc, _hr, _fl, _fc, _fr;
    private readonly DocumentFrontmatter _frontmatter;

    public HeaderFooterDialog() : this(new DocumentFrontmatter()) { }

    public HeaderFooterDialog(DocumentFrontmatter frontmatter)
    {
        AvaloniaXamlLoader.Load(this);
        _frontmatter = frontmatter;

        _headerShow = this.FindControl<CheckBox>("HeaderShow")!;
        _footerShow = this.FindControl<CheckBox>("FooterShow")!;
        _hideFirstPage = this.FindControl<CheckBox>("HideFirstPage")!;
        _hl = this.FindControl<TextBox>("HeaderLeft")!;
        _hc = this.FindControl<TextBox>("HeaderCenter")!;
        _hr = this.FindControl<TextBox>("HeaderRight")!;
        _fl = this.FindControl<TextBox>("FooterLeft")!;
        _fc = this.FindControl<TextBox>("FooterCenter")!;
        _fr = this.FindControl<TextBox>("FooterRight")!;

        // Prefill from the effective values so the current look is visible and editable.
        var header = frontmatter.EffectiveHeader;
        var footer = frontmatter.EffectiveFooter;
        _headerShow.IsChecked = header.Show;
        _hl.Text = header.Left; _hc.Text = header.Center; _hr.Text = header.Right;
        _footerShow.IsChecked = footer.Show;
        _fl.Text = footer.Left; _fc.Text = footer.Center; _fr.Text = footer.Right;

        // Off by default: the header/footer show on every page, including the first.
        _hideFirstPage.IsChecked = frontmatter.HeaderFooterOnFirstPage == false;
    }

    private void OnCancel(object? sender, RoutedEventArgs e) => Close(null);

    private void OnSave(object? sender, RoutedEventArgs e)
    {
        _frontmatter.Header = new HeaderFooter
        {
            Show = _headerShow.IsChecked == true,
            Left = _hl.Text ?? "", Center = _hc.Text ?? "", Right = _hr.Text ?? "",
        };
        _frontmatter.Footer = new HeaderFooter
        {
            Show = _footerShow.IsChecked == true,
            Left = _fl.Text ?? "", Center = _fc.Text ?? "", Right = _fr.Text ?? "",
        };
        // Only record the opt-out when set, so an untouched document keeps clean frontmatter.
        _frontmatter.HeaderFooterOnFirstPage = _hideFirstPage.IsChecked == true ? false : null;
        Close(_frontmatter);
    }

    /// <summary>Shows the dialog and returns the updated frontmatter, or <c>null</c> if cancelled.</summary>
    public static Task<DocumentFrontmatter?> ShowAsync(Window owner, DocumentFrontmatter current) =>
        new HeaderFooterDialog(current).ShowDialog<DocumentFrontmatter?>(owner);
}
