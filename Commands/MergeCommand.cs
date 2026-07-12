using Spectre.Console;
using PdfStudio.App;
using PdfStudio.Imaging;
using PdfStudio.Merging;

namespace PdfStudio.Commands;

/// <summary>
/// Merges multiple PDF files into one, stripping metadata. Image files listed alongside
/// PDFs are converted to pages on the fly (see <see cref="ImagePdfService"/>).
/// </summary>
internal static class MergeCommand
{
    public static Task<int> RunAsync(string[] args)
    {
        if (Cli.WantsHelp(args))
        {
            PrintHelp();
            return Task.FromResult(0);
        }

        // Parse options + positionals.
        string output = "merged.pdf";
        bool interactive = true;
        bool includeImages = false;
        var positionals = new List<string>();

        for (int i = 0; i < args.Length; i++)
        {
            var a = args[i];
            switch (a)
            {
                case "-o" or "--output":
                    if (i + 1 >= args.Length)
                    {
                        AnsiConsole.MarkupLine("[red]Missing value for --output.[/]");
                        return Task.FromResult(1);
                    }
                    output = args[++i];
                    break;
                case "--no-interactive" or "-y":
                    interactive = false;
                    break;
                case "--images" or "--img":
                    includeImages = true;
                    break;
                default:
                    positionals.Add(Theme.CleanPath(a));
                    break;
            }
        }

        AnsiConsole.Write(new Rule($"[{Theme.Accent}]Merge PDFs[/]").RuleStyle("grey").LeftJustified());
        AnsiConsole.WriteLine();

        // Decide mode: explicit file list, single folder, or prompt for a folder.
        // A "file" here is a PDF or an image (images become pages on the fly).
        var filePositionals = positionals
            .Where(p => p.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) || ImagePdfService.IsSupported(p))
            .ToList();

        if (filePositionals.Count > 0)
            return Task.FromResult(RunFileMode(filePositionals, output));

        string folder;
        if (positionals.Count == 1 && Directory.Exists(positionals[0]))
            folder = positionals[0];
        else if (positionals.Count == 0)
            folder = PromptForFolder();
        else
        {
            AnsiConsole.MarkupLine("[red]✘ Expected a folder path or one or more .pdf/image files.[/]");
            return Task.FromResult(1);
        }

        return Task.FromResult(RunFolderMode(folder, output, interactive, includeImages));
    }

    // ── Explicit file list: order is exactly as given on the command line ────────
    private static int RunFileMode(List<string> files, string output)
    {
        var missing = files.Where(f => !File.Exists(f)).ToList();
        if (missing.Count > 0)
        {
            foreach (var m in missing)
                AnsiConsole.MarkupLine($"[red]✘ File not found:[/] {Markup.Escape(m)}");
            return 1;
        }

        var baseDir = Path.GetDirectoryName(Path.GetFullPath(files[0])) ?? Directory.GetCurrentDirectory();
        var outputPath = ResolveOutput(output, baseDir);

        // Never merge the output back into itself.
        var inputs = files.Where(f => !SamePath(f, outputPath)).ToList();
        if (inputs.Count == 0)
        {
            AnsiConsole.MarkupLine("[red]✘ No input PDFs left after excluding the output file.[/]");
            return 1;
        }

        AnsiConsole.MarkupLine($"[dim]Merging {inputs.Count} file(s) in the given order…[/]");
        return Merge(inputs, outputPath);
    }

    // ── Folder scan with optional interactive ordering + saved-order cache ───────
    private static int RunFolderMode(string folder, string output, bool interactive, bool includeImages)
    {
        folder = Path.GetFullPath(folder);
        AnsiConsole.MarkupLine($"[dim]Scanning folder:[/] {Markup.Escape(folder)}");

        var pdfFiles = includeImages ? GetPdfsAndImages(folder) : PdfMergeService.GetPdfFiles(folder);
        var outputPath = ResolveOutput(output, folder);

        // Exclude the output file so re-runs don't fold a previous merge into the new one.
        pdfFiles = pdfFiles.Where(f => !SamePath(f, outputPath)).ToArray();

        if (pdfFiles.Length == 0)
        {
            AnsiConsole.MarkupLine("[red]✘ No PDF files to merge (after excluding the output file).[/]");
            return 1;
        }

        AnsiConsole.MarkupLine($"[green]✓[/] Found [bold]{pdfFiles.Length}[/] file(s)");
        AnsiConsole.WriteLine();

        string[] orderedFiles;

        var cachedOrder = pdfFiles.Length > 1
            ? PdfOrderPersistence.TryLoadOrder(folder, pdfFiles)
            : null;

        if (cachedOrder is not null)
        {
            var table = new Table().Border(TableBorder.Rounded).BorderColor(Color.Grey);
            table.AddColumn(new TableColumn("[grey]#[/]").RightAligned());
            table.AddColumn($"[{Theme.Accent}]Saved order from a previous run[/]");
            for (int i = 0; i < cachedOrder.Length; i++)
                table.AddRow($"[dim]{i + 1}[/]", Markup.Escape(Path.GetFileName(cachedOrder[i])));
            AnsiConsole.Write(table);

            if (AnsiConsole.Confirm("Use this saved order?"))
            {
                orderedFiles = cachedOrder;
            }
            else
            {
                orderedFiles = PdfOrderSelector.SelectOrder(pdfFiles);
                PdfOrderPersistence.SaveOrder(folder, orderedFiles);
            }
        }
        else if (interactive && pdfFiles.Length > 1)
        {
            orderedFiles = PdfOrderSelector.SelectOrder(pdfFiles);
            PdfOrderPersistence.SaveOrder(folder, orderedFiles);
        }
        else
        {
            orderedFiles = pdfFiles; // alphabetical
            if (pdfFiles.Length > 1)
                AnsiConsole.MarkupLine("[dim]Using alphabetical order…[/]");
        }

        AnsiConsole.WriteLine();
        return Merge(orderedFiles, outputPath);
    }

    private static int Merge(IReadOnlyList<string> orderedFiles, string outputPath)
    {
        var outDir = Path.GetDirectoryName(Path.GetFullPath(outputPath));
        if (!string.IsNullOrEmpty(outDir))
            Directory.CreateDirectory(outDir);

        // Any images in the list become temporary single-page PDFs so the existing
        // merge path (metadata stripping, ordering) works unchanged.
        var temps = new List<string>();
        int imageCount = orderedFiles.Count(ImagePdfService.IsSupported);

        int count = 0;
        try
        {
            var mergePaths = MaterializeImages(orderedFiles, temps);

            AnsiConsole.Status()
                .Spinner(Spinner.Known.Dots2)
                .SpinnerStyle(Style.Parse(Theme.Accent))
                .Start("Merging…", _ =>
                {
                    var service = new PdfMergeService();
                    count = service.Merge(outputPath, mergePaths);
                });
        }
        catch (InvalidOperationException ex)
        {
            AnsiConsole.MarkupLine($"[red]✘ {Markup.Escape(ex.Message)}[/]");
            return 1;
        }
        finally
        {
            foreach (var t in temps)
                try { File.Delete(t); } catch { /* best-effort cleanup */ }
        }

        AnsiConsole.Write(new Rule().RuleStyle("grey"));
        var summary = new Table().NoBorder().HideHeaders().AddColumn("").AddColumn("");
        summary.AddRow("[green]✔ Success[/]", "");
        summary.AddRow("[dim]Merged:[/]",   $"[white]{count} file(s)[/]");
        if (imageCount > 0)
            summary.AddRow("[dim]Images:[/]", $"[white]{imageCount} converted to page(s)[/]");
        summary.AddRow("[dim]Output:[/]",   $"[{Theme.Accent} bold]{Markup.Escape(outputPath)}[/]");
        summary.AddRow("[dim]Size:[/]",     $"[white]{new FileInfo(outputPath).Length / 1024.0:F1} KB[/]");
        summary.AddRow("[dim]Metadata:[/]", "[white]removed[/]");
        AnsiConsole.Write(summary);
        AnsiConsole.Write(new Rule().RuleStyle("grey"));
        AnsiConsole.WriteLine();
        return 0;
    }

    /// <summary>
    /// Converts any image entries into temporary single-page PDFs (tracked in
    /// <paramref name="temps"/> for cleanup) and passes PDF entries through unchanged,
    /// preserving order.
    /// </summary>
    private static List<string> MaterializeImages(IReadOnlyList<string> files, List<string> temps)
    {
        var options = new ImageLayoutOptions();   // A4, contain, auto-orient, white background
        var result = new List<string>(files.Count);
        foreach (var f in files)
        {
            if (ImagePdfService.IsSupported(f))
            {
                var temp = Path.Combine(Path.GetTempPath(), $"pdfstudio_img_{Guid.NewGuid():N}.pdf");
                ImagePdfService.Convert([f], temp, options);
                temps.Add(temp);
                result.Add(temp);
            }
            else
            {
                result.Add(f);
            }
        }
        return result;
    }

    /// <summary>Folder scan that includes both PDFs and supported images, sorted alphabetically.</summary>
    private static string[] GetPdfsAndImages(string folder)
    {
        var files = Directory.EnumerateFiles(folder, "*", SearchOption.TopDirectoryOnly)
            .Where(f => f.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) || ImagePdfService.IsSupported(f))
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (files.Length == 0)
            throw new InvalidOperationException($"No PDF or image files found in folder: {folder}");

        return files;
    }

    private static string ResolveOutput(string output, string baseDir)
    {
        output = Theme.CleanPath(output);
        return Path.IsPathRooted(output) ? output : Path.Combine(baseDir, output);
    }

    private static bool SamePath(string a, string b) =>
        string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);

    private static string PromptForFolder() =>
        Theme.CleanPath(AnsiConsole.Prompt(
            new TextPrompt<string>("[bold]Folder containing PDF files:[/]")
                .PromptStyle(Theme.Accent)
                .ValidationErrorMessage("[red]Please enter a path.[/]")
                .Validate(p =>
                {
                    var clean = Theme.CleanPath(p);
                    return Directory.Exists(clean)
                        ? ValidationResult.Success()
                        : ValidationResult.Error($"[red]Folder not found:[/] {clean}");
                })));

    public static void PrintHelp()
    {
        AnsiConsole.MarkupLine($"[{Theme.Accent} bold]pdfstudio merge[/] — combine PDFs (and images) into one, with metadata removed");
        AnsiConsole.WriteLine();
        AnsiConsole.MarkupLine("[bold]Usage:[/]");
        AnsiConsole.MarkupLine("  pdfstudio merge <folder> [[-o output.pdf]]");
        AnsiConsole.MarkupLine("  pdfstudio merge <a.pdf> <cover.png> <b.pdf> [[…]] [[-o output.pdf]]");
        AnsiConsole.WriteLine();
        AnsiConsole.MarkupLine("[bold]Options:[/]");
        AnsiConsole.MarkupLine("  -o, --output <path>    Output file name/path (default: merged.pdf)");
        AnsiConsole.MarkupLine("  --images               In folder mode, also include image files");
        AnsiConsole.MarkupLine("  -y, --no-interactive   Merge in alphabetical order without prompting");
        AnsiConsole.MarkupLine("  -h, --help             Show this help");
        AnsiConsole.WriteLine();
        AnsiConsole.MarkupLine("[dim]Images listed on the command line are converted to A4 pages (aspect[/]");
        AnsiConsole.MarkupLine("[dim]preserved, centred) and merged in place. Folder mode remembers your[/]");
        AnsiConsole.MarkupLine("[dim]chosen order per folder; file-list mode merges in the order you list.[/]");
    }
}
