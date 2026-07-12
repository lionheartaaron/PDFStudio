using Spectre.Console;
using PdfStudio.App;
using PdfStudio.Pdf;

namespace PdfStudio.Commands;

/// <summary>Lays out 2 or 4 source pages per sheet (N-up imposition).</summary>
internal static class NupCommand
{
    public static int RunAsync(string[] args)
    {
        var r = new ArgReader(args);
        if (r.WantsHelp) { PrintHelp(); return 0; }

        bool yes = r.Has("-y", "--yes");
        bool interactive = !yes;
        var output = r.Get("-o", "--output");
        bool inPlace = r.Has("-i", "--in-place");
        int per = r.GetInt(2, "--per");
        bool landscape = r.Has("--landscape");

        var pos = r.Positionals();
        var input = Theme.ResolveInputPdf(pos.Count > 0 ? pos[0] : null, interactive);
        if (input is null) return 1;

        if (per is not (2 or 4))
        {
            AnsiConsole.MarkupLine("[red]✘ --per must be 2 or 4.[/]");
            return 1;
        }

        Theme.Heading($"N-up · {Path.GetFileName(input)}");
        AnsiConsole.WriteLine();

        var outPath = PdfDocumentAccess.ResolveOutput(input, output, inPlace, $"{per}up", yes, interactive);
        if (outPath is null) { AnsiConsole.MarkupLine("[yellow]Cancelled.[/]"); return 1; }

        int sheets = PdfWatermarkService.NUp(input, per, landscape, outPath);

        Theme.Success("N-up created",
            ("Layout", $"{per} pages per sheet ({(landscape ? "landscape" : "portrait")})"),
            ("Sheets", sheets.ToString()),
            ("Output", $"[{Theme.Accent} bold]{Markup.Escape(outPath)}[/]"));
        return 0;
    }

    public static void PrintHelp()
    {
        AnsiConsole.MarkupLine($"[{Theme.Accent} bold]pdfstudio nup[/] — put multiple pages on each sheet");
        AnsiConsole.WriteLine();
        AnsiConsole.MarkupLine("[bold]Usage:[/]  pdfstudio nup <file.pdf> --per 2|4 [[--landscape]]");
        AnsiConsole.MarkupLine("[bold]Options:[/]");
        AnsiConsole.MarkupLine("  --per <2|4>           Source pages per output sheet (default 2)");
        AnsiConsole.MarkupLine("  --landscape           Use landscape A4 sheets");
        AnsiConsole.MarkupLine("  -o, --output <path>   Write here (default: \"<name> (2up).pdf\")");
        AnsiConsole.MarkupLine("  -i, --in-place        Overwrite the original");
    }
}
