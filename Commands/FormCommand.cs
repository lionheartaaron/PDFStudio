using System.Text.Json;
using PdfSharp.Drawing;
using Spectre.Console;
using PdfStudio.App;
using PdfStudio.Pdf;
using PdfStudio.Pdf.Forms;

namespace PdfStudio.Commands;

/// <summary>Lists, fills, flattens and creates AcroForm fields (<c>form list|fill|flatten|add</c>).</summary>
internal static class FormCommand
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
        bool alsoFlatten = r.Has("--flatten");
        var dataPath = r.Get("--data");
        var fromPath = r.Get("--from");

        // Repeatable --set KEY=VALUE (ArgReader.Get consumes one occurrence at a time).
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        for (string? kv; (kv = r.Get("--set")) is not null and { Length: > 0 };)
        {
            int eq = kv.IndexOf('=');
            if (eq <= 0) throw new FormatException($"--set expects KEY=VALUE, got '{kv}'.");
            values[kv[..eq]] = kv[(eq + 1)..];
        }

        var pos = r.Positionals();

        // The sub-verb is optional and may come before or after the file.
        string sub = "list";
        int fileAt = 0;
        if (pos.Count > 0 && IsSubVerb(pos[0])) { sub = pos[0].ToLowerInvariant(); fileAt = 1; }

        var input = Theme.ResolveInputPdf(pos.Count > fileAt ? pos[fileAt] : null, interactive);
        if (input is null) return 1;

        return sub switch
        {
            "list" or "info" or "fields" => List(input, password, interactive),
            "fill" => Fill(input, password, values, dataPath, alsoFlatten, output, inPlace, yes, interactive),
            "flatten" => Flatten(input, password, output, inPlace, yes, interactive),
            "add" => Add(input, password, fromPath, output, inPlace, yes, interactive),
            _ => Unknown(sub),
        };

        static bool IsSubVerb(string s) =>
            s.ToLowerInvariant() is "list" or "info" or "fields" or "fill" or "flatten" or "add";

        static int Unknown(string s)
        {
            AnsiConsole.MarkupLine($"[red]✘ Unknown subcommand '{Markup.Escape(s)}'. Use: list | fill | flatten | add[/]");
            return 1;
        }
    }

    // ---------------------------------------------------------------- list

    private static int List(string input, string? password, bool interactive)
    {
        Theme.Heading($"Form · {Path.GetFileName(input)}");
        AnsiConsole.WriteLine();

        using var doc = PdfDocumentAccess.TryOpenForImport(input, password, interactive);
        if (doc is null) return 1;

        var fields = PdfFormService.List(doc);
        Render(fields);
        return 0;
    }

    /// <summary>Renders the field table. Shared with the interactive fill flow.</summary>
    private static void Render(IReadOnlyList<FormField> fields)
    {
        if (fields.Count == 0)
        {
            AnsiConsole.MarkupLine("[dim]This PDF has no form fields.[/]");
            AnsiConsole.MarkupLine("[dim]Add some with:[/] pdfstudio form add <file.pdf> --from fields.json");
            return;
        }

        var t = new Table().Border(TableBorder.Rounded).BorderColor(Color.Grey);
        t.AddColumn($"[{Theme.Accent}]Field[/]");
        t.AddColumn("Type");
        t.AddColumn("Value");
        t.AddColumn("Page");
        t.AddColumn("");

        foreach (var f in fields)
        {
            var notes = new List<string>();
            if (f.Required) notes.Add("[yellow]required[/]");
            if (f.ReadOnly) notes.Add("[dim]read-only[/]");
            if (f.Options.Count > 0) notes.Add($"[dim]{Markup.Escape(string.Join(" / ", f.Options))}[/]");

            t.AddRow(
                Markup.Escape(f.Name),
                f.Kind.ToString().ToLowerInvariant(),
                string.IsNullOrEmpty(f.Value) ? "[dim]—[/]" : Markup.Escape(f.Value),
                (f.PageIndex + 1).ToString(),
                notes.Count == 0 ? "" : string.Join(", ", notes));
        }
        AnsiConsole.Write(t);

        int fillable = fields.Count(f => f.Kind is not (FormFieldKind.Signature or FormFieldKind.PushButton) && !f.ReadOnly);
        AnsiConsole.WriteLine();
        AnsiConsole.MarkupLine($"[dim]{fields.Count} field(s), {fillable} fillable.[/]");
    }

    // ---------------------------------------------------------------- fill

    private static int Fill(
        string input, string? password, Dictionary<string, string> values, string? dataPath,
        bool alsoFlatten, string? output, bool inPlace, bool yes, bool interactive)
    {
        Theme.Heading($"Fill · {Path.GetFileName(input)}");
        AnsiConsole.WriteLine();

        if (!string.IsNullOrWhiteSpace(dataPath))
            foreach (var (k, v) in ReadDataFile(Theme.CleanPath(dataPath)))
                values[k] = v;

        using var doc = PdfDocumentAccess.TryOpenForEdit(input, password, interactive);
        if (doc is null) return 1;

        var fields = PdfFormService.List(doc);
        if (fields.Count == 0)
        {
            AnsiConsole.MarkupLine("[red]✘ This PDF has no form fields to fill.[/]");
            return 1;
        }

        // Nothing supplied → prompt for each fillable field (the "prompts when you leave
        // arguments out" behaviour the other commands have).
        if (values.Count == 0)
        {
            if (!interactive)
            {
                Render(fields);
                AnsiConsole.MarkupLine("[red]✘ Provide --set KEY=VALUE (repeatable) or --data values.json.[/]");
                return 1;
            }

            foreach (var f in fields)
            {
                if (f.ReadOnly || f.Kind is FormFieldKind.Signature or FormFieldKind.PushButton) continue;

                string answer = f.Kind switch
                {
                    FormFieldKind.CheckBox => AnsiConsole.Confirm($"[bold]{Markup.Escape(f.Name)}[/]?", false) ? "Yes" : "Off",
                    FormFieldKind.ComboBox or FormFieldKind.ListBox or FormFieldKind.RadioGroup when f.Options.Count > 0 =>
                        AnsiConsole.Prompt(new SelectionPrompt<string>()
                            .Title($"[bold]{Markup.Escape(f.Name)}[/]")
                            .HighlightStyle(Theme.Accent)
                            .AddChoices(f.Options)),
                    _ => AnsiConsole.Prompt(new TextPrompt<string>($"[bold]{Markup.Escape(f.Name)}:[/]")
                            .PromptStyle(Theme.Accent).AllowEmpty()),
                };

                if (!string.IsNullOrEmpty(answer)) values[f.Name] = answer;
            }

            if (values.Count == 0) { AnsiConsole.MarkupLine("[yellow]Nothing to fill.[/]"); return 1; }
            AnsiConsole.WriteLine();
        }

        int filled = PdfFormService.Fill(doc, values, out var unknown);

        if (unknown.Count > 0)
        {
            AnsiConsole.MarkupLine(
                $"[red]✘ No such field(s):[/] {Markup.Escape(string.Join(", ", unknown))}");
            AnsiConsole.MarkupLine("[dim]Run `pdfstudio form list` to see the field names.[/]");
            return 1;
        }

        int flattened = alsoFlatten ? PdfFormService.Flatten(doc) : 0;

        var outPath = PdfDocumentAccess.ResolveOutput(
            input, output, inPlace, alsoFlatten ? "filled" : "filled", yes, interactive);
        if (outPath is null) { AnsiConsole.MarkupLine("[yellow]Cancelled.[/]"); return 1; }

        doc.Save(outPath);

        Theme.Success("Form filled",
            ("Fields set", filled.ToString()),
            ("Flattened", alsoFlatten
                ? $"yes — {flattened} field(s) burned in, no longer editable"
                : "[dim]no (still editable)[/]"),
            ("Output", $"[{Theme.Accent} bold]{Markup.Escape(outPath)}[/]"));
        return 0;
    }

    // ---------------------------------------------------------------- flatten

    private static int Flatten(
        string input, string? password, string? output, bool inPlace, bool yes, bool interactive)
    {
        Theme.Heading($"Flatten · {Path.GetFileName(input)}");
        AnsiConsole.WriteLine();

        using var doc = PdfDocumentAccess.TryOpenForEdit(input, password, interactive);
        if (doc is null) return 1;

        if (!PdfFormService.HasForm(doc))
        {
            AnsiConsole.MarkupLine("[red]✘ This PDF has no form fields to flatten.[/]");
            return 1;
        }

        var outPath = PdfDocumentAccess.ResolveOutput(input, output, inPlace, "flattened", yes, interactive);
        if (outPath is null) { AnsiConsole.MarkupLine("[yellow]Cancelled.[/]"); return 1; }

        int flattened = PdfFormService.Flatten(doc);
        doc.Save(outPath);

        Theme.Success("Form flattened",
            ("Fields burned in", flattened.ToString()),
            ("Result", "the values are now page content — the form is no longer editable"),
            ("Output", $"[{Theme.Accent} bold]{Markup.Escape(outPath)}[/]"));
        return 0;
    }

    // ---------------------------------------------------------------- add

    private static int Add(
        string input, string? password, string? fromPath, string? output, bool inPlace, bool yes, bool interactive)
    {
        Theme.Heading($"Add fields · {Path.GetFileName(input)}");
        AnsiConsole.WriteLine();

        if (string.IsNullOrWhiteSpace(fromPath))
        {
            AnsiConsole.MarkupLine("[red]✘ Provide --from <fields.json>.[/]");
            AnsiConsole.WriteLine();
            PrintFieldsJsonExample();
            return 1;
        }

        var specs = ReadFieldSpecs(Theme.CleanPath(fromPath));
        if (specs.Count == 0)
        {
            AnsiConsole.MarkupLine("[red]✘ No fields in that file.[/]");
            return 1;
        }

        using var doc = PdfDocumentAccess.TryOpenForEdit(input, password, interactive);
        if (doc is null) return 1;

        int added = PdfFormBuilder.AddFields(doc, specs);

        var outPath = PdfDocumentAccess.ResolveOutput(input, output, inPlace, "form", yes, interactive);
        if (outPath is null) { AnsiConsole.MarkupLine("[yellow]Cancelled.[/]"); return 1; }

        doc.Save(outPath);

        Theme.Success("Fields added",
            ("Fields", added.ToString()),
            ("Output", $"[{Theme.Accent} bold]{Markup.Escape(outPath)}[/]"));
        return 0;
    }

    // ---------------------------------------------------------------- data files

    /// <summary>A JSON object of name → value, or a .txt/.properties of KEY=VALUE lines.</summary>
    private static Dictionary<string, string> ReadDataFile(string path)
    {
        if (!File.Exists(path))
            throw new InvalidOperationException($"Data file not found: {path}");

        var text = File.ReadAllText(path);
        var result = new Dictionary<string, string>(StringComparer.Ordinal);

        if (Path.GetExtension(path).Equals(".json", StringComparison.OrdinalIgnoreCase))
        {
            using var json = JsonDocument.Parse(text);
            foreach (var p in json.RootElement.EnumerateObject())
                result[p.Name] = p.Value.ValueKind switch
                {
                    JsonValueKind.True => "Yes",
                    JsonValueKind.False => "Off",
                    JsonValueKind.Null => "",
                    JsonValueKind.String => p.Value.GetString() ?? "",
                    _ => p.Value.ToString(),
                };
            return result;
        }

        foreach (var line in text.Split('\n'))
        {
            var l = line.Trim();
            if (l.Length == 0 || l.StartsWith('#')) continue;
            int eq = l.IndexOf('=');
            if (eq > 0) result[l[..eq].Trim()] = l[(eq + 1)..].Trim();
        }
        return result;
    }

    /// <summary>The JSON shape accepted by <c>form add --from</c>.</summary>
    private sealed class FieldSpec
    {
        public string? Type { get; set; }
        public string? Name { get; set; }
        public int Page { get; set; } = 1;          // 1-based, as the user sees it
        public double[]? Rect { get; set; }         // [x, y, w, h] in points, origin bottom-left
        public string? Value { get; set; }
        public string[]? Options { get; set; }
        public bool Required { get; set; }
        public bool ReadOnly { get; set; }
        public bool Multiline { get; set; }
        public double FontSize { get; set; } = 10;
    }

    private static List<NewField> ReadFieldSpecs(string path)
    {
        if (!File.Exists(path))
            throw new InvalidOperationException($"Field definition file not found: {path}");

        var opts = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        var specs = JsonSerializer.Deserialize<List<FieldSpec>>(File.ReadAllText(path), opts)
            ?? throw new FormatException("Could not read that field definition file.");

        var fields = new List<NewField>(specs.Count);
        foreach (var s in specs)
        {
            if (string.IsNullOrWhiteSpace(s.Name))
                throw new FormatException("Every field needs a \"name\".");
            if (s.Rect is not { Length: 4 })
                throw new FormatException($"Field '{s.Name}' needs \"rect\": [x, y, width, height].");

            if (!Enum.TryParse<FormFieldKind>(s.Type ?? "Text", ignoreCase: true, out var kind))
                throw new FormatException(
                    $"Field '{s.Name}' has unknown type '{s.Type}'. Use: text, checkbox, radiogroup, combobox, listbox, signature.");

            fields.Add(new NewField(
                Kind: kind,
                Name: s.Name,
                PageIndex: Math.Max(0, s.Page - 1),
                Rect: new XRect(s.Rect[0], s.Rect[1], s.Rect[2], s.Rect[3]),
                Value: s.Value,
                Options: s.Options,
                Required: s.Required,
                ReadOnly: s.ReadOnly,
                Multiline: s.Multiline,
                FontSize: s.FontSize));
        }
        return fields;
    }

    private static void PrintFieldsJsonExample()
    {
        AnsiConsole.MarkupLine("[bold]fields.json[/] [dim](rect is [[x, y, width, height]] in points, origin bottom-left)[/]");
        AnsiConsole.WriteLine();
        AnsiConsole.MarkupLine("""
            [dim][[
              { "type": "text",      "name": "FullName", "page": 1, "rect": [[160, 700, 240, 20]] },
              { "type": "text",      "name": "Notes",    "page": 1, "rect": [[160, 620, 240, 60]], "multiline": true },
              { "type": "checkbox",  "name": "Agree",    "page": 1, "rect": [[62, 580, 16, 16]] },
              { "type": "combobox",  "name": "Plan",     "page": 1, "rect": [[160, 540, 160, 20]],
                "options": [["Standard", "Premium"]] },
              { "type": "signature", "name": "Signature1","page": 1, "rect": [[60, 440, 200, 60]] }
            ]][/]
            """);
    }

    public static void PrintHelp()
    {
        AnsiConsole.MarkupLine($"[{Theme.Accent} bold]pdfstudio form[/] — list, fill, flatten or create PDF form fields");
        AnsiConsole.WriteLine();
        AnsiConsole.MarkupLine("[bold]Usage:[/]  pdfstudio form [[list]] <file.pdf>");
        AnsiConsole.MarkupLine("        pdfstudio form fill <file.pdf> --set Name=Aaron --set Agree=Yes");
        AnsiConsole.MarkupLine("        pdfstudio form flatten <file.pdf>");
        AnsiConsole.MarkupLine("        pdfstudio form add <file.pdf> --from fields.json");
        AnsiConsole.WriteLine();
        AnsiConsole.MarkupLine("[bold]list[/]      Show every field, its type, value and page (the default)");
        AnsiConsole.MarkupLine("[bold]fill[/]      Set values. With no --set, prompts for each field.");
        AnsiConsole.MarkupLine("  --set KEY=VALUE   Repeatable");
        AnsiConsole.MarkupLine("  --data <file>     A JSON object, or KEY=VALUE lines");
        AnsiConsole.MarkupLine("  --flatten         Also burn the values in (no longer editable)");
        AnsiConsole.MarkupLine("[bold]flatten[/]   Burn current values into the page; remove the form");
        AnsiConsole.MarkupLine("[bold]add[/]       Create fields from a JSON spec (--from fields.json)");
        AnsiConsole.WriteLine();
        AnsiConsole.MarkupLine("[bold]Output:[/]");
        AnsiConsole.MarkupLine("  -o, --output <path>   Write here (default: \"<name> (filled).pdf\" etc.)");
        AnsiConsole.MarkupLine("  -i, --in-place        Overwrite the original");
        AnsiConsole.MarkupLine("  -p, --password <pw>   Password for an encrypted file");
    }
}
