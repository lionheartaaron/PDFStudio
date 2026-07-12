using System.Globalization;
using Spectre.Console;
using PdfStudio.App;
using PdfStudio.Pdf;

namespace PdfStudio.Commands;

/// <summary>Views or edits a PDF's document metadata.</summary>
internal static class MetadataCommand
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

        var edits = new MetadataEdits
        {
            Title    = r.Get("--title"),
            Author   = r.Get("--author"),
            Subject  = r.Get("--subject"),
            Keywords = r.Get("--keywords"),
            Creator  = r.Get("--creator"),
            Created  = ParseDate(r.Get("--created")),
            Modified = ParseDate(r.Get("--modified")),
            Clear    = r.Has("--clear"),
        };
        for (string? kv; (kv = r.Get("--set")) is not null and { Length: > 0 };)
        {
            var eq = kv.IndexOf('=');
            if (eq <= 0) throw new FormatException($"--set expects KEY=VALUE, got '{kv}'.");
            edits.Set.Add((kv[..eq], kv[(eq + 1)..]));
        }
        for (string? key; (key = r.Get("--remove")) is not null and { Length: > 0 };)
            edits.Remove.Add(key);

        var pos = r.Positionals();
        var input = Theme.ResolveInputPdf(pos.Count > 0 ? pos[0] : null, interactive);
        if (input is null) return 1;

        Theme.Heading($"Metadata · {Path.GetFileName(input)}");
        AnsiConsole.WriteLine();

        // View mode: no edits requested.
        if (!edits.HasAny)
        {
            using var view = PdfDocumentAccess.TryOpenForImport(input, password, interactive);
            if (view is null) return 1;
            ShowMetadata(PdfMetadataService.Read(view), PdfMetadataService.CustomKeys(view));
            AnsiConsole.MarkupLine("[dim]Add --title/--author/… (or --clear) to edit. See --help.[/]");
            return 0;
        }

        using var doc = PdfDocumentAccess.TryOpenForEdit(input, password, interactive);
        if (doc is null) return 1;

        int changed = PdfMetadataService.Apply(doc, edits);

        var outPath = PdfDocumentAccess.ResolveOutput(input, output, inPlace, "edited", yes, interactive);
        if (outPath is null) { AnsiConsole.MarkupLine("[yellow]Cancelled.[/]"); return 1; }
        doc.Save(outPath);

        Theme.Success("Metadata updated",
            ("Fields changed", changed.ToString()),
            ("Output", $"[{Theme.Accent} bold]{Markup.Escape(outPath)}[/]"));
        return 0;
    }

    private static void ShowMetadata(PdfMetadata m, IReadOnlyList<(string Key, string Value)> custom)
    {
        static string Val(string s) => string.IsNullOrWhiteSpace(s) ? "[dim]—[/]" : Markup.Escape(s);
        var t = new Table().Border(TableBorder.Rounded).BorderColor(Color.Grey);
        t.AddColumn($"[{Theme.Accent}]Field[/]").AddColumn("Value");
        t.AddRow("Title", Val(m.Title));
        t.AddRow("Author", Val(m.Author));
        t.AddRow("Subject", Val(m.Subject));
        t.AddRow("Keywords", Val(m.Keywords));
        t.AddRow("Creator", Val(m.Creator));
        t.AddRow("Producer", Val(m.Producer));
        t.AddRow("Created", m.Created is null ? "[dim]—[/]" : Markup.Escape(m.Created.Value.ToString("yyyy-MM-dd HH:mm")));
        t.AddRow("Modified", m.Modified is null ? "[dim]—[/]" : Markup.Escape(m.Modified.Value.ToString("yyyy-MM-dd HH:mm")));
        foreach (var (key, value) in custom)
            t.AddRow(Markup.Escape(key), Val(value));
        AnsiConsole.Write(t);
    }

    private static DateTime? ParseDate(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        if (s.Equals("now", StringComparison.OrdinalIgnoreCase)) return DateTime.Now;
        if (DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) return d;
        throw new FormatException($"'{s}' is not a valid date (try 2024-01-31 or \"now\").");
    }

    public static void PrintHelp()
    {
        AnsiConsole.MarkupLine($"[{Theme.Accent} bold]pdfstudio meta[/] — view or edit document metadata");
        AnsiConsole.WriteLine();
        AnsiConsole.MarkupLine("[bold]Usage:[/]");
        AnsiConsole.MarkupLine("  pdfstudio meta <file.pdf>                       View metadata");
        AnsiConsole.MarkupLine("  pdfstudio meta <file.pdf> --title \"…\" --author \"…\"   Edit fields");
        AnsiConsole.WriteLine();
        AnsiConsole.MarkupLine("[bold]Edit options:[/]");
        AnsiConsole.MarkupLine("  --title/--author/--subject/--keywords/--creator <text>");
        AnsiConsole.MarkupLine("  --created/--modified <date|now>   Set a date (e.g. 2024-01-31)");
        AnsiConsole.MarkupLine("  --set KEY=VALUE                   Set a custom /Info key (repeatable)");
        AnsiConsole.MarkupLine("  --remove KEY                      Remove a custom key (repeatable)");
        AnsiConsole.MarkupLine("  --clear                          Clear all standard metadata");
        AnsiConsole.MarkupLine("[bold]Output:[/]");
        AnsiConsole.MarkupLine("  -o, --output <path>   Write here (default: \"<name> (edited).pdf\")");
        AnsiConsole.MarkupLine("  -i, --in-place        Overwrite the original");
        AnsiConsole.MarkupLine("  -p, --password <pw>   Password for an encrypted file");
    }
}
