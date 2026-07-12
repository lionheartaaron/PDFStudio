using PdfSharp.Drawing;
using Spectre.Console;
using PdfStudio.App;
using PdfStudio.Pdf;
using PdfStudio.Pdf.Signing;

namespace PdfStudio.Commands;

/// <summary>Digitally signs a PDF with an X.509 certificate (standard adbe.pkcs7.detached).</summary>
internal static class SignCommand
{
    public static async Task<int> RunAsync(string[] args)
    {
        var r = new ArgReader(args);
        if (r.WantsHelp) { PrintHelp(); return 0; }

        bool yes = r.Has("-y", "--yes");
        bool interactive = !yes;

        var certPath = r.Get("--cert", "--certificate");
        var certPw = r.Get("--cert-password", "--cert-pw");
        var idArg = r.Get("--id");
        bool listIds = r.Has("--list-ids");
        var reason = r.Get("--reason");
        var location = r.Get("--location");
        var contact = r.Get("--contact");
        var imagePath = r.Get("--image");
        var tsa = r.Get("--tsa", "--timestamp");
        var rectArg = r.Get("--rect");
        var field = r.Get("--field");
        int page = r.GetInt(1, "--page");
        bool invisible = r.Has("--invisible");
        var output = r.Get("-o", "--output");
        bool inPlace = r.Has("-i", "--in-place");

        // `sign --list-ids` — show the digital IDs already on this computer, then stop.
        if (listIds)
        {
            ListInstalledIds();
            return 0;
        }

        var pos = r.Positionals();
        var input = Theme.ResolveInputPdf(pos.Count > 0 ? pos[0] : null, interactive);
        if (input is null) return 1;

        Theme.Heading($"Sign · {Path.GetFileName(input)}");
        AnsiConsole.WriteLine();

        // A document can carry a signature block per party. Show which are still open, and let the
        // signer pick — interactively when there is a real choice to make.
        var open = PdfIncrementalSigner.UnsignedFields(input);
        if (field is not null && !open.Contains(field))
        {
            AnsiConsole.MarkupLine($"[red]✘ No unsigned signature field named[/] [white]{Markup.Escape(field)}[/].");
            AnsiConsole.MarkupLine(open.Count == 0
                ? "[dim]  This PDF has no empty signature fields.[/]"
                : $"[dim]  Open fields:[/] {string.Join(", ", open.Select(Markup.Escape))}");
            return 1;
        }

        if (field is null && open.Count > 1)
        {
            if (!interactive)
            {
                AnsiConsole.MarkupLine("[red]✘ This PDF has more than one signature block — say which with --field.[/]");
                AnsiConsole.MarkupLine($"[dim]  Open fields:[/] {string.Join(", ", open.Select(Markup.Escape))}");
                return 1;
            }
            field = AnsiConsole.Prompt(
                new SelectionPrompt<string>()
                    .Title("Which signature block are you signing?")
                    .AddChoices(open));
        }

        // Resolve the signing identity: a digital ID already on this computer (--id), or a .pfx file.
        System.Security.Cryptography.X509Certificates.X509Certificate2? storeCert = null;
        if (!string.IsNullOrWhiteSpace(idArg))
        {
            try
            {
                storeCert = ResolveInstalledId(idArg);
            }
            catch (Exception ex)
            {
                AnsiConsole.MarkupLine($"[red]✘ {Markup.Escape(ex.Message)}[/]");
                AnsiConsole.MarkupLine("[dim]  See your installed IDs with:[/] pdfstudio sign --list-ids");
                return 1;
            }
        }

        // A certificate is the one thing we cannot invent.
        if (storeCert is null && string.IsNullOrWhiteSpace(certPath))
        {
            if (!interactive)
            {
                AnsiConsole.MarkupLine("[red]✘ Provide --cert <file.pfx>, or --id to use a digital ID on this computer.[/]");
                AnsiConsole.MarkupLine("[dim]  List installed IDs:[/] pdfstudio sign --list-ids   [dim]· create one:[/] pdfstudio cert new");
                return 1;
            }
            certPath = AnsiConsole.Ask<string>("[bold]Certificate (.pfx) path:[/]");
        }
        certPath = certPath is null ? "" : Theme.CleanPath(certPath);

        if (storeCert is null && certPw is null && interactive)
            certPw = Theme.SecretPrompt("Certificate password:", allowEmpty: true);

        var opts = new SignOptions
        {
            Certificate = storeCert,
            CertificatePath = certPath,
            CertificatePassword = string.IsNullOrEmpty(certPw) ? null : certPw,
            Reason = reason,
            Location = location,
            Contact = contact,
            Visible = !invisible,
            PageIndex = Math.Max(0, page - 1),
            TimestampUrl = tsa,
            FieldName = field,
        };

        if (!string.IsNullOrWhiteSpace(imagePath))
        {
            var img = Theme.CleanPath(imagePath);
            if (!File.Exists(img))
            {
                AnsiConsole.MarkupLine($"[red]✘ Signature image not found:[/] {Markup.Escape(img)}");
                return 1;
            }
            opts.SignatureImage = File.ReadAllBytes(img);
        }

        if (!string.IsNullOrWhiteSpace(rectArg))
            opts.Rectangle = ParseRect(rectArg);

        var outPath = PdfDocumentAccess.ResolveOutput(input, output, inPlace, "signed", yes, interactive);
        if (outPath is null) { AnsiConsole.MarkupLine("[yellow]Cancelled.[/]"); return 1; }

        string signer = await PdfSignService.SignAsync(input, opts, outPath);

        // Read the signatures back and verify them, so we report what is actually in the file
        // rather than merely that we tried. Every signature is checked, not just the new one —
        // the whole point of appending is that the earlier ones survive.
        var sigs = PdfSignatureInspector.Read(outPath);
        var mine = sigs.FirstOrDefault(s => s.FieldName == field) ?? sigs.LastOrDefault();

        string verdict = mine is null
            ? "[red]no signature found after signing[/]"
            : mine.Intact ? "[green]verified[/]"
            : $"[red]verification failed[/] [dim]{Markup.Escape(mine.Problem ?? "")}[/]";

        Theme.Success("PDF signed",
            ("Signer", Markup.Escape(signer)),
            ("Block", field is null ? "[dim]a new signature field[/]" : Markup.Escape(field)),
            ("Certificate", mine?.SelfSigned == true
                ? "[yellow]self-signed (readers will show it as untrusted until you trust it)[/]"
                : "issued by a certificate authority"),
            ("Signature", $"adbe.pkcs7.detached (SHA-256){(opts.TimestampUrl is null ? "" : ", timestamped")}"),
            ("Check", verdict),
            ("Output", $"[{Theme.Accent} bold]{Markup.Escape(outPath)}[/]"));

        if (sigs.Count > 1)
        {
            AnsiConsole.WriteLine();
            AnsiConsole.MarkupLine($"[dim]Signatures on this document ({sigs.Count}):[/]");
            foreach (var s in sigs)
                AnsiConsole.MarkupLine(
                    $"  {(s.Intact ? "[green]✔[/]" : "[red]✘[/]")} [white]{Markup.Escape(s.SignerName)}[/] "
                  + $"[dim]({Markup.Escape(s.FieldName)})[/]");
        }

        var remaining = PdfIncrementalSigner.UnsignedFields(outPath);
        if (remaining.Count > 0)
        {
            AnsiConsole.WriteLine();
            AnsiConsole.MarkupLine(
                $"[dim]Still to sign:[/] {string.Join(", ", remaining.Select(Markup.Escape))}");
            AnsiConsole.MarkupLine(
                "[dim]Send this file on — signing a remaining block appends to it and leaves[/]");
            AnsiConsole.MarkupLine("[dim]the signatures already on it intact.[/]");
        }
        return 0;
    }

    /// <summary>Prints the signing IDs already installed on this computer.</summary>
    private static void ListInstalledIds()
    {
        Theme.Heading("Digital IDs on this computer");
        AnsiConsole.WriteLine();

        var ids = CertificateService.ListInstalledSigningIds();
        if (ids.Count == 0)
        {
            AnsiConsole.MarkupLine("[dim]No signing IDs found in your personal certificate store.[/]");
            AnsiConsole.MarkupLine("[dim]Create one with:[/] pdfstudio cert new --name \"Your Name\" --trust");
            return;
        }

        var t = new Table().Border(TableBorder.Rounded).BorderColor(Color.Grey);
        t.AddColumn($"[{Theme.Accent}]Name[/]");
        t.AddColumn("Expires");
        t.AddColumn("Trusted here");
        t.AddColumn("[dim]Thumbprint[/]");
        foreach (var id in ids)
            t.AddRow(
                Markup.Escape(id.CommonName),
                $"{id.NotAfter:yyyy-MM-dd}",
                id.TrustedHere ? "[green]yes[/]" : "[yellow]no[/]",
                $"[dim]{id.Thumbprint}[/]");
        AnsiConsole.Write(t);

        AnsiConsole.WriteLine();
        AnsiConsole.MarkupLine("[dim]Sign with one:[/] pdfstudio sign file.pdf --id \"<name or thumbprint>\"");
    }

    /// <summary>Finds an installed digital ID by thumbprint or by a case-insensitive name match.</summary>
    private static System.Security.Cryptography.X509Certificates.X509Certificate2 ResolveInstalledId(string idArg)
    {
        var ids = CertificateService.ListInstalledSigningIds();

        // Exact thumbprint first (unambiguous), then a unique name match.
        var byThumb = ids.FirstOrDefault(i =>
            string.Equals(i.Thumbprint, new string(idArg.Where(Uri.IsHexDigit).ToArray()),
                StringComparison.OrdinalIgnoreCase));
        if (byThumb is not null) return CertificateService.LoadFromStore(byThumb.Thumbprint);

        var byName = ids.Where(i => i.CommonName.Contains(idArg, StringComparison.OrdinalIgnoreCase)).ToList();
        if (byName.Count == 1) return CertificateService.LoadFromStore(byName[0].Thumbprint);
        if (byName.Count > 1)
            throw new InvalidOperationException(
                $"“{idArg}” matches {byName.Count} IDs — use the thumbprint to be exact.");

        throw new InvalidOperationException($"No installed digital ID matches “{idArg}”.");
    }

    /// <summary>Parses <c>x,y,w,h</c> in PDF points (origin bottom-left).</summary>
    private static XRect ParseRect(string s)
    {
        var p = s.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (p.Length != 4 || !p.All(v => double.TryParse(v, out _)))
            throw new FormatException($"--rect expects x,y,w,h in points, got '{s}'.");
        var v2 = p.Select(double.Parse).ToArray();
        if (v2[2] <= 0 || v2[3] <= 0)
            throw new FormatException("--rect width and height must be positive.");
        return new XRect(v2[0], v2[1], v2[2], v2[3]);
    }

    public static void PrintHelp()
    {
        AnsiConsole.MarkupLine($"[{Theme.Accent} bold]pdfstudio sign[/] — digitally sign a PDF (PDF-standard adbe.pkcs7.detached)");
        AnsiConsole.WriteLine();
        AnsiConsole.MarkupLine("[bold]Usage:[/]  pdfstudio sign <file.pdf> --cert <cert.pfx> [[--reason \"...\"]]");
        AnsiConsole.WriteLine();
        AnsiConsole.MarkupLine("[bold]Identity (one of):[/]");
        AnsiConsole.MarkupLine("  --id <name|thumbprint>  Use a digital ID already on this computer (--list-ids to see them)");
        AnsiConsole.MarkupLine("  --cert <file.pfx>       Sign with a certificate file (create one: pdfstudio cert new)");
        AnsiConsole.MarkupLine("  --cert-password <pw>    Its password (prompted if omitted)");
        AnsiConsole.MarkupLine("  --list-ids              List the digital IDs installed on this computer");
        AnsiConsole.MarkupLine("[bold]Signature details:[/]");
        AnsiConsole.MarkupLine("  --reason <text>         Why the document is being signed");
        AnsiConsole.MarkupLine("  --location <text>       Where it was signed");
        AnsiConsole.MarkupLine("  --contact <text>        Signer contact info");
        AnsiConsole.MarkupLine("  --tsa <url>             Add a trusted RFC-3161 timestamp (needs internet)");
        AnsiConsole.MarkupLine("[bold]Which block:[/]");
        AnsiConsole.MarkupLine("  --field <name>          Sign this signature block (a two-party document has one each)");
        AnsiConsole.MarkupLine("[bold]Visible block:[/]");
        AnsiConsole.MarkupLine("  --page <n>              Page to draw it on (default 1, only when the PDF has no block)");
        AnsiConsole.MarkupLine("  --rect <x,y,w,h>        Position in points, origin bottom-left");
        AnsiConsole.MarkupLine("  --image <sig.png>       A drawn/scanned signature to show in the block");
        AnsiConsole.MarkupLine("  --invisible             Sign cryptographically, draw nothing");
        AnsiConsole.MarkupLine("[bold]Output:[/]");
        AnsiConsole.MarkupLine("  -o, --output <path>     Write here (default: \"<name> (signed).pdf\")");
        AnsiConsole.MarkupLine("  -i, --in-place          Overwrite the original");
    }
}
