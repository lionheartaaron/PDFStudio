using PdfSharp.Pdf;

namespace PdfStudio.Pdf;

/// <summary>Options for encrypting a document. A denied permission is one the reader cannot do.</summary>
internal sealed class ProtectOptions
{
    public string? UserPassword;
    public string? OwnerPassword;
    public bool Aes256;

    public bool DenyPrint;
    public bool DenyHighResPrint;
    public bool DenyCopy;
    public bool DenyModify;
    public bool DenyAnnotate;
    public bool DenyForms;
    public bool DenyAssemble;
}

/// <summary>Encrypts (password-protects) and decrypts PDF documents.</summary>
public static class PdfSecurityService
{
    /// <summary>
    /// Encrypts a Modify-mode document with the given passwords and permissions,
    /// then saves it. AES-128 by default, AES-256 when requested.
    /// </summary>
    internal static void Protect(PdfDocument doc, ProtectOptions o, string outputPath)
    {
        var handler = doc.SecurityHandler;

        if (o.Aes256)
            handler.SetEncryptionToV5();
        else
            handler.SetEncryptionToV4UsingAES();

        if (!string.IsNullOrEmpty(o.OwnerPassword)) handler.OwnerPassword = o.OwnerPassword;
        if (!string.IsNullOrEmpty(o.UserPassword)) handler.UserPassword = o.UserPassword;

        var s = doc.SecuritySettings;
        s.PermitPrint            = !o.DenyPrint;
        s.PermitFullQualityPrint = !o.DenyHighResPrint;
        s.PermitExtractContent   = !o.DenyCopy;
        s.PermitModifyDocument   = !o.DenyModify;
        s.PermitAnnotations      = !o.DenyAnnotate;
        s.PermitFormsFill        = !o.DenyForms;
        s.PermitAssembleDocument = !o.DenyAssemble;

        doc.Save(outputPath);
    }

    /// <summary>
    /// Removes all encryption from a Modify-mode document (which must have been
    /// opened with a sufficient password) and saves the plaintext result.
    /// </summary>
    public static void Unlock(PdfDocument doc, string outputPath)
    {
        doc.SecurityHandler.SetEncryptionToNoneAndResetPasswords();
        doc.Save(outputPath);
    }
}
