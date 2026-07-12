using Spectre.Console;
using PdfStudio.App;
using PdfStudio.Pdf;

namespace PdfStudio.Commands;

/// <summary>Removes selected pages, writing the remaining pages to a new PDF.</summary>
internal static class RemoveCommand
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
        var spec = r.Get("--pages");

        var pos = r.Positionals();
        var input = Theme.ResolveInputPdf(pos.Count > 0 ? pos[0] : null, interactive);
        if (input is null) return 1;
        if (string.IsNullOrWhiteSpace(spec) && pos.Count > 1) spec = pos[1];

        Theme.Heading($"Remove pages · {Path.GetFileName(input)}");
        AnsiConsole.WriteLine();

        using var doc = PdfDocumentAccess.TryOpenForEdit(input, password, interactive);
        if (doc is null) return 1;

        if (string.IsNullOrWhiteSpace(spec) && interactive)
            spec = AnsiConsole.Ask<string>($"[bold]Pages to remove[/] [dim](e.g. 3,7 of {doc.PageCount})[/]:");
        var pages = PageRange.Parse(spec, doc.PageCount);

        if (pages.Count >= doc.PageCount)
        {
            AnsiConsole.MarkupLine("[red]✘ That would remove every page. Nothing written.[/]");
            return 1;
        }

        var outPath = PdfDocumentAccess.ResolveOutput(input, output, inPlace, "trimmed", yes, interactive);
        if (outPath is null) { AnsiConsole.MarkupLine("[yellow]Cancelled.[/]"); return 1; }

        int remaining = PdfPageService.RemovePages(doc, pages, outPath);

        Theme.Success("Pages removed",
            ("Removed", string.Join(", ", pages)),
            ("Remaining", $"{remaining} page(s)"),
            ("Output", $"[{Theme.Accent} bold]{Markup.Escape(outPath)}[/]"));
        return 0;
    }

    public static void PrintHelp()
    {
        AnsiConsole.MarkupLine($"[{Theme.Accent} bold]pdfstudio remove[/] — drop selected pages (aka delete)");
        AnsiConsole.WriteLine();
        AnsiConsole.MarkupLine("[bold]Usage:[/]  pdfstudio remove <file.pdf> --pages <spec> [[-o out.pdf]]");
        AnsiConsole.MarkupLine("[bold]Options:[/]");
        AnsiConsole.MarkupLine("  --pages <spec>        Pages to drop (e.g. 3,7,10-12)");
        AnsiConsole.MarkupLine("  -o, --output <path>   Write here (default: \"<name> (trimmed).pdf\")");
        AnsiConsole.MarkupLine("  -i, --in-place        Overwrite the original");
        AnsiConsole.MarkupLine("  -p, --password <pw>   Password for an encrypted file");
    }
}
