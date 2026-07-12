using Spectre.Console;

namespace PdfStudio.App;

/// <summary>
/// Shared visual identity for the PDFStudio CLI.
/// </summary>
internal static class Theme
{
    /// <summary>Spectre color name used for accents throughout the UI.</summary>
    public const string Accent = "steelblue1";

    /// <summary>Renders the PDFStudio banner with a subtitle rule.</summary>
    public static void Banner(string subtitle)
    {
        AnsiConsole.Write(
            new FigletText("PDFStudio")
                .Centered()
                .Color(Color.SteelBlue1));

        AnsiConsole.Write(new Rule($"[{Accent}]{subtitle}[/]").RuleStyle("grey").Centered());
        AnsiConsole.WriteLine();
    }

    /// <summary>Strips surrounding quotes/whitespace users often paste with a path.</summary>
    public static string CleanPath(string path) =>
        (path ?? string.Empty).Trim().Trim('"', '\'').Trim();

    /// <summary>Writes the left-justified accent rule used at the top of every command.</summary>
    public static void Heading(string title) =>
        AnsiConsole.Write(new Rule($"[{Accent}]{Markup.Escape(title)}[/]").RuleStyle("grey").LeftJustified());

    /// <summary>
    /// Renders the shared success block: a rule, a "✔ &lt;title&gt;" header, then
    /// dimmed label / value rows, closed by another rule. Values may contain markup.
    /// </summary>
    public static void Success(string title, params (string Label, string Value)[] rows)
    {
        AnsiConsole.WriteLine();
        AnsiConsole.Write(new Rule().RuleStyle("grey"));
        var table = new Table().NoBorder().HideHeaders().AddColumn("").AddColumn("");
        table.AddRow($"[green]✔ {Markup.Escape(title)}[/]", "");
        foreach (var (label, value) in rows)
            table.AddRow($"[dim]{Markup.Escape(label)}[/]", value);
        AnsiConsole.Write(table);
        AnsiConsole.Write(new Rule().RuleStyle("grey"));
        AnsiConsole.WriteLine();
    }

    /// <summary>Prompts for an existing file path, validating that it exists.</summary>
    public static string PromptPdfPath(string label = "PDF file path:") =>
        CleanPath(AnsiConsole.Prompt(
            new TextPrompt<string>($"[bold]{label}[/]")
                .PromptStyle(Accent)
                .ValidationErrorMessage("[red]Please enter a path.[/]")
                .Validate(p =>
                {
                    var clean = CleanPath(p);
                    return File.Exists(clean)
                        ? ValidationResult.Success()
                        : ValidationResult.Error($"[red]File not found:[/] {clean}");
                })));

    /// <summary>Prompts for a secret value (masked input).</summary>
    public static string SecretPrompt(string label, bool allowEmpty = false)
    {
        var prompt = new TextPrompt<string>($"[bold]{label}[/]").PromptStyle(Accent).Secret();
        if (allowEmpty) prompt.AllowEmpty();
        return AnsiConsole.Prompt(prompt);
    }

    /// <summary>
    /// Resolves and validates an input PDF path from a positional argument, or
    /// prompts for one when interactive. Prints a friendly error and returns
    /// <c>null</c> when the path is missing or does not exist.
    /// </summary>
    public static string? ResolveInputPdf(string? arg, bool interactive)
    {
        string path = arg is not null ? CleanPath(arg)
                    : interactive   ? PromptPdfPath()
                    : string.Empty;

        if (string.IsNullOrWhiteSpace(path))
        {
            AnsiConsole.MarkupLine("[red]✘ No input PDF was provided.[/]");
            return null;
        }
        if (!File.Exists(path))
        {
            AnsiConsole.MarkupLine($"[red]✘ File not found:[/] {Markup.Escape(path)}");
            return null;
        }
        return path;
    }
}
