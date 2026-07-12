using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace PdfStudio.Pdf.Signing;

/// <summary>A human-readable description of a signing certificate.</summary>
public sealed record CertificateInfo(
    string Subject,
    string Issuer,
    string CommonName,
    DateTime NotBefore,
    DateTime NotAfter,
    string Thumbprint,
    bool SelfSigned,
    bool HasPrivateKey)
{
    /// <summary>True when the certificate is outside its validity window today.</summary>
    public bool Expired => DateTime.Now < NotBefore || DateTime.Now > NotAfter;
}

/// <summary>
/// Loads signing certificates from a PFX/P12 file and mints self-signed ones.
///
/// PdfSharp does the signing but has no certificate story of its own, so this fills the gap
/// using .NET's in-box X.509 support — no extra dependency, and it works offline.
/// </summary>
public static class CertificateService
{
    // Document-signing EKUs: Microsoft "Document Signing" and Adobe "Authentic Documents".
    // Acrobat looks for these when deciding whether a certificate may sign a document.
    private const string EkuMicrosoftDocumentSigning = "1.3.6.1.4.1.311.10.3.12";
    private const string EkuAdobeAuthenticDocuments = "1.2.840.113583.1.1.5";

    /// <summary>
    /// Loads a certificate (with its private key) from a .pfx/.p12 file.
    /// Throws <see cref="InvalidOperationException"/> with a friendly message on a bad
    /// password or a certificate that cannot sign.
    /// </summary>
    public static X509Certificate2 LoadPfx(string path, string? password)
    {
        if (!File.Exists(path))
            throw new InvalidOperationException($"Certificate not found: {path}");

        X509Certificate2 cert;
        try
        {
            cert = X509CertificateLoader.LoadPkcs12FromFile(
                path, password, X509KeyStorageFlags.Exportable);
        }
        catch (CryptographicException ex)
        {
            // Overwhelmingly the common cause; say so rather than leaking a CryptoException.
            throw new InvalidOperationException(
                $"Could not open the certificate — the password is probably wrong. ({ex.Message})");
        }

        if (!cert.HasPrivateKey)
            throw new InvalidOperationException(
                "That certificate has no private key, so it cannot sign. Export it as a .pfx including the private key.");

        return cert;
    }

    /// <summary>The certificate to sign with: a pre-loaded one (from the store) if given, otherwise
    /// loaded from the .pfx at <paramref name="path"/>. The one place both signers resolve a key.</summary>
    internal static X509Certificate2 Resolve(X509Certificate2? preloaded, string path, string? password) =>
        preloaded ?? LoadPfx(path, password);

    /// <summary>
    /// Creates a self-signed document-signing certificate (RSA-2048 / SHA-256).
    ///
    /// The resulting signature is cryptographically sound, but readers will show it as
    /// "not trusted" until the certificate is explicitly trusted — it is not backed by a
    /// certificate authority. Callers must say so plainly rather than imply otherwise.
    /// </summary>
    public static X509Certificate2 CreateSelfSigned(string commonName, string? email, int years)
    {
        if (string.IsNullOrWhiteSpace(commonName))
            throw new InvalidOperationException("A name is required for the certificate.");
        years = Math.Clamp(years, 1, 30);

        var subject = $"CN={Escape(commonName)}";
        if (!string.IsNullOrWhiteSpace(email))
            subject += $", E={Escape(email)}";

        using var rsa = RSA.Create(2048);
        var req = new CertificateRequest(subject, rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);

        req.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, false));
        req.CertificateExtensions.Add(new X509KeyUsageExtension(
            X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.NonRepudiation, critical: true));
        req.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
            [new Oid(EkuMicrosoftDocumentSigning), new Oid(EkuAdobeAuthenticDocuments)], critical: false));
        req.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(req.PublicKey, false));

        var now = DateTimeOffset.UtcNow;
        // Backdate a day so a fresh certificate is never "not yet valid" on a skewed clock.
        using var made = req.CreateSelfSigned(now.AddDays(-1), now.AddYears(years));

        // Round-trip through a PFX so the returned instance owns a persistable private key.
        var pfx = made.Export(X509ContentType.Pfx);
        return X509CertificateLoader.LoadPkcs12(pfx, null, X509KeyStorageFlags.Exportable);

        static string Escape(string s) => s.Replace("\\", "\\\\").Replace(",", "\\,").Replace("=", "\\=");
    }

    /// <summary>Writes the certificate (with private key) to a .pfx file.</summary>
    public static void ExportPfx(X509Certificate2 cert, string path, string? password)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllBytes(path, cert.Export(X509ContentType.Pfx, password));
    }

    /// <summary>
    /// Writes the <b>public</b> certificate (no private key) to a <c>.cer</c> file — the thing you
    /// send to someone so they can trust your signature.
    ///
    /// <para>This is how self-signed trust actually works, and it is exactly what Acrobat does: a
    /// recipient imports this file into their trusted identities (once), after which your signature
    /// shows as valid for them. The private key never leaves your machine — a <c>.cer</c> carries
    /// only the public half, so it is safe to share.</para>
    /// </summary>
    public static void ExportPublicCertificate(X509Certificate2 cert, string path)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        // DER-encoded X.509 — the format Acrobat's "import certificate" and Windows both accept.
        File.WriteAllBytes(path, cert.Export(X509ContentType.Cert));
    }

    /// <summary>
    /// Installs the certificate's public half into the current user's <b>Trusted Root</b> store,
    /// so this computer trusts signatures made with it. Returns false if the OS declined (the user
    /// cancelled the confirmation prompt Windows shows, or the platform has no such store).
    ///
    /// <para>This makes <em>your own</em> machine — and Acrobat, when it is set to trust Windows
    /// roots — validate the signature. It does nothing for anyone else's machine; for that, send
    /// them the <c>.cer</c> from <see cref="ExportPublicCertificate"/>.</para>
    /// </summary>
    public static bool InstallToTrustedRoot(X509Certificate2 cert)
    {
        try
        {
            // Store only the public half — a trust anchor must never carry a private key.
            using var pub = X509CertificateLoader.LoadCertificate(cert.Export(X509ContentType.Cert));
            using var store = new X509Store(StoreName.Root, StoreLocation.CurrentUser);
            store.Open(OpenFlags.ReadWrite);
            if (!store.Certificates.Contains(pub)) store.Add(pub);
            store.Close();
            return true;
        }
        catch
        {
            // Adding to the Root store raises a Windows confirmation dialog; a decline throws.
            return false;
        }
    }

    /// <summary>
    /// Whether this certificate chains to a root this computer already trusts — the honest answer
    /// to "will a reader show a green check?". A self-signed certificate returns false until it has
    /// been trusted (e.g. via <see cref="InstallToTrustedRoot"/>); a certificate from a real CA
    /// returns true.
    /// </summary>
    public static bool IsTrustedOnThisMachine(X509Certificate2 cert)
    {
        try
        {
            using var chain = new X509Chain();
            chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
            chain.ChainPolicy.VerificationFlags = X509VerificationFlags.NoFlag;
            return chain.Build(cert);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Summarizes a certificate for display.</summary>
    public static CertificateInfo Describe(X509Certificate2 cert) => new(
        Subject: cert.Subject,
        Issuer: cert.Issuer,
        CommonName: CommonNameOf(cert),
        NotBefore: cert.NotBefore,
        NotAfter: cert.NotAfter,
        Thumbprint: cert.Thumbprint,
        SelfSigned: string.Equals(cert.Subject, cert.Issuer, StringComparison.Ordinal),
        HasPrivateKey: cert.HasPrivateKey);

    /// <summary>The certificate's CN, falling back to the whole subject.</summary>
    public static string CommonNameOf(X509Certificate2 cert)
    {
        var cn = cert.GetNameInfo(X509NameType.SimpleName, forIssuer: false);
        return string.IsNullOrWhiteSpace(cn) ? cert.Subject : cn;
    }

    // ── Digital IDs already installed on this computer ────────────────────────────────

    /// <summary>A signing identity that already lives in the Windows certificate store.</summary>
    /// <param name="CommonName">The display name.</param>
    /// <param name="Thumbprint">Its SHA-1 thumbprint — how we find it again to sign.</param>
    /// <param name="NotAfter">When it expires.</param>
    /// <param name="TrustedHere">True if it chains to a root this computer trusts.</param>
    public sealed record InstalledId(string CommonName, string Thumbprint, DateTime NotAfter, bool TrustedHere);

    /// <summary>
    /// The usable signing IDs already in the current user's personal certificate store — the same
    /// digital IDs Acrobat can sign with. Signing with one of these is the closest thing to "it
    /// just works and is trusted": if this machine (and its Acrobat) already trusts the ID, the
    /// signature shows as valid with no extra setup. Only certificates with a usable private key
    /// and a current validity window are returned.
    /// </summary>
    public static IReadOnlyList<InstalledId> ListInstalledSigningIds()
    {
        var ids = new List<InstalledId>();
        try
        {
            using var store = new X509Store(StoreName.My, StoreLocation.CurrentUser);
            store.Open(OpenFlags.ReadOnly);
            var now = DateTime.Now;

            foreach (var cert in store.Certificates)
            {
                if (!cert.HasPrivateKey) continue;
                if (now < cert.NotBefore || now > cert.NotAfter) continue;
                if (!CanSign(cert)) continue;

                ids.Add(new InstalledId(
                    CommonNameOf(cert), cert.Thumbprint, cert.NotAfter, IsTrustedOnThisMachine(cert)));
            }
        }
        catch { /* no store, or access denied — just report none */ }

        // Trusted ones first (they give the best result), then by name.
        return ids
            .OrderByDescending(i => i.TrustedHere)
            .ThenBy(i => i.CommonName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// Loads a signing certificate (with its private key) from the current user's store by
    /// thumbprint. Throws a friendly message if it is gone or has no usable key.
    /// </summary>
    public static X509Certificate2 LoadFromStore(string thumbprint)
    {
        string wanted = new(thumbprint.Where(Uri.IsHexDigit).ToArray());

        using var store = new X509Store(StoreName.My, StoreLocation.CurrentUser);
        store.Open(OpenFlags.ReadOnly);

        foreach (var cert in store.Certificates)
        {
            if (!string.Equals(cert.Thumbprint, wanted, StringComparison.OrdinalIgnoreCase)) continue;
            if (!cert.HasPrivateKey)
                throw new InvalidOperationException(
                    "That digital ID has no private key available, so it cannot sign.");
            return cert;
        }

        throw new InvalidOperationException(
            "That digital ID is no longer installed on this computer.");
    }

    /// <summary>True when a certificate's key usage / EKU permit document signing (or say nothing,
    /// which by convention allows it).</summary>
    private static bool CanSign(X509Certificate2 cert)
    {
        foreach (var ext in cert.Extensions)
        {
            if (ext is X509KeyUsageExtension ku &&
                ku.KeyUsages != X509KeyUsageFlags.None &&
                !ku.KeyUsages.HasFlag(X509KeyUsageFlags.DigitalSignature) &&
                !ku.KeyUsages.HasFlag(X509KeyUsageFlags.NonRepudiation))
                return false;   // explicitly not a signing key (e.g. an encryption-only cert)
        }
        return true;
    }
}
