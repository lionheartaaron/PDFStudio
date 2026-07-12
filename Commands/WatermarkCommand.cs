using Spectre.Console;
using PdfStudio.App;
using PdfStudio.Pdf;

namespace PdfStudio.Commands;

/// <summary>Stamps a text watermark or image onto a PDF's pages.</summary>
internal static class WatermarkCommand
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

        var text = r.Get("--text");
        var image = r.Get("--image");

        var pos = r.Positionals();
        var input = Theme.ResolveInputPdf(pos.Count > 0 ? pos[0] : null, interactive);
        if (input is null) return 1;

        Theme.Heading($"Watermark · {Path.GetFileName(input)}");
        AnsiConsole.WriteLine();

        // Decide between text and image mode.
        if (string.IsNullOrWhiteSpace(text) && string.IsNullOrWhiteSpace(image) && interactive)
            text = AnsiConsole.Ask("[bold]Watermark text:[/]", "DRAFT");

        if (!string.IsNullOrWhiteSpace(image) && !File.Exists(Theme.CleanPath(image)))
        {
            AnsiConsole.MarkupLine($"[red]✘ Image not found:[/] {Markup.Escape(image)}");
            return 1;
        }

        using var doc = PdfDocumentAccess.TryOpenForEdit(input, password, interactive);
        if (doc is null) return 1;

        var pages = string.IsNullOrWhiteSpace(spec) ? null : PageRange.Parse(spec, doc.PageCount);
        var outPath = PdfDocumentAccess.ResolveOutput(input, output, inPlace, "watermarked", yes, interactive);
        if (outPath is null) { AnsiConsole.MarkupLine("[yellow]Cancelled.[/]"); return 1; }

        int stamped;
        string what;
        if (!string.IsNullOrWhiteSpace(image))
        {
            var position = Enum.TryParse<StampPosition>(r.Get("--position"), true, out var p) ? p : StampPosition.Center;
            double scale = r.GetDouble(0.4, "--scale");
            stamped = PdfWatermarkService.ImageStamp(doc, Theme.CleanPath(image), position, scale, pages, outPath);
            what = $"image ({position})";
        }
        else
        {
            var opts = new WatermarkOptions
            {
                Text = text ?? "DRAFT",
                Opacity = r.GetDouble(0.15, "--opacity"),
                Color = r.Get("--color") ?? "red",
                FontSize = r.GetDouble(72, "--size"),
                Angle = r.GetDouble(45, "--angle"),
                Pages = pages,
            };
            stamped = PdfWatermarkService.TextWatermark(doc, opts, outPath);
            what = $"text \"{opts.Text}\"";
        }

        Theme.Success("Watermark applied",
            ("Watermark", Markup.Escape(what)),
            ("Pages stamped", stamped.ToString()),
            ("Output", $"[{Theme.Accent} bold]{Markup.Escape(outPath)}[/]"));
        return 0;
    }

    public static void PrintHelp()
    {
        AnsiConsole.MarkupLine($"[{Theme.Accent} bold]pdfstudio watermark[/] — stamp text or an image onto pages");
        AnsiConsole.WriteLine();
        AnsiConsole.MarkupLine("[bold]Usage:[/]  pdfstudio watermark <file.pdf> --text \"DRAFT\" [[options]]");
        AnsiConsole.MarkupLine("[bold]Text options:[/]");
        AnsiConsole.MarkupLine("  --text <t>       Watermark text");
        AnsiConsole.MarkupLine("  --opacity <0-1>  Transparency (default 0.15)");
        AnsiConsole.MarkupLine("  --color <name>   red/blue/green/black/gray/orange/… or #RRGGBB");
        AnsiConsole.MarkupLine("  --size <pt>      Font size (default 72)");
        AnsiConsole.MarkupLine("  --angle <deg>    Rotation (default 45)");
        AnsiConsole.MarkupLine("[bold]Image options:[/]");
        AnsiConsole.MarkupLine("  --image <path>   Stamp an image (honors its own transparency)");
        AnsiConsole.MarkupLine("  --position <p>   center/topleft/topright/bottomleft/bottomright");
        AnsiConsole.MarkupLine("  --scale <0-1>    Image width as fraction of the page (default 0.4)");
        AnsiConsole.MarkupLine("[bold]Common:[/]");
        AnsiConsole.MarkupLine("  --pages <spec>        Pages to stamp (default: all)");
        AnsiConsole.MarkupLine("  -o, --output <path>   Default: \"<name> (watermarked).pdf\"");
        AnsiConsole.MarkupLine("  -i, --in-place        Overwrite the original");
    }
}
