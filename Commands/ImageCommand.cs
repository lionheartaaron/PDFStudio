using PdfSharp.Drawing;
using Spectre.Console;
using PdfStudio.App;
using PdfStudio.Imaging;

namespace PdfStudio.Commands;

/// <summary>
/// Converts one or more image files (or a folder of images) into a PDF, one image per
/// page, scaled to the page size with the aspect ratio preserved and centred.
/// </summary>
internal static class ImageCommand
{
    public static Task<int> RunAsync(string[] args)
    {
        var r = new ArgReader(args);
        if (r.WantsHelp) { PrintHelp(); return Task.FromResult(0); }

        var output = r.Get("-o", "--output");

        var options = new ImageLayoutOptions
        {
            PageMode = ParsePage(r.Get("--page", "--size")),
            Fit      = ParseFit(r.Get("--fit")),
            Orient   = ResolveOrient(r),
            MarginPt = MmToPoints(r.GetDouble(0, "--margin")),
            Dpi      = r.GetDouble(96, "--dpi"),
            JpegQuality = r.GetInt(90, "--quality", "-q"),
            Background  = ParseBackground(r.Get("--background", "--bg")),
        };

        var positionals = r.Positionals().Select(Theme.CleanPath).ToList();

        Theme.Heading("Images → PDF");
        AnsiConsole.WriteLine();

        // Expand positionals (files and/or folders) into an ordered image list.
        var images = new List<string>();
        string? singleFolder = positionals.Count == 1 && Directory.Exists(positionals[0]) ? positionals[0] : null;

        if (positionals.Count == 0)
        {
            var path = PromptForImagePath();
            if (Directory.Exists(path)) { singleFolder = path; positionals.Add(path); }
            else positionals.Add(path);
        }

        foreach (var p in positionals)
        {
            if (Directory.Exists(p))
            {
                var found = ImagePdfService.GetImageFiles(p);
                if (found.Length == 0)
                {
                    AnsiConsole.MarkupLine($"[red]✘ No supported images found in folder:[/] {Markup.Escape(p)}");
                    return Task.FromResult(1);
                }
                images.AddRange(found);
            }
            else if (File.Exists(p))
            {
                if (!ImagePdfService.IsSupported(p))
                {
                    AnsiConsole.MarkupLine($"[red]✘ Unsupported image type:[/] {Markup.Escape(Path.GetFileName(p))}");
                    AnsiConsole.MarkupLine($"[dim]Supported: {string.Join(", ", ImagePdfService.SupportedExtensions)}[/]");
                    return Task.FromResult(1);
                }
                images.Add(p);
            }
            else
            {
                AnsiConsole.MarkupLine($"[red]✘ Not found:[/] {Markup.Escape(p)}");
                return Task.FromResult(1);
            }
        }

        if (images.Count == 0)
        {
            AnsiConsole.MarkupLine("[red]✘ No images to convert.[/]");
            return Task.FromResult(1);
        }

        // Resolve output path.
        string defaultOut = DefaultOutput(images, singleFolder);
        string outPath = output is not null
            ? Theme.CleanPath(output)
            : Theme.CleanPath(AnsiConsole.Prompt(
                new TextPrompt<string>("[bold]Output PDF path:[/]")
                    .PromptStyle(Theme.Accent)
                    .DefaultValue(defaultOut)
                    .AllowEmpty()));
        if (string.IsNullOrWhiteSpace(outPath)) outPath = defaultOut;

        var outDir = Path.GetDirectoryName(Path.GetFullPath(outPath));
        if (!string.IsNullOrEmpty(outDir)) Directory.CreateDirectory(outDir);

        AnsiConsole.WriteLine();

        int pages = 0;
        try
        {
            AnsiConsole.Status()
                .Spinner(Spinner.Known.Dots2)
                .SpinnerStyle(Style.Parse(Theme.Accent))
                .Start($"Converting {images.Count} image(s)…", _ =>
                {
                    pages = ImagePdfService.Convert(images, outPath, options);
                });
        }
        catch (InvalidOperationException ex)
        {
            AnsiConsole.MarkupLine($"[red]✘ {Markup.Escape(ex.Message)}[/]");
            return Task.FromResult(1);
        }

        Theme.Success("Images converted",
            ("Images", images.Count.ToString()),
            ("Pages",  pages.ToString()),
            ("Layout", $"{options.PageMode.ToString().ToLowerInvariant()} · {options.Fit.ToString().ToLowerInvariant()}"),
            ("Output", $"[{Theme.Accent} bold]{Markup.Escape(outPath)}[/]"),
            ("Size",   $"{new FileInfo(outPath).Length / 1024.0:F1} KB"));
        return Task.FromResult(0);
    }

    // ── Option parsing ───────────────────────────────────────────────────────────

    private static ImagePageMode ParsePage(string? v) => (v ?? "").Trim().ToLowerInvariant() switch
    {
        "letter"        => ImagePageMode.Letter,
        "legal"         => ImagePageMode.Legal,
        "a3"            => ImagePageMode.A3,
        "a5"            => ImagePageMode.A5,
        "fit" or "auto" => ImagePageMode.Fit,
        _               => ImagePageMode.A4,
    };

    private static ImageFit ParseFit(string? v) => (v ?? "").Trim().ToLowerInvariant() switch
    {
        "cover"                 => ImageFit.Cover,
        "stretch" or "fill"     => ImageFit.Stretch,
        _                       => ImageFit.Contain,
    };

    private static ImageOrient ResolveOrient(ArgReader r)
    {
        if (r.Has("--landscape")) return ImageOrient.Landscape;
        if (r.Has("--portrait")) return ImageOrient.Portrait;
        return (r.Get("--orient") ?? "").Trim().ToLowerInvariant() switch
        {
            "portrait"  => ImageOrient.Portrait,
            "landscape" => ImageOrient.Landscape,
            _           => ImageOrient.Auto,
        };
    }

    /// <summary>Parses the page background: default white, "none"/"transparent" → unpainted.</summary>
    private static XColor? ParseBackground(string? v)
    {
        if (v is null) return XColors.White;
        v = v.Trim();
        if (v.Length == 0 || v.Equals("none", StringComparison.OrdinalIgnoreCase)
                          || v.Equals("transparent", StringComparison.OrdinalIgnoreCase))
            return null;

        if (v.StartsWith('#'))
        {
            var hex = v[1..];
            if (hex.Length == 6 &&
                int.TryParse(hex[..2], System.Globalization.NumberStyles.HexNumber, null, out int rr) &&
                int.TryParse(hex[2..4], System.Globalization.NumberStyles.HexNumber, null, out int gg) &&
                int.TryParse(hex[4..], System.Globalization.NumberStyles.HexNumber, null, out int bb))
                return XColor.FromArgb(rr, gg, bb);
        }

        return v.ToLowerInvariant() switch
        {
            "black"           => XColors.Black,
            "gray" or "grey"  => XColors.Gainsboro,
            "lightgray" or "lightgrey" => XColors.WhiteSmoke,
            "blue"            => XColors.SteelBlue,
            _                 => XColors.White,
        };
    }

    private static double MmToPoints(double mm) => mm * 72.0 / 25.4;

    private static string DefaultOutput(IReadOnlyList<string> images, string? singleFolder)
    {
        if (singleFolder is not null)
        {
            var full = Path.GetFullPath(singleFolder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var name = Path.GetFileName(full);
            var parent = Path.GetDirectoryName(full) ?? full;
            return Path.Combine(parent, $"{name}.pdf");
        }
        if (images.Count == 1)
            return Path.ChangeExtension(images[0], ".pdf");

        var dir = Path.GetDirectoryName(Path.GetFullPath(images[0])) ?? Directory.GetCurrentDirectory();
        return Path.Combine(dir, "images.pdf");
    }

    private static string PromptForImagePath() =>
        Theme.CleanPath(AnsiConsole.Prompt(
            new TextPrompt<string>("[bold]Image file or folder path:[/]")
                .PromptStyle(Theme.Accent)
                .ValidationErrorMessage("[red]Please enter a path.[/]")
                .Validate(p =>
                {
                    var clean = Theme.CleanPath(p);
                    return File.Exists(clean) || Directory.Exists(clean)
                        ? ValidationResult.Success()
                        : ValidationResult.Error($"[red]Path not found:[/] {clean}");
                })));

    public static void PrintHelp()
    {
        AnsiConsole.MarkupLine($"[{Theme.Accent} bold]pdfstudio image[/] — turn images into a PDF (one image per page)");
        AnsiConsole.WriteLine();
        AnsiConsole.MarkupLine("[bold]Usage:[/]");
        AnsiConsole.MarkupLine("  pdfstudio image <img1> [[img2 …]] [[-o out.pdf]]");
        AnsiConsole.MarkupLine("  pdfstudio image <folder> [[-o out.pdf]]");
        AnsiConsole.WriteLine();
        AnsiConsole.MarkupLine("[bold]Options:[/]");
        AnsiConsole.MarkupLine("  -o, --output <path>   Output PDF (default: alongside the input)");
        AnsiConsole.MarkupLine("  --page <size>         a4 (default) / letter / legal / a3 / a5 / fit");
        AnsiConsole.MarkupLine("                        [dim]fit = page matches each image's size (via --dpi)[/]");
        AnsiConsole.MarkupLine("  --fit <mode>          contain (default) / cover / stretch");
        AnsiConsole.MarkupLine("                        [dim]contain = whole image, may letterbox; cover = fill + crop[/]");
        AnsiConsole.MarkupLine("  --orient <o>          auto (default) / portrait / landscape");
        AnsiConsole.MarkupLine("  --landscape           Shortcut for --orient landscape");
        AnsiConsole.MarkupLine("  --margin <mm>         Margin around the image (default 0)");
        AnsiConsole.MarkupLine("  --dpi <n>             Pixels-per-inch for --page fit (default 96)");
        AnsiConsole.MarkupLine("  --quality <1-100>    JPEG quality for opaque images (default 90)");
        AnsiConsole.MarkupLine("  --background <c>      Page fill: white (default) / none / #RRGGBB");
        AnsiConsole.MarkupLine("  -h, --help            Show this help");
        AnsiConsole.WriteLine();
        AnsiConsole.MarkupLine($"[dim]Supported: {string.Join(", ", ImagePdfService.SupportedExtensions)}[/]");
        AnsiConsole.MarkupLine("[dim]Images can also be listed directly in a merge, e.g. pdfstudio merge cover.png a.pdf[/]");
    }
}
