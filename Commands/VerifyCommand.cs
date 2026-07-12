using Spectre.Console;
using PdfStudio.App;
using PdfStudio.Pdf.Signing;

namespace PdfStudio.Commands;

/// <summary>Reports the digital signatures in a PDF, and whether they hold up.</summary>
internal static class VerifyCommand
{
    public static int RunAsync(string[] args)
    {
        var r = new ArgReader(args);
        if (r.WantsHelp) { PrintHelp(); return 0; }

        bool interactive = !r.Has("-y", "--yes");
        var pos = r.Positionals();

        var input = Theme.ResolveInputPdf(pos.Count > 0 ? pos[0] : null, interactive);
        if (input is null) return 1;

        Theme.Heading($"Verify · {Path.GetFileName(input)}");
        AnsiConsole.WriteLine();

        IReadOnlyList<PdfSignatureDetails> sigs;
        try
        {
            sigs = PdfSignatureInspector.Read(input);
        }
        catch (Exception ex)
        {
            // A file too broken to parse is not a signature we can vouch for. Report it as a
            // failure (non-zero) rather than crashing — a corrupt or truncated file is exactly
            // what a tampering attempt might leave behind.
            AnsiConsole.MarkupLine($"[red]✘ This file could not be read as a valid PDF.[/]");
            AnsiConsole.MarkupLine($"[dim]  {Markup.Escape(ex.Message)}[/]");
            return 1;
        }

        Render(sigs);

        // Exit non-zero when a signature is present but broken — so scripts can gate on it.
        return sigs.Count > 0 && sigs.Any(s => !s.Intact) ? 1 : 0;
    }

    /// <summary>Renders the signature table. Shared with <c>info</c>.</summary>
    public static void Render(IReadOnlyList<PdfSignatureDetails> sigs)
    {
        if (sigs.Count == 0)
        {
            AnsiConsole.MarkupLine("[dim]This document is not digitally signed.[/]");
            return;
        }

        foreach (var s in sigs)
        {
            var t = new Table().Border(TableBorder.Rounded).BorderColor(Color.Grey);
            t.AddColumn($"[{Theme.Accent}]Signature[/]");
            t.AddColumn("");

            t.AddRow("[dim]Field[/]", Markup.Escape(s.FieldName));
            t.AddRow("[dim]Signed by[/]", Markup.Escape(s.SignerName));
            t.AddRow("[dim]Signed at[/]", s.SignedAt is null
                ? "[dim]—[/]" : Markup.Escape(s.SignedAt.Value.ToString("yyyy-MM-dd HH:mm")));
            t.AddRow("[dim]Reason[/]", Val(s.Reason));
            t.AddRow("[dim]Location[/]", Val(s.Location));
            t.AddRow("[dim]Format[/]", Markup.Escape(s.SubFilter.TrimStart('/')));

            t.AddRow("[dim]Integrity[/]", s.CryptographicallyValid
                ? "[green]signature verifies[/]"
                : "[red]signature does NOT verify[/]");
            t.AddRow("[dim]Coverage[/]", s switch
            {
                { CoversWholeDocument: true } => "[green]covers the whole document[/]",
                { SupersededBy: { } later } =>
                    $"[green]covers everything up to where {Markup.Escape(later)} counter-signed[/]",
                _ => "[red]does not cover the whole file — content was appended after signing[/]",
            });
            t.AddRow("[dim]Trust[/]", s switch
            {
                { TrustedOnThisMachine: true, SelfSigned: true } =>
                    "[green]trusted on this computer[/] [dim](self-signed; others must trust it too)[/]",
                { TrustedOnThisMachine: true } => "[green]trusted — chains to a root this computer trusts[/]",
                { SelfSigned: true } => "[yellow]self-signed — not trusted unless you trust this certificate[/]",
                _ => "[yellow]issued by a certificate authority this computer does not trust[/]",
            });

            t.AddRow("[dim]Verdict[/]", s switch
            {
                { Intact: true, SupersededBy: { } later } =>
                    $"[green bold]✔ intact[/] [dim]— then countersigned by {Markup.Escape(later)}[/]",
                { Intact: true } => "[green bold]✔ intact — not modified since signing[/]",
                _ => "[red bold]✘ NOT intact[/]",
            });

            if (s.Problem is not null)
                t.AddRow("[dim]Problem[/]", $"[red]{Markup.Escape(s.Problem)}[/]");

            AnsiConsole.Write(t);
        }

        if (sigs.Any(s => s.Intact && s.SelfSigned))
        {
            AnsiConsole.WriteLine();
            AnsiConsole.MarkupLine("[dim]A self-signed signature still proves the document has not been altered[/]");
            AnsiConsole.MarkupLine("[dim]since it was signed — it just doesn't prove who the signer is to a stranger.[/]");
        }

        static string Val(string? s) => string.IsNullOrWhiteSpace(s) ? "[dim]—[/]" : Markup.Escape(s);
    }

    public static void PrintHelp()
    {
        AnsiConsole.MarkupLine($"[{Theme.Accent} bold]pdfstudio verify[/] — check a PDF's digital signatures");
        AnsiConsole.WriteLine();
        AnsiConsole.MarkupLine("[bold]Usage:[/]  pdfstudio verify <file.pdf>");
        AnsiConsole.WriteLine();
        AnsiConsole.MarkupLine("Recomputes each signature's signed byte range and checks the PKCS#7 blob");
        AnsiConsole.MarkupLine("against it, so a single altered byte is detected.");
        AnsiConsole.MarkupLine("[dim]Exits 1 if a signature is present but does not hold up.[/]");
    }
}
