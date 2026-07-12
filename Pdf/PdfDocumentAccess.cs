using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using Spectre.Console;
using PdfStudio.App;

namespace PdfStudio.Pdf;

/// <summary>
/// Centralizes opening PDFs (transparently handling password-protected files)
/// and resolving output paths for the editing commands.
/// </summary>
internal static class PdfDocumentAccess
{
    /// <summary>As <see cref="TryOpenForEdit(string,string?,bool,out bool)"/>, discarding the encryption flag.</summary>
    public static PdfDocument? TryOpenForEdit(string path, string? password, bool interactive) =>
        TryOpenForEdit(path, password, interactive, out _);

    /// <summary>As <see cref="TryOpenForImport(string,string?,bool,out bool)"/>, discarding the encryption flag.</summary>
    public static PdfDocument? TryOpenForImport(string path, string? password, bool interactive) =>
        TryOpenForImport(path, password, interactive, out _);

    /// <summary>
    /// Opens a document for in-place editing (Modify mode — required for drawing / metadata /
    /// security). Prints a friendly error and returns <c>null</c> on failure.
    /// <paramref name="wasEncrypted"/> reports whether the file on disk required a password.
    /// </summary>
    public static PdfDocument? TryOpenForEdit(string path, string? password, bool interactive, out bool wasEncrypted) =>
        Try(path, PdfDocumentOpenMode.Modify, password, interactive, out wasEncrypted);

    /// <summary>
    /// Opens a document for importing pages into another (split/extract/merge/reorder/nup) or for
    /// inspection. Prints a friendly error and returns <c>null</c> on failure.
    /// </summary>
    public static PdfDocument? TryOpenForImport(string path, string? password, bool interactive, out bool wasEncrypted) =>
        Try(path, PdfDocumentOpenMode.Import, password, interactive, out wasEncrypted);

    private static PdfDocument? Try(
        string path, PdfDocumentOpenMode mode, string? password, bool interactive, out bool wasEncrypted)
    {
        try
        {
            return Open(path, mode, password, interactive, out wasEncrypted);
        }
        catch (Exception ex)
        {
            wasEncrypted = false;
            AnsiConsole.MarkupLine($"[red]✘ Could not open[/] {Markup.Escape(Path.GetFileName(path))}: {Markup.Escape(ex.Message)}");
            return null;
        }
    }

    private static PdfDocument Open(
        string path, PdfDocumentOpenMode mode, string? password, bool interactive, out bool wasEncrypted)
    {
        bool triedProvided = false;
        bool encrypted = false;   // PdfSharp only invokes the provider for encrypted files.

        void Provider(PdfPasswordProviderArgs args)
        {
            encrypted = true;

            // First attempt: use a password supplied on the command line.
            if (!triedProvided && !string.IsNullOrEmpty(password))
            {
                triedProvided = true;
                args.Password = password;
                return;
            }

            // Otherwise prompt (unless running non-interactively).
            if (interactive)
            {
                var pw = Theme.SecretPrompt($"Password for {Path.GetFileName(path)}:", allowEmpty: true);
                if (string.IsNullOrEmpty(pw)) { args.Abort = true; return; }
                args.Password = pw;
                return;
            }

            args.Abort = true;
        }

        var doc = PdfReader.Open(path, mode, Provider);
        wasEncrypted = encrypted;
        return doc;
    }

    /// <summary>
    /// Decides where an editing command should write, and ensures the directory exists.
    /// Priority: explicit <c>-o</c> path → <c>--in-place</c> (overwrite the input) →
    /// a non-destructive sibling <c>"&lt;name&gt; (&lt;suffix&gt;).pdf"</c>.
    /// Returns <c>null</c> if the user declines an in-place overwrite.
    /// </summary>
    public static string? ResolveOutput(
        string input, string? explicitOut, bool inPlace, string suffix, bool assumeYes, bool interactive)
    {
        string target;
        if (!string.IsNullOrWhiteSpace(explicitOut))
        {
            target = Theme.CleanPath(explicitOut);
        }
        else if (inPlace)
        {
            if (!assumeYes && interactive &&
                !AnsiConsole.Confirm($"[yellow]Overwrite the original[/] {Markup.Escape(Path.GetFileName(input))}?"))
                return null;
            target = input;
        }
        else
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(input)) ?? Directory.GetCurrentDirectory();
            var name = Path.GetFileNameWithoutExtension(input);
            target = Path.Combine(dir, $"{name} ({suffix}).pdf");
        }

        var full = Path.GetFullPath(target);
        var outDir = Path.GetDirectoryName(full);
        if (!string.IsNullOrEmpty(outDir))
            Directory.CreateDirectory(outDir);
        return full;
    }

    /// <summary>Human-friendly file size, e.g. "1.4 MB".</summary>
    public static string FormatSize(long bytes) => bytes switch
    {
        >= 1024 * 1024 => $"{bytes / (1024.0 * 1024.0):F1} MB",
        >= 1024        => $"{bytes / 1024.0:F1} KB",
        _              => $"{bytes} B",
    };
}
