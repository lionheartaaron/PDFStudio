using Spectre.Console;
using PdfStudio.App;
using PdfStudio.Pdf;

namespace PdfStudio.Commands;

/// <summary>Best-effort size reduction (flate content streams; honest about limits).</summary>
internal static class OptimizeCommand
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

        Theme.Heading($"Optimize · {Path.GetFileName(input)}");
        AnsiConsole.WriteLine();

        using var doc = PdfDocumentAccess.TryOpenForEdit(input, password, interactive);
        if (doc is null) return 1;

        var outPath = PdfDocumentAccess.ResolveOutput(input, output, inPlace, "optimized", yes, interactive);
        if (outPath is null) { AnsiConsole.MarkupLine("[yellow]Cancelled.[/]"); return 1; }

        var (before, after) = PdfOptimizeService.Optimize(input, doc, outPath);
        double pct = before > 0 ? (before - after) / (double)before * 100 : 0;
        string delta = after < before ? $"[green]{pct:F1}% smaller[/]"
                     : after > before ? $"[yellow]{-pct:F1}% larger[/]"
                     : "no change";

        Theme.Success("Optimized",
            ("Before", PdfDocumentAccess.FormatSize(before)),
            ("After", PdfDocumentAccess.FormatSize(after)),
            ("Change", delta),
            ("Output", $"[{Theme.Accent} bold]{Markup.Escape(outPath)}[/]"));

        AnsiConsole.MarkupLine("[dim]Note: this flate-compresses content streams and drops unused objects.[/]");
        AnsiConsole.MarkupLine("[dim]It does not downsample images, so image-heavy PDFs shrink little.[/]");
        return 0;
    }

    public static void PrintHelp()
    {
        AnsiConsole.MarkupLine($"[{Theme.Accent} bold]pdfstudio optimize[/] — shrink a PDF where possible (aka compress)");
        AnsiConsole.WriteLine();
        AnsiConsole.MarkupLine("[bold]Usage:[/]  pdfstudio optimize <file.pdf> [[-o out.pdf]]");
        AnsiConsole.MarkupLine("[bold]Options:[/]");
        AnsiConsole.MarkupLine("  -o, --output <path>   Write here (default: \"<name> (optimized).pdf\")");
        AnsiConsole.MarkupLine("  -i, --in-place        Overwrite the original");
        AnsiConsole.MarkupLine("  -p, --password <pw>   Password for an encrypted file");
        AnsiConsole.MarkupLine("[dim]Flate-compresses content streams; does not re-encode images.[/]");
    }
}
