using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using PdfStudio.Gui.Services;
using PdfStudio.Pdf.Signing;

namespace PdfStudio.Gui.Views.Dialogs;

/// <summary>
/// Chooses the certificate to sign with: an existing .pfx, or a freshly minted self-signed one.
/// Returns a path + password (rather than the key material itself) so the signing service
/// loads it once, at the moment it is needed.
/// </summary>
public partial class CertificateDialog : Window
{
    /// <summary>The chosen certificate.</summary>
    public sealed record Result(string Path, string? Password, bool SelfSigned, string SignerName);

    private readonly TabControl _tabs;
    private readonly TextBox _pfxPath, _pfxPassword, _newName, _newEmail, _newPassword, _newYears;
    private readonly TextBlock _problem;

    public CertificateDialog()
    {
        AvaloniaXamlLoader.Load(this);

        _tabs = this.FindControl<TabControl>("Tabs")!;
        _pfxPath = this.FindControl<TextBox>("PfxPath")!;
        _pfxPassword = this.FindControl<TextBox>("PfxPassword")!;
        _newName = this.FindControl<TextBox>("NewName")!;
        _newEmail = this.FindControl<TextBox>("NewEmail")!;
        _newPassword = this.FindControl<TextBox>("NewPassword")!;
        _newYears = this.FindControl<TextBox>("NewYears")!;
        _problem = this.FindControl<TextBlock>("Problem")!;
    }

    private async void OnBrowse(object? sender, RoutedEventArgs e)
    {
        var path = await FilePicker.OpenFileAsync("Choose a certificate", FilePicker.Certificates);
        if (path is not null) _pfxPath.Text = path;
    }

    private void OnCancel(object? sender, RoutedEventArgs e) => Close(null);

    private void OnConfirm(object? sender, RoutedEventArgs e)
    {
        try
        {
            Close(_tabs.SelectedIndex == 0 ? UseExisting() : CreateNew());
        }
        catch (Exception ex)
        {
            // Wrong password, no private key, unwritable path — show it, don't close.
            _problem.Text = ex.Message;
            _problem.IsVisible = true;
        }
    }

    private Result UseExisting()
    {
        var path = (_pfxPath.Text ?? "").Trim().Trim('"');
        if (string.IsNullOrEmpty(path))
            throw new InvalidOperationException("Choose a certificate file.");

        var pw = string.IsNullOrEmpty(_pfxPassword.Text) ? null : _pfxPassword.Text;

        // Load it now so a bad password is caught here, not midway through signing.
        var cert = CertificateService.LoadPfx(path, pw);
        var info = CertificateService.Describe(cert);
        if (info.Expired)
            throw new InvalidOperationException(
                $"That certificate is not valid today (valid {info.NotBefore:yyyy-MM-dd} to {info.NotAfter:yyyy-MM-dd}).");

        return new Result(path, pw, info.SelfSigned, info.CommonName);
    }

    private Result CreateNew()
    {
        var name = (_newName.Text ?? "").Trim();
        if (string.IsNullOrEmpty(name))
            throw new InvalidOperationException("Enter the name you want to sign as.");

        if (!int.TryParse(_newYears.Text, out int years) || years < 1)
            throw new InvalidOperationException("Validity must be a whole number of years.");

        var pw = string.IsNullOrEmpty(_newPassword.Text) ? null : _newPassword.Text;
        var email = string.IsNullOrWhiteSpace(_newEmail.Text) ? null : _newEmail.Text!.Trim();

        var cert = CertificateService.CreateSelfSigned(name, email, years);

        // Persist it next to the app's config so it can be reused, and so signing can reload it.
        var dir = Path.Combine(AppSettings.ConfigDirectory, "Certificates");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, $"{Slug(name)}.pfx");
        CertificateService.ExportPfx(cert, path, pw);

        return new Result(path, pw, SelfSigned: true, SignerName: CertificateService.CommonNameOf(cert));
    }

    private static string Slug(string s)
    {
        var slug = new string(s.Trim().ToLowerInvariant()
            .Select(ch => char.IsLetterOrDigit(ch) ? ch : '-').ToArray()).Trim('-');
        while (slug.Contains("--")) slug = slug.Replace("--", "-");
        return string.IsNullOrEmpty(slug) ? "signing-certificate" : slug;
    }

    /// <summary>Shows the dialog. Returns the certificate, or <c>null</c> if cancelled.</summary>
    public static Task<Result?> ShowAsync(Window owner) =>
        new CertificateDialog().ShowDialog<Result?>(owner);
}
