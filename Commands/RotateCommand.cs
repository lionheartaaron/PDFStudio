using Spectre.Console;
using PdfStudio.App;
using PdfStudio.Pdf;

namespace PdfStudio.Commands;

/// <summary>Rotates selected (or all) pages by a multiple of 90 degrees.</summary>
internal static class RotateCommand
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
        var degreesArg = r.Get("--degrees");

        var pos = r.Positionals();
        var input = Theme.ResolveInputPdf(pos.Count > 0 ? pos[0] : null, interactive);
        if (input is null) return 1;
        // Degrees may be a bare positional: `rotate file.pdf 90` or `rotate file.pdf -90`.
        degreesArg ??= pos.Count > 1 ? pos[1] : null;

        int degrees;
        if (degreesArg is not null)
        {
            if (!int.TryParse(degreesArg, out degrees))
                throw new FormatException($"'{degreesArg}' is not a valid rotation.");
        }
        else if (interactive)
        {
            degrees = AnsiConsole.Prompt(
                new SelectionPrompt<int>()
                    .Title("[bold]Rotate by:[/]")
                    .UseConverter(d => $"{d}° clockwise")
                    .AddChoices(90, 180, 270));
        }
        else
        {
            AnsiConsole.MarkupLine("[red]✘ Specify a rotation, e.g. 90, 180, 270, or -90.[/]");
            return 1;
        }

        if (degrees % 90 != 0)
        {
            AnsiConsole.MarkupLine("[red]✘ Rotation must be a multiple of 90 degrees.[/]");
            return 1;
        }

        Theme.Heading($"Rotate · {Path.GetFileName(input)}");
        AnsiConsole.WriteLine();

        using var doc = PdfDocumentAccess.TryOpenForEdit(input, password, interactive);
        if (doc is null) return 1;

        var pages = PageRange.Parse(spec, doc.PageCount);

        var outPath = PdfDocumentAccess.ResolveOutput(input, output, inPlace, "rotated", yes, interactive);
        if (outPath is null) { AnsiConsole.MarkupLine("[yellow]Cancelled.[/]"); return 1; }

        int changed = PdfPageService.RotatePages(doc, pages, degrees, outPath);

        Theme.Success("Rotation applied",
            ("Rotation", $"{degrees}°"),
            ("Pages", string.IsNullOrWhiteSpace(spec) ? "all" : string.Join(", ", pages)),
            ("Changed", $"{changed} page(s)"),
            ("Output", $"[{Theme.Accent} bold]{Markup.Escape(outPath)}[/]"));
        return 0;
    }

    public static void PrintHelp()
    {
        AnsiConsole.MarkupLine($"[{Theme.Accent} bold]pdfstudio rotate[/] — rotate pages by 90/180/270 degrees");
        AnsiConsole.WriteLine();
        AnsiConsole.MarkupLine("[bold]Usage:[/]  pdfstudio rotate <file.pdf> <degrees> [[--pages <spec>]]");
        AnsiConsole.MarkupLine("[bold]Options:[/]");
        AnsiConsole.MarkupLine("  <degrees>             90, 180, 270, or negative (e.g. -90)");
        AnsiConsole.MarkupLine("  --pages <spec>        Pages to rotate (default: all)");
        AnsiConsole.MarkupLine("  -o, --output <path>   Write here (default: \"<name> (rotated).pdf\")");
        AnsiConsole.MarkupLine("  -i, --in-place        Overwrite the original");
        AnsiConsole.MarkupLine("  -p, --password <pw>   Password for an encrypted file");
    }
}
