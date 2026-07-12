namespace PdfStudio.Gui.Services;

/// <summary>
/// Remembers the user's captured signature image (drawn, typed, or an uploaded picture) across
/// app restarts, so it doesn't need recapturing every session — the same "set up once, reuse
/// forever" model <see cref="SigningIdentityStore"/> applies to the certificate itself.
/// </summary>
public static class SignatureStore
{
    private static string StorePath => Path.Combine(AppSettings.ConfigDirectory, "signature.png");

    /// <summary>The remembered signature image (PNG bytes), or null if none has been captured yet,
    /// or the stored file has since gone missing/unreadable.</summary>
    public static byte[]? Load()
    {
        try { return File.Exists(StorePath) ? File.ReadAllBytes(StorePath) : null; }
        catch { return null; }
    }

    public static void Save(byte[] png)
    {
        try
        {
            Directory.CreateDirectory(AppSettings.ConfigDirectory);
            File.WriteAllBytes(StorePath, png);
        }
        catch { /* best-effort; a failed save shouldn't crash the UI */ }
    }

    /// <summary>Forgets the remembered signature — used when the user replaces it or wants a
    /// clean slate. The in-memory capture for the current session is left alone.</summary>
    public static void Clear()
    {
        try { if (File.Exists(StorePath)) File.Delete(StorePath); }
        catch { /* best-effort */ }
    }
}
