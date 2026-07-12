using Spectre.Console;

namespace PDFStudioTests.TestSupport;

/// <summary>
/// Swaps the process-wide <see cref="AnsiConsole.Console"/> for a plain-text, non-interactive
/// instance that writes into an in-memory buffer, and restores the previous one on dispose.
///
/// Every Command reads/writes through this shared static, so this must be used for the
/// duration of any command invocation under test (assembly-level parallelization is disabled
/// for the same reason — see AssemblySetup.cs). Non-interactive mode also means a command that
/// unexpectedly falls back to an interactive prompt throws immediately instead of hanging on
/// stdin, which is exactly the failure mode a test should surface.
/// </summary>
internal sealed class ConsoleCapture : IDisposable
{
    private readonly IAnsiConsole _previous;
    private readonly StringWriter _writer = new();

    public ConsoleCapture()
    {
        _previous = AnsiConsole.Console;
        AnsiConsole.Console = AnsiConsole.Create(new AnsiConsoleSettings
        {
            Ansi = AnsiSupport.No,
            ColorSystem = ColorSystemSupport.NoColors,
            Out = new AnsiConsoleOutput(_writer),
            Interactive = InteractionSupport.No,
        });
    }

    /// <summary>Everything written to the console so far, with markup rendered as plain text.</summary>
    public string Output => _writer.ToString();

    public void Dispose() => AnsiConsole.Console = _previous;
}
