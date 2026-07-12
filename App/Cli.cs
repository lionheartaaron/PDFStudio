using Spectre.Console;
using PdfStudio.Commands;
using PdfStudio.Imaging;

namespace PdfStudio.App;

/// <summary>
/// Top-level command dispatcher: parses the first argument into a subcommand,
/// falls back to smart routing for bare paths, and offers an interactive menu
/// when invoked with no arguments.
/// </summary>
internal static class Cli
{
    public const string Version = "1.2.0";

    private static readonly string[] MarkdownExts = [".md", ".markdown", ".mdown", ".mkd", ".mdwn"];

    // Commands that route straight to the desktop UI and never touch the console. Shared with
    // Program.Main so it knows to skip attaching/allocating a console for these.
    private static readonly string[] GuiCommandNames = ["gui", "app", "desktop", "open", "view"];

    public static bool IsGuiCommand(string[] args) =>
        args.Length > 0 && GuiCommandNames.Contains(args[0].ToLowerInvariant());

    public static async Task<int> RunAsync(string[] args)
    {
        try
        {
            if (args.Length == 0)
                return await RunInteractiveAsync();

            var first = args[0];
            switch (first.ToLowerInvariant())
            {
                case "-h" or "--help" or "help" or "/?":
                    PrintHelp();
                    return 0;
                case "-v" or "--version" or "version":
                    AnsiConsole.WriteLine($"PDFStudio {Version}");
                    return 0;

                // Interactive console menu (the no-argument default is now the desktop UI).
                case "menu" or "tui" or "ui-text":
                    return await RunInteractiveAsync();
                // Force-launch the desktop UI (also matches "open"/"view" — a file association
                // target — and "app"/"desktop"); see GuiCommandNames above.
                case var g when GuiCommandNames.Contains(g):
                    return Gui.GuiEntry.Run(args[1..]);

                // Create / convert
                case "convert" or "conv" or "c" or "md":
                    return await ConvertCommand.RunAsync(args[1..]);
                case "image" or "images" or "img" or "i2p":
                    return await ImageCommand.RunAsync(args[1..]);

                // Combine & split
                case "merge" or "m":       return await MergeCommand.RunAsync(args[1..]);
                case "split":              return SplitCommand.RunAsync(args[1..]);
                case "extract" or "pick":  return ExtractCommand.RunAsync(args[1..]);
                case "remove" or "delete" or "rm": return RemoveCommand.RunAsync(args[1..]);
                case "reorder":            return ReorderCommand.RunAsync(args[1..]);
                case "nup":                return NupCommand.RunAsync(args[1..]);

                // Edit
                case "rotate":             return RotateCommand.RunAsync(args[1..]);
                case "meta" or "metadata": return MetadataCommand.RunAsync(args[1..]);
                case "watermark" or "stamp": return WatermarkCommand.RunAsync(args[1..]);
                case "optimize" or "compress": return OptimizeCommand.RunAsync(args[1..]);

                // Secure
                case "protect" or "encrypt" or "lock": return ProtectCommand.RunAsync(args[1..]);
                case "unlock" or "decrypt":            return UnlockCommand.RunAsync(args[1..]);
                case "sign":                           return await SignCommand.RunAsync(args[1..]);
                case "cert" or "certificate":          return CertCommand.RunAsync(args[1..]);

                // Forms
                case "form" or "forms": return FormCommand.RunAsync(args[1..]);

                // Inspect
                case "info" or "inspect" or "i": return InfoCommand.RunAsync(args[1..]);
                case "verify":                   return VerifyCommand.RunAsync(args[1..]);
            }

            // Smart routing for bare paths (drag-and-drop friendly).
            var clean = Theme.CleanPath(first);
            if (Directory.Exists(clean))
                return await MergeCommand.RunAsync(args);
            if (File.Exists(clean))
            {
                var ext = Path.GetExtension(clean).ToLowerInvariant();
                if (MarkdownExts.Contains(ext))
                    return await ConvertCommand.RunAsync(args);
                if (ext == ".pdf")
                {
                    // Multiple PDFs (or PDFs mixed with images) → merge; a single PDF → menu.
                    var mergeableCount = args.Count(a =>
                    {
                        var c = Theme.CleanPath(a);
                        return c.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) || ImagePdfService.IsSupported(c);
                    });
                    return mergeableCount > 1
                        ? await MergeCommand.RunAsync(args)
                        : await RunPdfActionMenuAsync(clean);
                }
                if (ImagePdfService.IsSupported(clean))
                {
                    // Any images dropped alongside a PDF → merge; images alone → convert to PDF.
                    bool anyPdf = args.Any(a => Theme.CleanPath(a).EndsWith(".pdf", StringComparison.OrdinalIgnoreCase));
                    return anyPdf
                        ? await MergeCommand.RunAsync(args)
                        : await ImageCommand.RunAsync(args);
                }
            }

            AnsiConsole.MarkupLine($"[red]Unknown command or path:[/] {Markup.Escape(first)}");
            AnsiConsole.WriteLine();
            PrintHelp();
            return 1;
        }
        catch (Exception ex) when (ex is FormatException or InvalidOperationException)
        {
            // Expected, user-facing errors (bad page spec, unreadable PDF, …).
            AnsiConsole.MarkupLine($"[red]✘ {Markup.Escape(ex.Message)}[/]");
            return 1;
        }
        catch (Exception ex)
        {
            AnsiConsole.WriteLine();
            AnsiConsole.WriteException(ex, ExceptionFormats.ShortenPaths | ExceptionFormats.ShortenTypes);
            return 1;
        }
    }

    private static async Task<int> RunInteractiveAsync()
    {
        Theme.Banner("PDF Toolkit");

        var choice = AnsiConsole.Prompt(
            new SelectionPrompt<string>()
                .Title("[bold]What would you like to do?[/]")
                .HighlightStyle(Theme.Accent)
                .PageSize(20)
                .AddChoiceGroup("Create", ["Convert Markdown → PDF", "Convert images → PDF"])
                .AddChoiceGroup("Combine & split",
                    ["Merge PDFs", "Split", "Extract pages", "Remove pages", "Reorder", "N-up"])
                .AddChoiceGroup("Edit", ["Rotate", "Edit metadata", "Watermark", "Optimize"])
                .AddChoiceGroup("Forms", ["List form fields", "Fill a form", "Flatten a form"])
                .AddChoiceGroup("Secure",
                    ["Protect (encrypt)", "Unlock (decrypt)", "Sign (digital signature)", "Create a signing certificate"])
                .AddChoiceGroup("Inspect", ["Info", "Verify signatures"])
                .AddChoices("Exit"));

        int code = choice switch
        {
            "Convert Markdown → PDF" => await ConvertCommand.RunAsync([]),
            "Convert images → PDF"   => await ImageCommand.RunAsync([]),
            "Merge PDFs"             => await MergeCommand.RunAsync([]),
            "Split"                  => SplitCommand.RunAsync([]),
            "Extract pages"          => ExtractCommand.RunAsync([]),
            "Remove pages"           => RemoveCommand.RunAsync([]),
            "Reorder"                => ReorderCommand.RunAsync([]),
            "N-up"                   => NupCommand.RunAsync([]),
            "Rotate"                 => RotateCommand.RunAsync([]),
            "Edit metadata"          => MetadataCommand.RunAsync([]),
            "Watermark"              => WatermarkCommand.RunAsync([]),
            "Optimize"               => OptimizeCommand.RunAsync([]),
            "List form fields"       => FormCommand.RunAsync(["list"]),
            "Fill a form"            => FormCommand.RunAsync(["fill"]),
            "Flatten a form"         => FormCommand.RunAsync(["flatten"]),
            "Protect (encrypt)"      => ProtectCommand.RunAsync([]),
            "Unlock (decrypt)"       => UnlockCommand.RunAsync([]),
            "Sign (digital signature)"     => await SignCommand.RunAsync([]),
            "Create a signing certificate" => CertCommand.RunAsync(["new"]),
            "Info"                   => InfoCommand.RunAsync([]),
            "Verify signatures"      => VerifyCommand.RunAsync([]),
            _                        => 0,
        };

        if (choice != "Exit")
        {
            AnsiConsole.MarkupLine("[dim]Press Enter to exit…[/]");
            Console.ReadLine();
        }

        return code;
    }

    /// <summary>Action menu shown when a single PDF is dropped on the executable.</summary>
    private static async Task<int> RunPdfActionMenuAsync(string pdfPath)
    {
        Theme.Banner("PDF Toolkit");
        AnsiConsole.MarkupLine($"[dim]File:[/] {Markup.Escape(Path.GetFileName(pdfPath))}");
        AnsiConsole.WriteLine();

        var choice = AnsiConsole.Prompt(
            new SelectionPrompt<string>()
                .Title("[bold]What would you like to do with this PDF?[/]")
                .HighlightStyle(Theme.Accent)
                .PageSize(20)
                .AddChoices(
                    "Info", "Verify signatures", "Split", "Extract pages", "Remove pages", "Rotate", "Reorder",
                    "Edit metadata", "Watermark", "N-up", "Optimize",
                    "Fill form", "Flatten form",
                    "Sign (digital signature)", "Protect (encrypt)", "Unlock (decrypt)", "Cancel"));

        string[] a = [pdfPath];
        int code = choice switch
        {
            "Info"              => InfoCommand.RunAsync(a),
            "Verify signatures" => VerifyCommand.RunAsync(a),
            "Split"             => SplitCommand.RunAsync(a),
            "Extract pages"     => ExtractCommand.RunAsync(a),
            "Remove pages"      => RemoveCommand.RunAsync(a),
            "Rotate"            => RotateCommand.RunAsync(a),
            "Reorder"           => ReorderCommand.RunAsync(a),
            "Edit metadata"     => MetadataCommand.RunAsync(a),
            "Watermark"         => WatermarkCommand.RunAsync(a),
            "N-up"              => NupCommand.RunAsync(a),
            "Optimize"          => OptimizeCommand.RunAsync(a),
            "Fill form"         => FormCommand.RunAsync(["fill", pdfPath]),
            "Flatten form"      => FormCommand.RunAsync(["flatten", pdfPath]),
            "Sign (digital signature)" => await SignCommand.RunAsync(a),
            "Protect (encrypt)" => ProtectCommand.RunAsync(a),
            "Unlock (decrypt)"  => UnlockCommand.RunAsync(a),
            _                   => 0,
        };

        if (choice != "Cancel")
        {
            AnsiConsole.MarkupLine("[dim]Press Enter to exit…[/]");
            Console.ReadLine();
        }
        return code;
    }

    /// <summary>True if the argument list requests help.</summary>
    public static bool WantsHelp(string[] args) =>
        args.Any(a => a is "-h" or "--help" or "/?");

    private static void PrintHelp()
    {
        Theme.Banner("PDF Toolkit");

        AnsiConsole.MarkupLine("[bold]Usage:[/]  pdfstudio <command> [[args]]      (run with no args for a menu)");
        AnsiConsole.WriteLine();

        var t = new Table().NoBorder().HideHeaders().AddColumn("").AddColumn("");
        void Row(string cmd, string desc) => t.AddRow($"  [steelblue1]{cmd}[/]", desc);

        t.AddEmptyRow(); t.AddRow("[bold]Create[/]", "");
        Row("convert (c, md)", "Markdown → styled PDF (with mermaid diagrams)");
        Row("image (img)",     "Images → PDF (one per page, aspect preserved)");
        t.AddEmptyRow(); t.AddRow("[bold]Combine & split[/]", "");
        Row("merge (m)",       "Combine PDFs into one, stripping metadata");
        Row("split",           "Split into per-page / chunked / range files");
        Row("extract (pick)",  "Copy selected pages into a new PDF");
        Row("remove (rm)",     "Drop selected pages");
        Row("reorder",         "Rearrange pages");
        Row("nup",             "2-up / 4-up imposition");
        t.AddEmptyRow(); t.AddRow("[bold]Edit[/]", "");
        Row("rotate",          "Rotate pages 90/180/270");
        Row("meta",            "View or edit document metadata");
        Row("watermark (stamp)", "Stamp text or an image onto pages");
        Row("optimize",        "Flate-compress content streams");
        t.AddEmptyRow(); t.AddRow("[bold]Forms[/]", "");
        Row("form",            "List, fill, flatten or add AcroForm fields");
        t.AddEmptyRow(); t.AddRow("[bold]Secure[/]", "");
        Row("protect (lock)",  "Encrypt with passwords + permissions");
        Row("unlock",          "Remove a password you can open");
        Row("sign",            "Digitally sign (PDF-standard adbe.pkcs7.detached)");
        Row("cert",            "Create or inspect a signing certificate");
        t.AddEmptyRow(); t.AddRow("[bold]Inspect[/]", "");
        Row("info (i)",        "Pages, size, encryption, metadata, signatures");
        Row("verify",          "Check digital signatures still hold up");
        t.AddEmptyRow(); t.AddRow("[bold]Desktop[/]", "");
        Row("open (view)",     "Open a PDF in the desktop app (Sign & Fill)");
        Row("gui",             "Launch the desktop app");
        AnsiConsole.Write(t);

        AnsiConsole.WriteLine();
        AnsiConsole.MarkupLine("[bold]Global options:[/]");
        AnsiConsole.MarkupLine("  -h, --help       Show help (also: pdfstudio <command> --help)");
        AnsiConsole.MarkupLine("  -v, --version    Show version");
        AnsiConsole.WriteLine();
        AnsiConsole.MarkupLine("[dim]Tip: drag a .md file, images, a folder, or one or more .pdf files[/]");
        AnsiConsole.MarkupLine("[dim]onto the executable and PDFStudio picks the right action for you.[/]");
    }
}
