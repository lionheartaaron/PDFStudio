using PdfStudio.Pdf.Signing;

namespace PdfStudio.Gui.Services;

/// <summary>The certificate the user signs with, as the UI thinks of it: a person, not a file.</summary>
/// <param name="CertificatePath">Where the key lives (empty for a Windows-store ID — see <paramref name="Thumbprint"/>).</param>
/// <param name="SignerName">The name on the certificate.</param>
/// <param name="SelfSigned">True for an identity this app minted — valid, but not vouched for by anyone.</param>
/// <param name="NeedsPassword">True when the file is password-protected, so we must ask before signing.</param>
/// <param name="Thumbprint">Set when this is a digital ID already installed in the Windows certificate
/// store (the same IDs Acrobat signs with). Signing loads it from the store by this thumbprint,
/// so its private key never leaves where the OS keeps it.</param>
public sealed record SigningIdentity(
    string CertificatePath, string SignerName, bool SelfSigned, bool NeedsPassword,
    string? Thumbprint = null)
{
    /// <summary>True when the identity is a digital ID installed on this computer.</summary>
    public bool IsInstalledId => !string.IsNullOrEmpty(Thumbprint);
}

/// <summary>
/// Remembers who the user signs as, so signing is one click instead of a certificate hunt.
///
/// <para>Acrobat makes you find, pick and unlock a certificate before it will sign anything. That
/// is the single biggest reason people never sign a PDF at all. Here the app mints a signing
/// identity on first use and reuses it forever after; importing a real certificate stays available
/// for people who have one, but it is the exception, not the toll gate.</para>
///
/// <para><b>The honest trade-off.</b> An identity minted here is stored <i>without a password</i> —
/// that is precisely what allows one-click signing, and it means anyone who can read your Windows
/// user profile could sign as you. It is the same trust model as a browser's saved passwords, and
/// it is stated plainly in the signing dialog and the README. An <i>imported</i> certificate keeps
/// its password: we remember where it is, never what unlocks it, and ask each time you sign.</para>
/// </summary>
public static class SigningIdentityStore
{
    /// <summary>Where minted identities are kept.</summary>
    public static string Directory => Path.Combine(AppSettings.ConfigDirectory, "Certificates");

    /// <summary>The remembered identity, or null if signing has never been set up. Returns null
    /// (and forgets) if the certificate file has since been moved or deleted.</summary>
    public static SigningIdentity? Current
    {
        get
        {
            var s = App.Settings;

            // A Windows-store digital ID: remembered by thumbprint, not a file.
            if (!string.IsNullOrWhiteSpace(s.SigningThumbprint))
                return new SigningIdentity(
                    "", s.SigningSignerName, s.SigningSelfSigned, NeedsPassword: false, s.SigningThumbprint);

            if (string.IsNullOrWhiteSpace(s.SigningCertificatePath)) return null;

            if (!File.Exists(s.SigningCertificatePath))
            {
                Forget();   // the file is gone; don't offer an identity we can't honour
                return null;
            }

            return new SigningIdentity(
                s.SigningCertificatePath, s.SigningSignerName, s.SigningSelfSigned, s.SigningNeedsPassword);
        }
    }

    /// <summary>
    /// Mints a self-signed signing identity for <paramref name="name"/> and remembers it.
    /// Stored without a password so signing stays one click — see the note on this class.
    ///
    /// <para>Also drops a public <c>.cer</c> next to the key (the file you send someone so they can
    /// trust your signature — see <see cref="PublicCertificatePath"/>) and, when
    /// <paramref name="trustOnThisMachine"/> is set, installs the certificate into this computer's
    /// trust store so your own reader shows the signature as valid straight away. That install
    /// raises the standard Windows confirmation; declining it is fine and changes nothing else.</para>
    /// </summary>
    public static SigningIdentity Create(
        string name, string? email = null, int years = 5, bool trustOnThisMachine = true)
    {
        name = name.Trim();
        if (string.IsNullOrEmpty(name))
            throw new InvalidOperationException("Enter the name you want to sign as.");

        var cert = CertificateService.CreateSelfSigned(name, email, years);

        System.IO.Directory.CreateDirectory(Directory);
        var path = UniquePath(Path.Combine(Directory, $"{Slug(name)}.pfx"));
        CertificateService.ExportPfx(cert, path, null);
        CertificateService.ExportPublicCertificate(cert, Path.ChangeExtension(path, ".cer"));

        if (trustOnThisMachine) CertificateService.InstallToTrustedRoot(cert);

        var identity = new SigningIdentity(
            path, CertificateService.CommonNameOf(cert), SelfSigned: true, NeedsPassword: false);
        Remember(identity);
        return identity;
    }

    /// <summary>The shareable public certificate that sits beside a minted identity's key, or null
    /// if there isn't one (e.g. an imported certificate). Sending this to someone lets them trust
    /// your signature — the same one-time step Acrobat's self-signed IDs require.</summary>
    public static string? PublicCertificatePath
    {
        get
        {
            if (Current is not { CertificatePath: var pfx }) return null;
            var cer = Path.ChangeExtension(pfx, ".cer");
            return File.Exists(cer) ? cer : null;
        }
    }

    /// <summary>
    /// Adopts a digital ID already installed on this computer as the signing identity — the same
    /// IDs Acrobat uses. If the OS already trusts it, signatures made with it show as valid with no
    /// further setup, which is the closest thing to "it just works".
    /// </summary>
    public static SigningIdentity UseInstalled(CertificateService.InstalledId id)
    {
        var identity = new SigningIdentity(
            "", id.CommonName, SelfSigned: !id.TrustedHere, NeedsPassword: false, id.Thumbprint);
        Remember(identity);
        return identity;
    }

    /// <summary>Adopts an identity (a freshly minted one, a certificate the user imported, or a
    /// digital ID already on this computer).</summary>
    public static void Remember(SigningIdentity identity)
    {
        var s = App.Settings;
        s.SigningCertificatePath = identity.CertificatePath;
        s.SigningSignerName = identity.SignerName;
        s.SigningSelfSigned = identity.SelfSigned;
        s.SigningNeedsPassword = identity.NeedsPassword;
        s.SigningThumbprint = identity.Thumbprint ?? "";
        s.Save();
    }

    /// <summary>Forgets the remembered identity. The certificate file itself is left alone.</summary>
    public static void Forget()
    {
        var s = App.Settings;
        s.SigningCertificatePath = "";
        s.SigningSignerName = "";
        s.SigningSelfSigned = false;
        s.SigningNeedsPassword = false;
        s.SigningThumbprint = "";
        s.Save();
    }

    /// <summary>The name to offer when setting signing up for the first time: the document's own
    /// author, else the configured default author, else the Windows account name.</summary>
    public static string SuggestName(string? documentAuthor = null)
    {
        if (!string.IsNullOrWhiteSpace(documentAuthor)) return documentAuthor.Trim();
        if (!string.IsNullOrWhiteSpace(App.Settings.DefaultAuthor)) return App.Settings.DefaultAuthor.Trim();
        return string.IsNullOrWhiteSpace(Environment.UserName) ? "" : Environment.UserName;
    }

    // Never overwrite an existing key file — a second "Aaron Lionheart" identity gets its own.
    private static string UniquePath(string path)
    {
        if (!File.Exists(path)) return path;

        string dir = Path.GetDirectoryName(path)!;
        string stem = Path.GetFileNameWithoutExtension(path);
        for (int i = 2; ; i++)
        {
            var candidate = Path.Combine(dir, $"{stem}-{i}.pfx");
            if (!File.Exists(candidate)) return candidate;
        }
    }

    private static string Slug(string s)
    {
        var slug = new string(s.Trim().ToLowerInvariant()
            .Select(ch => char.IsLetterOrDigit(ch) ? ch : '-').ToArray()).Trim('-');
        while (slug.Contains("--")) slug = slug.Replace("--", "-");
        return string.IsNullOrEmpty(slug) ? "signing-identity" : slug;
    }
}
