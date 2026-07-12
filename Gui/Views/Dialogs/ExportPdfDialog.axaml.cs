using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using PdfStudio.Conversion;
using PdfStudio.Gui.Services;

namespace PdfStudio.Gui.Views.Dialogs;

/// <summary>
/// The Author export dialog: confirm/adjust metadata and page setup (both saved back to the
/// document's frontmatter), optionally password-protect the PDF (transient), and choose
/// whether to open the file afterwards.
/// </summary>
public partial class ExportPdfDialog : Window
{
    /// <summary>The choices made in the export dialog.</summary>
    public sealed record Result(
        DocumentFrontmatter Frontmatter, ExportSecurity Security, bool OpenAfterExport,
        SignDialog.Result? Signing);

    private static readonly string[] Sizes = ["A4", "Letter", "Legal", "A3", "A5"];

    private readonly TextBox _title, _author, _subject, _keywords, _margin;
    private readonly ComboBox _size;
    private readonly CheckBox _encrypt, _aes256, _denyPrint, _denyCopy, _denyModify, _denyAnnotate, _openAfter;
    private readonly TextBox _userPw, _ownerPw;
    private readonly DocumentFrontmatter _frontmatter;

    private readonly TextBlock _signingLabel, _signingHint, _encryptBlocked;
    private readonly Button _signButton, _signClearButton;

    private readonly bool _hasSignatureBlock;
    private readonly string _suggestedSigner;
    private SignDialog.Result? _signing;

    public ExportPdfDialog() : this(new DocumentFrontmatter(), false, null, false, "") { }

    public ExportPdfDialog(
        DocumentFrontmatter frontmatter, bool openAfterExport,
        SignDialog.Result? signing, bool hasSignatureBlock, string suggestedSigner)
    {
        AvaloniaXamlLoader.Load(this);
        _frontmatter = frontmatter;
        _signing = signing;
        _hasSignatureBlock = hasSignatureBlock;
        _suggestedSigner = suggestedSigner;

        _title = this.FindControl<TextBox>("TitleBox")!;
        _author = this.FindControl<TextBox>("AuthorBox")!;
        _subject = this.FindControl<TextBox>("SubjectBox")!;
        _keywords = this.FindControl<TextBox>("KeywordsBox")!;
        _size = this.FindControl<ComboBox>("SizeBox")!;
        _margin = this.FindControl<TextBox>("MarginBox")!;
        _encrypt = this.FindControl<CheckBox>("EncryptBox")!;
        _userPw = this.FindControl<TextBox>("UserPwBox")!;
        _ownerPw = this.FindControl<TextBox>("OwnerPwBox")!;
        _aes256 = this.FindControl<CheckBox>("Aes256Box")!;
        _denyPrint = this.FindControl<CheckBox>("DenyPrintBox")!;
        _denyCopy = this.FindControl<CheckBox>("DenyCopyBox")!;
        _denyModify = this.FindControl<CheckBox>("DenyModifyBox")!;
        _denyAnnotate = this.FindControl<CheckBox>("DenyAnnotateBox")!;
        _openAfter = this.FindControl<CheckBox>("OpenAfterBox")!;

        _signingLabel = this.FindControl<TextBlock>("SigningLabel")!;
        _signingHint = this.FindControl<TextBlock>("SigningHint")!;
        _encryptBlocked = this.FindControl<TextBlock>("EncryptBlocked")!;
        _signButton = this.FindControl<Button>("SignButton")!;
        _signClearButton = this.FindControl<Button>("SignClearButton")!;

        _title.Text = frontmatter.Title ?? "";
        _author.Text = frontmatter.Author ?? "";
        _subject.Text = frontmatter.Subject ?? "";
        _keywords.Text = frontmatter.Keywords ?? "";

        var page = frontmatter.EffectivePage;
        _size.SelectedIndex = Math.Max(0, Array.FindIndex(
            Sizes, s => string.Equals(s, page.Size, StringComparison.OrdinalIgnoreCase)));
        _margin.Text = page.Margin;

        _aes256.IsChecked = true;
        _openAfter.IsChecked = openAfterExport;

        ShowSigning();
    }

    // ── Signing ───────────────────────────────────────────────────────────────────

    /// <summary>Reflects the signing state, and keeps encryption and signing from both being on.</summary>
    private void ShowSigning()
    {
        bool signing = _signing is not null;

        _signingLabel.Text = signing ? $"Signed by {_signing!.SignerName}" : "Not signed";
        _signingLabel.FontWeight = signing ? Avalonia.Media.FontWeight.SemiBold : Avalonia.Media.FontWeight.Normal;

        _signingHint.Text = signing
            ? _signing!.SelfSigned
                ? "Self-signed — proves the document hasn't changed since signing, but readers show you as \"not trusted\"."
                : ""
            : _hasSignatureBlock
                ? "This document has a signature block. Sign it to fill that block with a verifiable signature."
                : "Adds a standard PDF digital signature that breaks if the document is changed.";
        _signingHint.IsVisible = _signingHint.Text.Length > 0;

        _signButton.Content = signing ? "Change…" : "Sign…";
        _signClearButton.IsVisible = signing;

        // Encryption would rewrite the signed bytes — so it's off the table while signing.
        _encrypt.IsEnabled = !signing;
        _encryptBlocked.IsVisible = signing;
        if (signing) _encrypt.IsChecked = false;
    }

    private async void OnConfigureSigning(object? sender, RoutedEventArgs e)
    {
        var result = await SignDialog.ShowAsync(
            this, _hasSignatureBlock, _signing?.SignatureImage, _suggestedSigner);
        if (result is null) return;

        _signing = result;
        ShowSigning();
    }

    private void OnClearSigning(object? sender, RoutedEventArgs e)
    {
        _signing = null;
        ShowSigning();
    }

    // Belt and braces: if encryption is somehow turned on while signing, drop the signature
    // rather than produce a document whose signature is already broken.
    private void OnEncryptChanged(object? sender, RoutedEventArgs e)
    {
        if (_encrypt.IsChecked == true && _signing is not null)
        {
            _signing = null;
            ShowSigning();
        }
    }

    private void OnCancel(object? sender, RoutedEventArgs e) => Close(null);

    private void OnExport(object? sender, RoutedEventArgs e)
    {
        // Metadata → frontmatter.
        _frontmatter.Title = Nn(_title.Text);
        _frontmatter.Author = Nn(_author.Text);
        _frontmatter.Subject = Nn(_subject.Text);
        _frontmatter.Keywords = Nn(_keywords.Text);

        // Page setup → frontmatter. When it matches the built-in default we drop the section
        // entirely, so an untouched document keeps a clean, block-free frontmatter.
        var defaultPage = DocumentFrontmatter.DefaultPage();
        string size = Sizes[_size.SelectedIndex < 0 ? 0 : _size.SelectedIndex];
        string margin = string.IsNullOrWhiteSpace(_margin.Text) ? defaultPage.Margin : _margin.Text!.Trim();
        bool isDefaultPage = string.Equals(size, defaultPage.Size, StringComparison.OrdinalIgnoreCase)
                             && margin == defaultPage.Margin;
        _frontmatter.Page = isDefaultPage ? null : new PageSetup { Size = size, Margin = margin };

        var security = new ExportSecurity
        {
            Encrypt = _encrypt.IsChecked == true && _signing is null,
            UserPassword = _userPw.Text,
            OwnerPassword = _ownerPw.Text,
            Aes256 = _aes256.IsChecked == true,
            DenyPrint = _denyPrint.IsChecked == true,
            DenyCopy = _denyCopy.IsChecked == true,
            DenyModify = _denyModify.IsChecked == true,
            DenyAnnotate = _denyAnnotate.IsChecked == true,
        };

        Close(new Result(_frontmatter, security, _openAfter.IsChecked == true, _signing));

        static string? Nn(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    }

    /// <summary>Shows the dialog and returns the export choices, or <c>null</c> if cancelled.</summary>
    public static Task<Result?> ShowAsync(
        Window owner, DocumentFrontmatter current, bool openAfterExport,
        SignDialog.Result? signing = null, bool hasSignatureBlock = false, string suggestedSigner = "") =>
        new ExportPdfDialog(current, openAfterExport, signing, hasSignatureBlock, suggestedSigner)
            .ShowDialog<Result?>(owner);
}
