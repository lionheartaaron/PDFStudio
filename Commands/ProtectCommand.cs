using Spectre.Console;
using PdfStudio.App;
using PdfStudio.Pdf;

namespace PdfStudio.Commands;

/// <summary>Encrypts (password-protects) a PDF with granular permissions.</summary>
internal static class ProtectCommand
{
    public static int RunAsync(string[] args)
    {
        var r = new ArgReader(args);
        if (r.WantsHelp) { PrintHelp(); return 0; }

        bool yes = r.Has("-y", "--yes");
        bool interactive = !yes;
        var currentPassword = r.Get("-p", "--password");
        var output = r.Get("-o", "--output");
        bool inPlace = r.Has("-i", "--in-place");

        var opts = new ProtectOptions
        {
            OwnerPassword    = r.Get("--owner"),
            UserPassword     = r.Get("--user"),
            Aes256           = r.Has("--aes256"),
            DenyPrint        = r.Has("--no-print"),
            DenyHighResPrint = r.Has("--no-highres-print"),
            DenyCopy         = r.Has("--no-copy"),
            DenyModify       = r.Has("--no-modify"),
            DenyAnnotate     = r.Has("--no-annotate"),
            DenyForms        = r.Has("--no-forms"),
            DenyAssemble     = r.Has("--no-assemble"),
        };

        var pos = r.Positionals();
        var input = Theme.ResolveInputPdf(pos.Count > 0 ? pos[0] : null, interactive);
        if (input is null) return 1;

        Theme.Heading($"Protect · {Path.GetFileName(input)}");
        AnsiConsole.WriteLine();

        // A password is required to encrypt meaningfully.
        if (string.IsNullOrEmpty(opts.OwnerPassword) && string.IsNullOrEmpty(opts.UserPassword))
        {
            if (!interactive)
            {
                AnsiConsole.MarkupLine("[red]✘ Provide --owner and/or --user to set a password.[/]");
                return 1;
            }
            opts.OwnerPassword = Theme.SecretPrompt("Owner password (full control):");
            opts.UserPassword = Theme.SecretPrompt("User password to open (optional):", allowEmpty: true);
            if (string.IsNullOrEmpty(opts.UserPassword)) opts.UserPassword = null;
        }

        using var doc = PdfDocumentAccess.TryOpenForEdit(input, currentPassword, interactive);
        if (doc is null) return 1;

        var outPath = PdfDocumentAccess.ResolveOutput(input, output, inPlace, "protected", yes, interactive);
        if (outPath is null) { AnsiConsole.MarkupLine("[yellow]Cancelled.[/]"); return 1; }

        PdfSecurityService.Protect(doc, opts, outPath);

        var denied = new[]
        {
            (opts.DenyPrint, "print"), (opts.DenyHighResPrint, "high-res print"), (opts.DenyCopy, "copy"),
            (opts.DenyModify, "modify"), (opts.DenyAnnotate, "annotate"), (opts.DenyForms, "forms"),
            (opts.DenyAssemble, "assemble"),
        }.Where(d => d.Item1).Select(d => d.Item2).ToList();

        Theme.Success("PDF encrypted",
            ("Cipher", opts.Aes256 ? "AES-256" : "AES-128"),
            ("Owner password", string.IsNullOrEmpty(opts.OwnerPassword) ? "[dim]—[/]" : "set"),
            ("User password", string.IsNullOrEmpty(opts.UserPassword) ? "[dim]none (opens freely)[/]" : "set"),
            ("Denied", denied.Count == 0 ? "[dim]nothing[/]" : Markup.Escape(string.Join(", ", denied))),
            ("Output", $"[{Theme.Accent} bold]{Markup.Escape(outPath)}[/]"));
        return 0;
    }

    public static void PrintHelp()
    {
        AnsiConsole.MarkupLine($"[{Theme.Accent} bold]pdfstudio protect[/] — encrypt a PDF (aka encrypt, lock)");
        AnsiConsole.WriteLine();
        AnsiConsole.MarkupLine("[bold]Usage:[/]  pdfstudio protect <file.pdf> --owner <pw> [[--user <pw>]]");
        AnsiConsole.MarkupLine("[bold]Passwords:[/]");
        AnsiConsole.MarkupLine("  --owner <pw>   Owner password (full control / change permissions)");
        AnsiConsole.MarkupLine("  --user <pw>    User password required to open (optional)");
        AnsiConsole.MarkupLine("  --aes256       Use AES-256 (PDF 2.0) instead of AES-128");
        AnsiConsole.MarkupLine("[bold]Deny permissions:[/]");
        AnsiConsole.MarkupLine("  --no-print --no-highres-print --no-copy --no-modify");
        AnsiConsole.MarkupLine("  --no-annotate --no-forms --no-assemble");
        AnsiConsole.MarkupLine("[bold]Output:[/]");
        AnsiConsole.MarkupLine("  -o, --output <path>   Write here (default: \"<name> (protected).pdf\")");
        AnsiConsole.MarkupLine("  -i, --in-place        Overwrite the original");
    }
}
