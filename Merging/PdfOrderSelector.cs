using Spectre.Console;
using PdfStudio.App;

namespace PdfStudio.Merging;

/// <summary>
/// Interactive PDF ordering selector built on Spectre.Console.
/// </summary>
public static class PdfOrderSelector
{
    /// <summary>
    /// Prompts the user to choose the merge order, one position at a time.
    /// </summary>
    /// <param name="pdfFiles">PDF file paths to order.</param>
    /// <returns>The ordered array of PDF file paths.</returns>
    public static string[] SelectOrder(string[] pdfFiles)
    {
        if (pdfFiles.Length <= 1)
            return pdfFiles;

        AnsiConsole.Write(new Rule($"[{Theme.Accent}]Choose merge order[/]").RuleStyle("grey").LeftJustified());
        AnsiConsole.MarkupLine("[dim]Pick the files in the order they should appear in the merged PDF.[/]");
        AnsiConsole.WriteLine();

        var remaining = pdfFiles.ToList();
        var ordered = new List<string>();
        var total = pdfFiles.Length;

        while (remaining.Count > 0)
        {
            var position = ordered.Count + 1;
            string selected;

            if (remaining.Count == 1)
            {
                selected = remaining[0];
                AnsiConsole.MarkupLine($"[dim]{position}/{total}[/]  {Markup.Escape(Path.GetFileName(selected))} [dim](last remaining)[/]");
            }
            else
            {
                selected = AnsiConsole.Prompt(
                    new SelectionPrompt<string>()
                        .Title($"[{Theme.Accent}]Select PDF #{position} of {total}:[/]")
                        .PageSize(Math.Min(15, remaining.Count + 1))
                        .MoreChoicesText("[grey](scroll for more)[/]")
                        .UseConverter(Path.GetFileName!)
                        .AddChoices(remaining));

                AnsiConsole.MarkupLine($"[green]{position}/{total}[/]  {Markup.Escape(Path.GetFileName(selected))}");
            }

            ordered.Add(selected);
            remaining.Remove(selected);
        }

        AnsiConsole.WriteLine();
        DisplayFinalOrder(ordered);
        return [.. ordered];
    }

    private static void DisplayFinalOrder(List<string> orderedFiles)
    {
        var table = new Table().Border(TableBorder.Rounded).BorderColor(Color.Grey);
        table.AddColumn(new TableColumn("[grey]#[/]").RightAligned());
        table.AddColumn($"[{Theme.Accent}]Merge order[/]");

        for (int i = 0; i < orderedFiles.Count; i++)
            table.AddRow($"[dim]{i + 1}[/]", Markup.Escape(Path.GetFileName(orderedFiles[i])));

        AnsiConsole.Write(table);
        AnsiConsole.WriteLine();
    }
}
