using Spectre.Console;
using PdfStudio.App;
using PdfStudio.Pdf;
using PdfStudio.Pdf.Signing;

namespace PdfStudio.Commands;

/// <summary>Inspects a PDF: pages, size, version, encryption, permissions, metadata.</summary>
internal static class InfoCommand
{
    public static int RunAsync(string[] args)
    {
        var r = new ArgReader(args);
        if (r.WantsHelp) { PrintHelp(); return 0; }

        bool interactive = !r.Has("-y", "--yes");
        var password = r.Get("-p", "--password");
        var pos = r.Positionals();

        var input = Theme.ResolveInputPdf(pos.Count > 0 ? pos[0] : null, interactive);
        if (input is null) return 1;

        Theme.Heading($"Info · {Path.GetFileName(input)}");
        AnsiConsole.WriteLine();

        using var doc = PdfDocumentAccess.TryOpenForImport(input, password, interactive, out var wasEncrypted);
        if (doc is null) return 1;

        var info = PdfInfoService.Read(doc, wasEncrypted);
        Render(input, info);
        return 0;
    }

    private static void Render(string path, PdfInfo info)
    {
        static string Val(string s) => string.IsNullOrWhiteSpace(s) ? "[dim]—[/]" : Markup.Escape(s);
        static string Date(DateTime? d) => d is null ? "[dim]—[/]" : Markup.Escape(d.Value.ToString("yyyy-MM-dd HH:mm"));

        var doc = new Table().Border(TableBorder.Rounded).BorderColor(Color.Grey);
        doc.AddColumn($"[{Theme.Accent}]Document[/]");
        doc.AddColumn("");
        doc.AddRow("[dim]File[/]", Markup.Escape(Path.GetFileName(path)));
        doc.AddRow("[dim]Size[/]", PdfDocumentAccess.FormatSize(new FileInfo(path).Length));
        doc.AddRow("[dim]PDF version[/]", Markup.Escape(info.Version));
        doc.AddRow("[dim]Pages[/]", info.PageCount.ToString());
        doc.AddRow("[dim]Page size[/]", Markup.Escape(info.PageSize));
        doc.AddRow("[dim]Encrypted[/]", info.Encrypted ? "[yellow]yes[/]" : "no");
        AnsiConsole.Write(doc);

        if (info.Encrypted)
        {
            var perms = new Table().Border(TableBorder.Rounded).BorderColor(Color.Grey);
            perms.AddColumn($"[{Theme.Accent}]Permission[/]");
            perms.AddColumn("");
            foreach (var p in info.Permissions)
                perms.AddRow(Markup.Escape(p.Name), p.Allowed ? "[green]allowed[/]" : "[red]denied[/]");
            AnsiConsole.Write(perms);
        }

        // Signatures — only when the document actually has some (mirrors the permissions table).
        // Verification reads the raw file, which an encrypted document won't allow; never let
        // that sink `info`.
        try
        {
            var sigs = PdfSignatureInspector.Read(path);
            if (sigs.Count > 0) VerifyCommand.Render(sigs);
        }
        catch { /* unreadable signatures are reported by `verify`, not here */ }

        var m = info.Metadata;
        var meta = new Table().Border(TableBorder.Rounded).BorderColor(Color.Grey);
        meta.AddColumn($"[{Theme.Accent}]Metadata[/]");
        meta.AddColumn("");
        meta.AddRow("[dim]Title[/]", Val(m.Title));
        meta.AddRow("[dim]Author[/]", Val(m.Author));
        meta.AddRow("[dim]Subject[/]", Val(m.Subject));
        meta.AddRow("[dim]Keywords[/]", Val(m.Keywords));
        meta.AddRow("[dim]Creator[/]", Val(m.Creator));
        meta.AddRow("[dim]Producer[/]", Val(m.Producer));
        meta.AddRow("[dim]Created[/]", Date(m.Created));
        meta.AddRow("[dim]Modified[/]", Date(m.Modified));
        foreach (var (key, value) in info.CustomKeys)
            meta.AddRow($"[dim]{Markup.Escape(key)}[/]", Val(value));
        AnsiConsole.Write(meta);
        AnsiConsole.WriteLine();
    }

    public static void PrintHelp()
    {
        AnsiConsole.MarkupLine($"[{Theme.Accent} bold]pdfstudio info[/] — inspect a PDF's structure and metadata");
        AnsiConsole.WriteLine();
        AnsiConsole.MarkupLine("[bold]Usage:[/]  pdfstudio info <file.pdf>");
        AnsiConsole.MarkupLine("[bold]Options:[/]");
        AnsiConsole.MarkupLine("  -p, --password <pw>   Password for an encrypted file");
        AnsiConsole.MarkupLine("  -h, --help            Show this help");
    }
}
