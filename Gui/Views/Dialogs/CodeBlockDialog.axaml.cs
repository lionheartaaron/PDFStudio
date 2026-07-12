using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;

namespace PdfStudio.Gui.Views.Dialogs;

/// <summary>Wraps a snippet in a fenced code block with an optional highlight language.</summary>
public partial class CodeBlockDialog : Window
{
    private readonly AutoCompleteBox _language;
    private readonly TextBox _code;

    private static readonly string[] Languages =
    [
        "bash", "c", "cpp", "csharp", "css", "diff", "dockerfile", "go", "graphql",
        "html", "java", "javascript", "json", "kotlin", "less", "lua", "makefile",
        "markdown", "objectivec", "perl", "php", "plaintext", "powershell", "python",
        "r", "ruby", "rust", "scala", "scss", "shell", "sql", "swift", "toml",
        "typescript", "xml", "yaml",
    ];

    public CodeBlockDialog() : this("") { }

    public CodeBlockDialog(string initialCode)
    {
        AvaloniaXamlLoader.Load(this);
        _language = this.FindControl<AutoCompleteBox>("LanguageBox")!;
        _code = this.FindControl<TextBox>("CodeBox")!;
        _language.ItemsSource = Languages;
        _code.Text = initialCode;
        Opened += (_, _) => _language.Focus();
    }

    private void OnCancel(object? sender, RoutedEventArgs e) => Close(null);

    private void OnInsert(object? sender, RoutedEventArgs e)
    {
        var lang = (_language.Text ?? "").Trim();
        var code = (_code.Text ?? "").TrimEnd('\n');
        Close($"```{lang}\n{code}\n```");
    }

    /// <summary>Shows the dialog and returns the fenced code block, or <c>null</c> if cancelled.</summary>
    public static Task<string?> ShowAsync(Window owner, string initialCode) =>
        new CodeBlockDialog(initialCode).ShowDialog<string?>(owner);
}
