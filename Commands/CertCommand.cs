using Spectre.Console;
using PdfStudio.App;
using PdfStudio.Pdf.Signing;

namespace PdfStudio.Commands;

/// <summary>Creates and inspects signing certificates (<c>cert new</c> / <c>cert info</c>).</summary>
internal static class CertCommand
{
    public static int RunAsync(string[] args)
    {
        var r = new ArgReader(args);
        if (r.WantsHelp) { PrintHelp(); return 0; }

        bool interactive = !r.Has("-y", "--yes");

        var name = r.Get("--name");
        var email = r.Get("--email");
        var password = r.Get("--password", "--pw");
        var output = r.Get("-o", "--out", "--output");
        int years = r.GetInt(5, "--years");

        var pos = r.Positionals();
        string sub = pos.Count > 0 ? pos[0].ToLowerInvariant() : "";

        // `cert info <file.pfx>` — describe an existing certificate.
        if (sub is "info" or "show")
        {
            var path = pos.Count > 1 ? Theme.CleanPath(pos[1]) : null;
            if (path is null)
            {
                if (!interactive) { AnsiConsole.MarkupLine("[red]✘ Specify a .pfx file.[/]"); return 1; }
                path = Theme.CleanPath(AnsiConsole.Ask<string>("[bold]Certificate (.pfx) path:[/]"));
            }
            password ??= interactive ? Theme.SecretPrompt("Certificate password:", allowEmpty: true) : null;

            Theme.Heading($"Certificate · {Path.GetFileName(path)}");
            AnsiConsole.WriteLine();
            var cert = CertificateService.LoadPfx(path, string.IsNullOrEmpty(password) ? null : password);
            Render(CertificateService.Describe(cert));
            return 0;
        }

        // `cert export <file.pfx> -o public.cer` — write the shareable public certificate.
        if (sub is "export")
        {
            var path = pos.Count > 1 ? Theme.CleanPath(pos[1]) : null;
            if (path is null)
            {
                if (!interactive) { AnsiConsole.MarkupLine("[red]✘ Specify the .pfx to export from.[/]"); return 1; }
                path = Theme.CleanPath(AnsiConsole.Ask<string>("[bold]Certificate (.pfx) path:[/]"));
            }
            password ??= interactive ? Theme.SecretPrompt("Certificate password:", allowEmpty: true) : null;

            var cert = CertificateService.LoadPfx(path, string.IsNullOrEmpty(password) ? null : password);
            var cer = Theme.CleanPath(output ?? Path.ChangeExtension(path, ".cer"));
            CertificateService.ExportPublicCertificate(cert, cer);

            Theme.Success("Public certificate exported",
                ("Name", Markup.Escape(CertificateService.CommonNameOf(cert))),
                ("Output", $"[{Theme.Accent} bold]{Markup.Escape(Path.GetFullPath(cer))}[/]"));
            AnsiConsole.WriteLine();
            AnsiConsole.MarkupLine("[dim]Send this .cer to anyone who needs to verify your signature. In Acrobat they[/]");
            AnsiConsole.MarkupLine("[dim]import it once (Signature panel → certificate details → Trust → Add to Trusted[/]");
            AnsiConsole.MarkupLine("[dim]Identities); after that your signature shows as valid for them. The private key[/]");
            AnsiConsole.MarkupLine("[dim]stays with you — a .cer carries only the public half.[/]");
            return 0;
        }

        if (sub is not ("new" or "create" or ""))
        {
            AnsiConsole.MarkupLine(
                $"[red]✘ Unknown subcommand '{Markup.Escape(sub)}'. Use: cert new | cert info | cert export[/]");
            return 1;
        }

        Theme.Heading("Create a signing certificate");
        AnsiConsole.WriteLine();

        if (string.IsNullOrWhiteSpace(name))
        {
            if (!interactive) { AnsiConsole.MarkupLine("[red]✘ Provide --name \"Your Name\".[/]"); return 1; }
            name = AnsiConsole.Ask<string>("[bold]Name to sign as:[/]");
        }

        if (string.IsNullOrWhiteSpace(output))
        {
            output = interactive
                ? AnsiConsole.Ask("[bold]Save certificate to:[/]", $"{Slug(name)}.pfx")
                : $"{Slug(name)}.pfx";
        }
        output = Theme.CleanPath(output);

        if (password is null)
        {
            if (!interactive) { AnsiConsole.MarkupLine("[red]✘ Provide --password <pw> to protect the .pfx.[/]"); return 1; }
            password = Theme.SecretPrompt("Password to protect the certificate:", allowEmpty: true);
        }

        if (File.Exists(output) && interactive &&
            !AnsiConsole.Confirm($"[yellow]Overwrite[/] {Markup.Escape(Path.GetFileName(output))}?"))
        {
            AnsiConsole.MarkupLine("[yellow]Cancelled.[/]");
            return 1;
        }

        bool trust = r.Has("--trust");

        var made = CertificateService.CreateSelfSigned(name, email, years);
        CertificateService.ExportPfx(made, output, string.IsNullOrEmpty(password) ? null : password);

        // Always drop the shareable public certificate beside the key — it is what a recipient
        // trusts, and having it ready removes a step later.
        var cerPath = Path.ChangeExtension(output, ".cer");
        CertificateService.ExportPublicCertificate(made, cerPath);

        bool trusted = trust && CertificateService.InstallToTrustedRoot(made);
        var info = CertificateService.Describe(made);

        Theme.Success("Certificate created",
            ("Name", Markup.Escape(info.CommonName)),
            ("Valid", $"{info.NotBefore:yyyy-MM-dd} → {info.NotAfter:yyyy-MM-dd}"),
            ("Type", trusted ? "self-signed, trusted on this computer" : "[yellow]self-signed[/]"),
            ("Key", $"[{Theme.Accent} bold]{Markup.Escape(Path.GetFullPath(output))}[/]"),
            ("Share", $"[{Theme.Accent} bold]{Markup.Escape(Path.GetFullPath(cerPath))}[/]"));

        AnsiConsole.WriteLine();
        AnsiConsole.MarkupLine("[yellow]This certificate is self-signed[/] — the same kind Acrobat makes for a personal");
        AnsiConsole.MarkupLine("digital ID. Signatures made with it prove the document has not been altered.");
        if (trusted)
            AnsiConsole.MarkupLine("It is now trusted on [bold]this computer[/]. Anyone else must trust it once:");
        else
            AnsiConsole.MarkupLine("Readers show the signer as [yellow]not trusted[/] until they trust it once:");
        AnsiConsole.MarkupLine($"send them [white]{Markup.Escape(Path.GetFileName(cerPath))}[/] to import into their trusted identities.");
        AnsiConsole.MarkupLine("[dim](For signatures everyone trusts automatically, use a certificate from a CA.)[/]");
        AnsiConsole.WriteLine();
        AnsiConsole.MarkupLine($"[dim]Sign with:[/] pdfstudio sign file.pdf --cert {Markup.Escape(Path.GetFileName(output))}");
        return 0;
    }

    private static void Render(CertificateInfo c)
    {
        var t = new Table().Border(TableBorder.Rounded).BorderColor(Color.Grey);
        t.AddColumn($"[{Theme.Accent}]Certificate[/]");
        t.AddColumn("");
        t.AddRow("[dim]Name[/]", Markup.Escape(c.CommonName));
        t.AddRow("[dim]Subject[/]", Markup.Escape(c.Subject));
        t.AddRow("[dim]Issuer[/]", Markup.Escape(c.Issuer));
        t.AddRow("[dim]Valid from[/]", $"{c.NotBefore:yyyy-MM-dd}");
        t.AddRow("[dim]Valid to[/]", c.Expired
            ? $"[red]{c.NotAfter:yyyy-MM-dd} (expired)[/]"
            : $"{c.NotAfter:yyyy-MM-dd}");
        t.AddRow("[dim]Self-signed[/]", c.SelfSigned ? "[yellow]yes (untrusted by default)[/]" : "no");
        t.AddRow("[dim]Private key[/]", c.HasPrivateKey ? "[green]yes (can sign)[/]" : "[red]no (cannot sign)[/]");
        t.AddRow("[dim]Thumbprint[/]", Markup.Escape(c.Thumbprint));
        AnsiConsole.Write(t);
    }

    private static string Slug(string s)
    {
        var chars = s.Trim().ToLowerInvariant()
            .Select(ch => char.IsLetterOrDigit(ch) ? ch : '-').ToArray();
        var slug = new string(chars).Trim('-');
        while (slug.Contains("--")) slug = slug.Replace("--", "-");
        return string.IsNullOrEmpty(slug) ? "signing-certificate" : slug;
    }

    public static void PrintHelp()
    {
        AnsiConsole.MarkupLine($"[{Theme.Accent} bold]pdfstudio cert[/] — create or inspect a signing certificate");
        AnsiConsole.WriteLine();
        AnsiConsole.MarkupLine("[bold]Usage:[/]  pdfstudio cert new --name \"Your Name\" --password <pw> [[-o cert.pfx]] [[--trust]]");
        AnsiConsole.MarkupLine("        pdfstudio cert info <cert.pfx>");
        AnsiConsole.MarkupLine("        pdfstudio cert export <cert.pfx> [[-o public.cer]]");
        AnsiConsole.WriteLine();
        AnsiConsole.MarkupLine("[bold]cert new:[/]");
        AnsiConsole.MarkupLine("  --name <text>        Name to sign as (the certificate's CN)");
        AnsiConsole.MarkupLine("  --email <address>    Optional email to embed");
        AnsiConsole.MarkupLine("  --years <n>          Validity in years (default 5)");
        AnsiConsole.MarkupLine("  --password <pw>      Password protecting the .pfx");
        AnsiConsole.MarkupLine("  --trust              Also trust it on this computer (raises a Windows prompt)");
        AnsiConsole.MarkupLine("  -o, --out <path>     Where to write it (default: <name>.pfx; a .cer is written too)");
        AnsiConsole.WriteLine();
        AnsiConsole.MarkupLine("[bold]cert export:[/] write the public .cer to share so others can trust your signature.");
        AnsiConsole.WriteLine();
        AnsiConsole.MarkupLine("[dim]Self-signed certificates prove the document was not altered, but readers[/]");
        AnsiConsole.MarkupLine("[dim]show them as untrusted until trusted. Use a CA certificate for public trust.[/]");
    }
}
