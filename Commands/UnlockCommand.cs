using Spectre.Console;
using PdfStudio.App;
using PdfStudio.Pdf;

namespace PdfStudio.Commands;

/// <summary>Removes encryption from a PDF the user can open (aka decrypt).</summary>
internal static class UnlockCommand
{
    public static int RunAsync(string[] args)
    {
        var r = new ArgReader(args);
        if (r.WantsHelp) { PrintHelp(); return 0; }

        bool yes = r.Has("-y", "--yes");
        bool interactive = !yes;
        var password = r.Get("-p", "--password");
        var output = r.Get("-o", "--output");
        bool inPlace = r.Has("-i", "--in-place");

        var pos = r.Positionals();
        var input = Theme.ResolveInputPdf(pos.Count > 0 ? pos[0] : null, interactive);
        if (input is null) return 1;

        Theme.Heading($"Unlock · {Path.GetFileName(input)}");
        AnsiConsole.WriteLine();

        using var doc = PdfDocumentAccess.TryOpenForEdit(input, password, interactive, out var wasEncrypted);
        if (doc is null) return 1;

        // IsEncrypted reads false once a doc is opened/decrypted; rely on whether a
        // password was actually required to open the file on disk.
        if (!wasEncrypted)
        {
            AnsiConsole.MarkupLine("[yellow]This PDF is not password-protected — nothing to unlock.[/]");
            return 0;
        }

        var outPath = PdfDocumentAccess.ResolveOutput(input, output, inPlace, "unlocked", yes, interactive);
        if (outPath is null) { AnsiConsole.MarkupLine("[yellow]Cancelled.[/]"); return 1; }

        PdfSecurityService.Unlock(doc, outPath);

        Theme.Success("Encryption removed",
            ("Output", $"[{Theme.Accent} bold]{Markup.Escape(outPath)}[/]"));
        return 0;
    }

    public static void PrintHelp()
    {
        AnsiConsole.MarkupLine($"[{Theme.Accent} bold]pdfstudio unlock[/] — remove a PDF's password (aka decrypt)");
        AnsiConsole.WriteLine();
        AnsiConsole.MarkupLine("[bold]Usage:[/]  pdfstudio unlock <file.pdf> --password <pw> [[-o out.pdf]]");
        AnsiConsole.MarkupLine("[bold]Options:[/]");
        AnsiConsole.MarkupLine("  -p, --password <pw>   Current password (prompted if omitted)");
        AnsiConsole.MarkupLine("  -o, --output <path>   Write here (default: \"<name> (unlocked).pdf\")");
        AnsiConsole.MarkupLine("  -i, --in-place        Overwrite the original");
        AnsiConsole.MarkupLine("[dim]You must supply a password sufficient to open the file.[/]");
    }
}
