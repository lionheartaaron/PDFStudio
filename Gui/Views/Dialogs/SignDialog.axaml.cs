using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Media.Imaging;
using PdfStudio.Gui.Services;
using PdfStudio.Pdf.Signing;

namespace PdfStudio.Gui.Views.Dialogs;

/// <summary>
/// The signing modal: who you're signing as, why, how it looks, and whether to timestamp it.
///
/// <para>Deliberately <i>identity-first</i>. Acrobat opens with a certificate chooser, which is
/// where most people give up; here, the first time you sign, one button mints a signing identity
/// and remembers it (see <see cref="SigningIdentityStore"/>), so every signature after that is a
/// single click. Bringing your own certificate is still one click away — it just isn't the price
/// of entry.</para>
/// </summary>
public partial class SignDialog : Window
{
    /// <summary>The signing choices.</summary>
    public sealed record Result(
        string CertificatePath,
        string? CertificatePassword,
        string? Reason,
        string? Location,
        string? Contact,
        bool Visible,
        string? TimestampUrl,
        string SignerName = "",
        bool SelfSigned = false,
        byte[]? SignatureImage = null,
        string? Thumbprint = null);

    private readonly TextBox _reason, _location, _contact, _tsaUrl, _setupName, _certPassword;
    private readonly CheckBox _visible, _useTsa;
    private readonly TextBlock _signerLabel, _signerSource, _trustNote, _placementNote, _problem;
    private readonly StackPanel _setupPanel, _passwordPanel, _installedPanel;
    private readonly Grid _identityPanel;
    private readonly Button _captureButton, _signButton;
    private readonly Border _previewBox;
    private readonly Image _preview;
    private readonly ComboBox _installedIds;

    private readonly bool _hasBlock;
    private SigningIdentity? _identity;
    private byte[]? _signatureImage;
    private IReadOnlyList<CertificateService.InstalledId> _installed = [];

    public SignDialog() : this(false, null, "") { }

    /// <param name="hasSignatureBlock">True when the document has somewhere to draw the signature.</param>
    /// <param name="signatureImage">A previously captured signature, if any.</param>
    /// <param name="suggestedName">The name to offer when setting up an identity for the first time.</param>
    /// <param name="guidedFieldCount">When &gt; 0, this is the start of a guided session that will
    /// walk that many signature field(s); the copy and button adapt to say so.</param>
    public SignDialog(bool hasSignatureBlock, byte[]? signatureImage, string suggestedName, int guidedFieldCount = 0)
    {
        AvaloniaXamlLoader.Load(this);
        _hasBlock = hasSignatureBlock;
        _signatureImage = signatureImage;

        _reason = this.FindControl<TextBox>("Reason")!;
        _location = this.FindControl<TextBox>("Location")!;
        _contact = this.FindControl<TextBox>("Contact")!;
        _tsaUrl = this.FindControl<TextBox>("TsaUrl")!;
        _setupName = this.FindControl<TextBox>("SetupName")!;
        _certPassword = this.FindControl<TextBox>("CertPassword")!;
        _visible = this.FindControl<CheckBox>("Visible")!;
        _useTsa = this.FindControl<CheckBox>("UseTsa")!;
        _signerLabel = this.FindControl<TextBlock>("SignerLabel")!;
        _signerSource = this.FindControl<TextBlock>("SignerSource")!;
        _trustNote = this.FindControl<TextBlock>("TrustNote")!;
        _placementNote = this.FindControl<TextBlock>("PlacementNote")!;
        _problem = this.FindControl<TextBlock>("Problem")!;
        _setupPanel = this.FindControl<StackPanel>("SetupPanel")!;
        _passwordPanel = this.FindControl<StackPanel>("PasswordPanel")!;
        _installedPanel = this.FindControl<StackPanel>("InstalledPanel")!;
        _installedIds = this.FindControl<ComboBox>("InstalledIds")!;
        _identityPanel = this.FindControl<Grid>("IdentityPanel")!;
        _captureButton = this.FindControl<Button>("CaptureButton")!;
        _signButton = this.FindControl<Button>("SignButton")!;
        _previewBox = this.FindControl<Border>("SignaturePreviewBox")!;
        _preview = this.FindControl<Image>("SignaturePreview")!;

        _setupName.Text = suggestedName;

        // Guided session: this dialog only gathers who you're signing as and how; the actual
        // walk through each field happens after it closes.
        if (guidedFieldCount > 0)
        {
            _signButton.Content = "Start signing";
            Title = "Set up signing";
        }

        // Timestamp default — remembering the setting.
        _useTsa.IsChecked = App.Settings.SigningUseTimestamp;
        if (!string.IsNullOrWhiteSpace(App.Settings.SigningTimestampUrl))
            _tsaUrl.Text = App.Settings.SigningTimestampUrl;

        // Offer the digital IDs already on this computer — the same ones Acrobat signs with.
        _installed = CertificateService.ListInstalledSigningIds();
        if (_installed.Count > 0)
        {
            _installedIds.ItemsSource = _installed
                .Select(i => i.CommonName + (i.TrustedHere ? "  (trusted here)" : ""))
                .ToList();
            _installedIds.SelectedIndex = 0;
            _installedPanel.IsVisible = true;
        }

        // Be straight about what will actually be drawn.
        _placementNote.Text = guidedFieldCount > 0
            ? (guidedFieldCount == 1
                ? "Next you'll go to the signature field and place your signature there."
                : $"Next you'll walk through the document's {guidedFieldCount} signature fields, signing each one (or skipping those that aren't yours).")
            : hasSignatureBlock
                ? "The signature lands in the block you placed in the document."
                : "This document has no signature block, so the signature will be invisible — "
                + "cryptographically valid, but nothing is drawn. Insert one with Insert → Signature Block.";

        if (!hasSignatureBlock)
        {
            _visible.IsChecked = false;
            _visible.IsEnabled = false;
        }

        ShowIdentity(SigningIdentityStore.Current);
        ShowSignatureImage();
    }

    // ── Identity ──────────────────────────────────────────────────────────────────

    private void ShowIdentity(SigningIdentity? identity)
    {
        _identity = identity;

        _setupPanel.IsVisible = identity is null;
        _identityPanel.IsVisible = identity is not null;
        _passwordPanel.IsVisible = identity is { NeedsPassword: true };

        if (identity is null)
        {
            _trustNote.IsVisible = false;
            return;
        }

        _signerLabel.Text = identity.SignerName;
        _signerSource.Text = identity.IsInstalledId
            ? "Digital ID on this computer"
            : Path.GetFileName(identity.CertificatePath);

        // A digital ID the OS already trusts needs no caveat; a self-signed one does.
        if (identity.IsInstalledId && !identity.SelfSigned)
        {
            _trustNote.IsVisible = true;
            _trustNote.Text =
                "This digital ID is trusted on this computer, so your signature will show as valid here. "
                + "Others still need to trust it once (or you can use a certificate from a CA for "
                + "automatic trust everywhere).";
        }
        else if (identity.SelfSigned)
        {
            var cer = SigningIdentityStore.PublicCertificatePath;
            _trustNote.IsVisible = true;
            _trustNote.Text =
                "This identity is self-signed — the same kind Acrobat creates when you make your own "
                + "digital ID. Your signature proves the document has not been altered since you signed "
                + "it, and it is trusted on this computer. Anyone else's reader will show \"validity "
                + "unknown\" until they trust your certificate once"
                + (cer is null ? "." : $" — send them {Path.GetFileName(cer)} to import.");
        }
        else
        {
            _trustNote.IsVisible = false;
            _trustNote.Text = "";
        }
    }

    /// <summary>Mints a self-signed identity and remembers it — the one-click path.</summary>
    private void OnCreateIdentity(object? sender, RoutedEventArgs e)
    {
        try
        {
            ShowIdentity(SigningIdentityStore.Create((_setupName.Text ?? "").Trim()));
            _problem.IsVisible = false;
        }
        catch (Exception ex)
        {
            Fail(ex.Message);
        }
    }

    /// <summary>Signs with a digital ID already installed on this computer.</summary>
    private void OnUseInstalledId(object? sender, RoutedEventArgs e)
    {
        int i = _installedIds.SelectedIndex;
        if (i < 0 || i >= _installed.Count) { Fail("Pick a digital ID first."); return; }

        ShowIdentity(SigningIdentityStore.UseInstalled(_installed[i]));
        _problem.IsVisible = false;
    }

    /// <summary>The escape hatch: bring your own certificate.</summary>
    private async void OnChooseCert(object? sender, RoutedEventArgs e)
    {
        var result = await CertificateDialog.ShowAsync(this);
        if (result is null) return;

        var identity = new SigningIdentity(
            result.Path, result.SignerName, result.SelfSigned,
            NeedsPassword: !string.IsNullOrEmpty(result.Password));

        // Remember where it is — but never what unlocks it.
        SigningIdentityStore.Remember(identity);
        ShowIdentity(identity);

        // The dialog already verified this password, so carry it through this one signing.
        if (identity.NeedsPassword) _certPassword.Text = result.Password;
        _problem.IsVisible = false;
    }

    // ── Appearance ────────────────────────────────────────────────────────────────

    private async void OnCapture(object? sender, RoutedEventArgs e)
    {
        var captured = await SignatureCaptureDialog.ShowAsync(this);
        if (captured is null) return;
        _signatureImage = captured.Png;
        ShowSignatureImage();
    }

    private void ShowSignatureImage()
    {
        bool has = _signatureImage is { Length: > 0 };
        _previewBox.IsVisible = has;
        _captureButton.Content = has ? "Redraw signature…" : "Draw signature…";

        if (!has) { _preview.Source = null; return; }

        using var ms = new MemoryStream(_signatureImage!);
        _preview.Source = new Bitmap(ms);
    }

    // ── Result ────────────────────────────────────────────────────────────────────

    private void OnCancel(object? sender, RoutedEventArgs e) => Close(null);

    private void OnSign(object? sender, RoutedEventArgs e)
    {
        if (_identity is null)
        {
            Fail("Create a signing identity first — it takes one click.");
            return;
        }

        string? password = _identity.NeedsPassword ? _certPassword.Text : null;
        if (_identity.NeedsPassword && string.IsNullOrEmpty(password))
        {
            Fail("That certificate is password-protected. Enter its password to sign.");
            return;
        }

        // Load it now, so a wrong password or an expired certificate is caught here rather than
        // halfway through an export.
        try
        {
            var cert = _identity.IsInstalledId
                ? CertificateService.LoadFromStore(_identity.Thumbprint!)
                : CertificateService.LoadPfx(_identity.CertificatePath, password);
            var info = CertificateService.Describe(cert);
            if (info.Expired)
            {
                Fail($"That certificate is not valid today (valid {info.NotBefore:yyyy-MM-dd} to {info.NotAfter:yyyy-MM-dd}).");
                return;
            }
        }
        catch (Exception ex)
        {
            Fail(ex.Message);
            return;
        }

        string? tsa = null;
        if (_useTsa.IsChecked == true)
        {
            tsa = (_tsaUrl.Text ?? "").Trim();
            if (!Uri.TryCreate(tsa, UriKind.Absolute, out _))
            {
                Fail("That timestamp URL is not valid.");
                return;
            }
        }

        Close(new Result(
            CertificatePath: _identity.CertificatePath,
            CertificatePassword: password,
            Reason: Nn(_reason.Text),
            Location: Nn(_location.Text),
            Contact: Nn(_contact.Text),
            Visible: _hasBlock && _visible.IsChecked == true,
            TimestampUrl: tsa,
            SignerName: _identity.SignerName,
            SelfSigned: _identity.SelfSigned,
            SignatureImage: _signatureImage,
            Thumbprint: _identity.Thumbprint));

        static string? Nn(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    }

    private void Fail(string message)
    {
        _problem.Text = message;
        _problem.IsVisible = true;
    }

    /// <summary>Shows the dialog. Returns the signing choices, or <c>null</c> if cancelled.</summary>
    public static Task<Result?> ShowAsync(
        Window owner, bool hasSignatureBlock, byte[]? signatureImage = null, string suggestedName = "",
        int guidedFieldCount = 0) =>
        new SignDialog(hasSignatureBlock, signatureImage, suggestedName, guidedFieldCount)
            .ShowDialog<Result?>(owner);
}
