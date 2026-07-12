using Spectre.Console;
using PdfStudio.App;
using PdfStudio.Pdf;

namespace PdfStudio.Commands;

/// <summary>Splits a PDF into several files: one per page, in chunks, or by ranges.</summary>
internal static class SplitCommand
{
    public static int RunAsync(string[] args)
    {
        var r = new ArgReader(args);
        if (r.WantsHelp) { PrintHelp(); return 0; }

        bool interactive = !r.Has("-y", "--yes");
        var password = r.Get("-p", "--password");
        var outputDir = r.Get("-o", "--output");
        int every = r.GetInt(0, "--every");
        var ranges = r.Get("--ranges");

        var pos = r.Positionals();
        var input = Theme.ResolveInputPdf(pos.Count > 0 ? pos[0] : null, interactive);
        if (input is null) return 1;

        Theme.Heading($"Split · {Path.GetFileName(input)}");
        AnsiConsole.WriteLine();

        using var doc = PdfDocumentAccess.TryOpenForImport(input, password, interactive);
        if (doc is null) return 1;

        int total = doc.PageCount;
        var baseName = Path.GetFileNameWithoutExtension(input);
        outputDir = string.IsNullOrWhiteSpace(outputDir)
            ? Path.Combine(Path.GetDirectoryName(Path.GetFullPath(input))!, $"{baseName}_split")
            : Theme.CleanPath(outputDir);

        // Build the page groups that become individual output files.
        List<IReadOnlyList<int>> groups;
        string mode;
        if (!string.IsNullOrWhiteSpace(ranges))
        {
            groups = ranges.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                           .Select(spec => PageRange.Parse(spec, total))
                           .ToList();
            mode = $"{groups.Count} range(s)";
        }
        else if (every > 0)
        {
            groups = Enumerable.Range(0, (total + every - 1) / every)
                .Select(g => (IReadOnlyList<int>)Enumerable.Range(g * every + 1, Math.Min(every, total - g * every)).ToArray())
                .ToList();
            mode = $"chunks of {every}";
        }
        else
        {
            groups = Enumerable.Range(1, total).Select(n => (IReadOnlyList<int>)new[] { n }).ToList();
            mode = "one file per page";
        }

        var written = PdfPageService.WriteGroups(doc, outputDir, baseName, groups);

        Theme.Success("Split complete",
            ("Mode", mode),
            ("Files written", written.Count.ToString()),
            ("Output folder", $"[{Theme.Accent} bold]{Markup.Escape(outputDir)}[/]"));
        return 0;
    }

    public static void PrintHelp()
    {
        AnsiConsole.MarkupLine($"[{Theme.Accent} bold]pdfstudio split[/] — split a PDF into multiple files");
        AnsiConsole.WriteLine();
        AnsiConsole.MarkupLine("[bold]Usage:[/]  pdfstudio split <file.pdf> [[options]]");
        AnsiConsole.MarkupLine("[bold]Options:[/]");
        AnsiConsole.MarkupLine("  --every <N>          Chunks of N pages each");
        AnsiConsole.MarkupLine("  --ranges <a-b,c-d>   One file per range (e.g. 1-3,4-6)");
        AnsiConsole.MarkupLine("  -o, --output <dir>   Output folder (default: \"<name>_split\")");
        AnsiConsole.MarkupLine("  -p, --password <pw>  Password for an encrypted file");
        AnsiConsole.MarkupLine("[dim]With no options, writes one file per page.[/]");
    }
}
