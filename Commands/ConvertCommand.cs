using Spectre.Console;
using PdfStudio.App;
using PdfStudio.Conversion;

namespace PdfStudio.Commands;

/// <summary>
/// Converts a Markdown file into a styled PDF.
/// </summary>
internal static class ConvertCommand
{
    public static async Task<int> RunAsync(string[] args)
    {
        if (Cli.WantsHelp(args))
        {
            PrintHelp();
            return 0;
        }

        // Parse: [input] [output] with optional -o/--output and -s/--style.
        string? inputArg = null;
        string? outputArg = null;
        string? styleArg = null;
        var positionals = new List<string>();

        for (int i = 0; i < args.Length; i++)
        {
            var a = args[i];
            if (a is "-o" or "--output")
            {
                if (i + 1 >= args.Length)
                {
                    AnsiConsole.MarkupLine("[red]Missing value for --output.[/]");
                    return 1;
                }
                outputArg = args[++i];
            }
            else if (a is "-s" or "--style")
            {
                if (i + 1 >= args.Length)
                {
                    AnsiConsole.MarkupLine("[red]Missing value for --style.[/]");
                    return 1;
                }
                styleArg = args[++i];
            }
            else
            {
                positionals.Add(a);
            }
        }

        if (positionals.Count > 0) inputArg = positionals[0];
        if (positionals.Count > 1 && outputArg is null) outputArg = positionals[1];

        AnsiConsole.Write(new Rule($"[{Theme.Accent}]Markdown → PDF[/]").RuleStyle("grey").LeftJustified());
        AnsiConsole.WriteLine();

        // Resolve input file.
        string mdPath = inputArg is not null
            ? Theme.CleanPath(inputArg)
            : Theme.CleanPath(AnsiConsole.Prompt(
                new TextPrompt<string>("[bold]Markdown file path:[/]")
                    .PromptStyle(Theme.Accent)
                    .ValidationErrorMessage("[red]Please enter a path.[/]")
                    .Validate(p =>
                    {
                        var clean = Theme.CleanPath(p);
                        return File.Exists(clean)
                            ? ValidationResult.Success()
                            : ValidationResult.Error($"[red]File not found:[/] {clean}");
                    })));

        if (!File.Exists(mdPath))
        {
            AnsiConsole.MarkupLine($"[red]✘ File not found:[/] {Markup.Escape(mdPath)}");
            return 1;
        }

        // Resolve output file.
        string defaultOut = Path.ChangeExtension(mdPath, ".pdf");

        string pdfPath = outputArg is not null
            ? Theme.CleanPath(outputArg)
            : Theme.CleanPath(AnsiConsole.Prompt(
                new TextPrompt<string>("[bold]Output PDF path:[/]")
                    .PromptStyle(Theme.Accent)
                    .DefaultValue(defaultOut)
                    .AllowEmpty()));

        if (string.IsNullOrWhiteSpace(pdfPath))
            pdfPath = defaultOut;

        // Ensure output directory exists.
        var outDir = Path.GetDirectoryName(Path.GetFullPath(pdfPath));
        if (!string.IsNullOrEmpty(outDir))
            Directory.CreateDirectory(outDir);

        AnsiConsole.WriteLine();

        MarkdownPdfPipeline.PreparedDocument? prepared = null;

        // Read + convert (fast). Honours YAML frontmatter (title, metadata, header/footer, page).
        AnsiConsole.Status()
            .Spinner(Spinner.Known.Dots2)
            .SpinnerStyle(Style.Parse(Theme.Accent))
            .Start("Reading and converting markdown…", ctx =>
            {
                ctx.Status("Reading markdown…");
                var markdown = File.ReadAllText(mdPath);

                ctx.Status("Converting markdown & applying document theme…");
                prepared = MarkdownPdfPipeline.Prepare(markdown, Path.GetFileNameWithoutExtension(mdPath), styleArg);
            });

        string title = prepared!.Title;

        // Ensure Chromium (may print its own download progress).
        await PdfExporter.EnsureBrowserAsync();

        // Render PDF, then turn any authored field markers into real AcroForm fields — the
        // browser has just decided where each box landed, and the injector harvests that.
        var form = FormInjection.None;
        await AnsiConsole.Status()
            .Spinner(Spinner.Known.Dots2)
            .SpinnerStyle(Style.Parse(Theme.Accent))
            .StartAsync("Rendering PDF…", async ctx =>
            {
                await PdfExporter.ExportAsync(prepared.Html, pdfPath, prepared.RenderOptions);

                if (prepared.Fields.Count > 0)
                {
                    ctx.Status("Building the form…");
                    form = PdfFormInjector.InjectFile(pdfPath, prepared.Fields);
                }
            });

        AnsiConsole.WriteLine();
        AnsiConsole.Write(new Rule().RuleStyle("grey"));

        var table = new Table().NoBorder().HideHeaders().AddColumn("").AddColumn("");
        table.AddRow("[green]✔ Success[/]", "");
        table.AddRow("[dim]Input:[/]",  $"[white]{Markup.Escape(mdPath)}[/]");
        table.AddRow("[dim]Output:[/]", $"[{Theme.Accent} bold]{Markup.Escape(pdfPath)}[/]");
        table.AddRow("[dim]Size:[/]",   $"[white]{new FileInfo(pdfPath).Length / 1024.0:F1} KB[/]");
        if (form.Fields > 0)
            table.AddRow("[dim]Form:[/]", $"[white]{form.Fields} fillable field(s)[/]");
        AnsiConsole.Write(table);
        AnsiConsole.Write(new Rule().RuleStyle("grey"));

        // A field the renderer never placed would otherwise be a silent hole in the form.
        if (form.Missing.Count > 0)
            AnsiConsole.MarkupLine(
                $"[yellow]![/] [dim]Could not place:[/] {Markup.Escape(string.Join(", ", form.Missing))}");

        AnsiConsole.WriteLine();

        return 0;
    }

    public static void PrintHelp()
    {
        AnsiConsole.MarkupLine($"[{Theme.Accent} bold]pdfstudio convert[/] — turn a Markdown file into a styled PDF");
        AnsiConsole.WriteLine();
        AnsiConsole.MarkupLine("[bold]Usage:[/]");
        AnsiConsole.MarkupLine("  pdfstudio convert <input.md> [[output.pdf]]");
        AnsiConsole.MarkupLine("  pdfstudio convert <input.md> -o <output.pdf>");
        AnsiConsole.WriteLine();
        AnsiConsole.MarkupLine("[bold]Options:[/]");
        AnsiConsole.MarkupLine("  -o, --output <path>   Output PDF path (default: alongside the input, .pdf)");
        AnsiConsole.MarkupLine("  -s, --style <name>    Document style: Default Blue, Autumn, Corporate, Festival,");
        AnsiConsole.MarkupLine("                        Japan Business, or a saved custom style (overrides frontmatter)");
        AnsiConsole.MarkupLine("  -h, --help            Show this help");
        AnsiConsole.WriteLine();
        AnsiConsole.MarkupLine("[dim]With no arguments you'll be prompted for the paths.[/]");
    }
}
