using System.Text.Json;
using System.Text.Json.Serialization;

namespace PdfStudio.Gui.Services;

public enum AppTheme { System, Light, Dark }

/// <summary>
/// User preferences for the desktop UI, persisted as JSON under
/// <c>%APPDATA%/PDFStudio/settings.json</c>. Loaded once at startup.
/// </summary>
public sealed class AppSettings
{
    public AppTheme Theme { get; set; } = AppTheme.System;

    /// <summary>Where exports default to. Empty means "alongside the source / prompt".</summary>
    public string DefaultOutputFolder { get; set; } = "";

    /// <summary>Default author stamped into new documents' metadata.</summary>
    public string DefaultAuthor { get; set; } = "";

    /// <summary>Default page size for image → PDF conversion (A4, Letter, Legal, A3, A5, Fit).</summary>
    public string DefaultImagePageSize { get; set; } = "A4";

    /// <summary>Seconds of idle typing before the Author preview re-renders.</summary>
    public double PreviewDebounceSeconds { get; set; } = 3.0;

    /// <summary>Re-render the Author preview automatically as you type.</summary>
    public bool AutoPreview { get; set; } = true;

    /// <summary>Soft-wrap long lines in the Author editor instead of scrolling horizontally.</summary>
    public bool AuthorWordWrap { get; set; } = true;

    /// <summary>Open the exported PDF in the system viewer after an Author export. Remembers
    /// the choice made in the Export dialog.</summary>
    public bool AuthorOpenAfterExport { get; set; }

    /// <summary>Show the raw YAML frontmatter block at the top of the Author editor. Off by
    /// default: frontmatter is configured through the Document menu's modals and kept out of
    /// the editor. Turn it on to view and hand-edit the raw <c>---</c> block.</summary>
    public bool ShowFrontmatterInEditor { get; set; }

    /// <summary>Raised when <see cref="ShowFrontmatterInEditor"/> is toggled, so an open Author
    /// editor can show or hide the frontmatter block immediately (rather than on next reload).</summary>
    public static event Action? FrontmatterVisibilityChanged;

    /// <summary>Signals subscribers that <see cref="ShowFrontmatterInEditor"/> changed.</summary>
    public static void NotifyFrontmatterVisibilityChanged() => FrontmatterVisibilityChanged?.Invoke();

    /// <summary>
    /// True once the first-run welcome dialog has been shown. Gates the one-time
    /// "load the example or start blank?" prompt so it only appears on the very first launch.
    /// </summary>
    public bool HasSeenWelcome { get; set; }

    // ── Signing identity (see SigningIdentityStore) ───────────────────────────────
    // Remembered so signing is one click rather than a certificate hunt. Only the *path* is
    // stored — a password, if the certificate has one, is never written to disk.

    /// <summary>Path to the certificate the user signs with. Empty means "none set up yet".</summary>
    public string SigningCertificatePath { get; set; } = "";

    /// <summary>The name on that certificate, shown in the UI so signing reads as an identity.</summary>
    public string SigningSignerName { get; set; } = "";

    /// <summary>True when the identity is one this app minted (so we can be honest about trust).</summary>
    public bool SigningSelfSigned { get; set; }

    /// <summary>True for an imported certificate that is password-protected — we ask each time
    /// rather than storing the password.</summary>
    public bool SigningNeedsPassword { get; set; }

    /// <summary>Thumbprint of a Windows-store digital ID used as the signing identity, if that is
    /// how signing is set up (rather than a certificate file). Empty otherwise.</summary>
    public string SigningThumbprint { get; set; } = "";

    /// <summary>
    /// Add a trusted RFC-3161 timestamp when signing. <b>Off by default</b>, matching a fresh
    /// Acrobat install, which does not timestamp until you configure a server. A timestamp proves
    /// <i>when</i> the document was signed and keeps the signature valid after the certificate
    /// expires (long-term validation) — but it needs the internet, and it does <b>not</b> make a
    /// self-signed signer "trusted"; that is a separate thing (trusting the certificate — see the
    /// note on signing in the README). Turn it on for documents meant to last years.
    /// </summary>
    public bool SigningUseTimestamp { get; set; }

    /// <summary>The RFC-3161 Time Stamping Authority to use. A free, widely-trusted public TSA by
    /// default; override with your own. Ignored when <see cref="SigningUseTimestamp"/> is off.</summary>
    public string SigningTimestampUrl { get; set; } = "http://timestamp.digicert.com";

    // ── Persistence ──────────────────────────────────────────────────────────────

    [JsonIgnore]
    public static string ConfigDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PDFStudio");

    [JsonIgnore]
    private static string ConfigPath => Path.Combine(ConfigDirectory, "settings.json");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(ConfigPath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(ConfigPath), JsonOptions)
                       ?? new AppSettings();
        }
        catch { /* corrupt or unreadable — fall back to defaults */ }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(ConfigDirectory);
            File.WriteAllText(ConfigPath, JsonSerializer.Serialize(this, JsonOptions));
        }
        catch { /* best-effort; a failed save shouldn't crash the UI */ }
    }
}
