using Spectre.Console;
using PdfStudio.App;
using PdfStudio.Pdf;

namespace PdfStudio.Commands;

/// <summary>Reorders a PDF's pages into a new arrangement.</summary>
internal static class ReorderCommand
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
        var orderSpec = r.Get("--order");

        var pos = r.Positionals();
        var input = Theme.ResolveInputPdf(pos.Count > 0 ? pos[0] : null, interactive);
        if (input is null) return 1;
        if (string.IsNullOrWhiteSpace(orderSpec) && pos.Count > 1) orderSpec = pos[1];

        Theme.Heading($"Reorder · {Path.GetFileName(input)}");
        AnsiConsole.WriteLine();

        using var doc = PdfDocumentAccess.TryOpenForImport(input, password, interactive);
        if (doc is null) return 1;
        int total = doc.PageCount;

        if (string.IsNullOrWhiteSpace(orderSpec) && interactive)
            orderSpec = AnsiConsole.Ask<string>(
                $"[bold]New page order[/] [dim](all {total} pages, e.g. 3,1,2)[/]:");

        var order = PageRange.ParseOrdered(orderSpec, total);

        // Require a full permutation so no page is silently dropped or duplicated.
        if (order.Count != total || order.Distinct().Count() != total)
        {
            AnsiConsole.MarkupLine(
                $"[red]✘ --order must list all {total} pages exactly once (got {order.Count}).[/]");
            return 1;
        }

        var outPath = PdfDocumentAccess.ResolveOutput(input, output, inPlace, "reordered", yes, interactive);
        if (outPath is null) { AnsiConsole.MarkupLine("[yellow]Cancelled.[/]"); return 1; }

        int n = PdfPageService.ReorderTo(doc, order, outPath);

        Theme.Success("Pages reordered",
            ("New order", string.Join(", ", order)),
            ("Pages", $"{n} page(s)"),
            ("Output", $"[{Theme.Accent} bold]{Markup.Escape(outPath)}[/]"));
        return 0;
    }

    public static void PrintHelp()
    {
        AnsiConsole.MarkupLine($"[{Theme.Accent} bold]pdfstudio reorder[/] — rearrange a PDF's pages");
        AnsiConsole.WriteLine();
        AnsiConsole.MarkupLine("[bold]Usage:[/]  pdfstudio reorder <file.pdf> --order <spec> [[-o out.pdf]]");
        AnsiConsole.MarkupLine("[bold]Options:[/]");
        AnsiConsole.MarkupLine("  --order <spec>        Every page, in the new order (e.g. 3,1,2)");
        AnsiConsole.MarkupLine("  -o, --output <path>   Write here (default: \"<name> (reordered).pdf\")");
        AnsiConsole.MarkupLine("  -i, --in-place        Overwrite the original");
        AnsiConsole.MarkupLine("  -p, --password <pw>   Password for an encrypted file");
    }
}
