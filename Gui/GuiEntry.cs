using Avalonia;
using PdfStudio.Conversion;
using Spectre.Console;

namespace PdfStudio.Gui;

/// <summary>
/// Boots the Avalonia desktop application. Called from <c>Program.Main</c> when the
/// executable is launched with no arguments (or via the <c>gui</c>/<c>open</c>/… commands).
/// </summary>
public static class GuiEntry
{
    public static int Run(string[] args)
    {
        // The exe is a Windows-subsystem build (see csproj), so a GUI launch never has a console
        // attached in the first place. The reused conversion/PDF services were written for a
        // console and print through Spectre.Console, though, so route all of that output to a
        // sink — otherwise a stray write would throw on the missing handle.
        Console.SetOut(TextWriter.Null);
        Console.SetError(TextWriter.Null);
        AnsiConsole.Console = AnsiConsole.Create(
            new AnsiConsoleSettings { Out = new AnsiConsoleOutput(TextWriter.Null) });

        // With no console there is nowhere for an unhandled crash to surface, so log it.
        AppDomain.CurrentDomain.UnhandledException += (_, e) => LogCrash("AppDomain", e.ExceptionObject as Exception);

        // Start Chromium once, in the background, and keep it warm for every Markdown→PDF
        // render (Author preview, exports) for the rest of the session — instead of paying a
        // fresh browser launch on every render. Fire-and-forget: on first run this also covers
        // the one-time Chromium download, and renders started before it finishes just wait on
        // the same download/launch (see PdfExporter.WarmUpAsync), so nothing needs to block here.
        _ = WarmUpChromiumAsync();

        try
        {
            return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        catch (Exception ex)
        {
            LogCrash("Startup", ex);
            return 1;
        }
        finally
        {
            // Best-effort: close the warm browser so no orphaned Chromium process survives
            // the window closing.
            try { PdfExporter.ShutdownWarmBrowserAsync().GetAwaiter().GetResult(); }
            catch { /* shutdown must never throw */ }
        }
    }

    private static async Task WarmUpChromiumAsync()
    {
        try { await PdfExporter.WarmUpAsync(); }
        catch (Exception ex) { LogCrash("ChromiumWarmUp", ex); }
    }

    // Referenced by name from Avalonia's design-time tooling; must be public + static.
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();

    private static void LogCrash(string source, Exception? ex)
    {
        try
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PDFStudio");
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, "crash.log"),
                $"[{DateTime.Now:o}] {source}: {ex}\n\n");
        }
        catch { /* logging must never throw */ }
    }
}
