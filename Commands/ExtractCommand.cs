using Spectre.Console;
using PdfStudio.App;
using PdfStudio.Pdf;

namespace PdfStudio.Commands;

/// <summary>Extracts selected pages (in the given order) into a new PDF.</summary>
internal static class ExtractCommand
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
        // Allow a bare second positional as the page spec: `extract file.pdf 2-5`.
        if (string.IsNullOrWhiteSpace(spec) && pos.Count > 1) spec = pos[1];

        Theme.Heading($"Extract · {Path.GetFileName(input)}");
        AnsiConsole.WriteLine();

        using var doc = PdfDocumentAccess.TryOpenForImport(input, password, interactive);
        if (doc is null) return 1;

        if (string.IsNullOrWhiteSpace(spec) && interactive)
            spec = AnsiConsole.Ask<string>($"[bold]Pages to extract[/] [dim](e.g. 2-5,8 of {doc.PageCount})[/]:");
        var pages = PageRange.ParseOrdered(spec, doc.PageCount);

        var outPath = PdfDocumentAccess.ResolveOutput(input, output, inPlace, "extract", yes, interactive);
        if (outPath is null) { AnsiConsole.MarkupLine("[yellow]Cancelled.[/]"); return 1; }

        int n = PdfPageService.ExtractTo(doc, pages, outPath);

        Theme.Success("Pages extracted",
            ("Pages", string.Join(", ", pages)),
            ("Result", $"{n} page(s)"),
            ("Output", $"[{Theme.Accent} bold]{Markup.Escape(outPath)}[/]"));
        return 0;
    }

    public static void PrintHelp()
    {
        AnsiConsole.MarkupLine($"[{Theme.Accent} bold]pdfstudio extract[/] — pull selected pages into a new PDF");
        AnsiConsole.WriteLine();
        AnsiConsole.MarkupLine("[bold]Usage:[/]  pdfstudio extract <file.pdf> --pages <spec> [[-o out.pdf]]");
        AnsiConsole.MarkupLine("[bold]Options:[/]");
        AnsiConsole.MarkupLine("  --pages <spec>        Pages to keep, in order (e.g. 2-5,8,1)");
        AnsiConsole.MarkupLine("  -o, --output <path>   Write here (default: \"<name> (extract).pdf\")");
        AnsiConsole.MarkupLine("  -i, --in-place        Overwrite the original");
        AnsiConsole.MarkupLine("  -p, --password <pw>   Password for an encrypted file");
    }
}
