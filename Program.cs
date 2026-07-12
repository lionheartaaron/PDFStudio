using System.Runtime.InteropServices;
using System.Text;
using PdfStudio.App;
using PdfStudio.Gui;

namespace PdfStudio;

internal static class Program
{
    private const int AttachParentProcess = -1;

    [DllImport("kernel32.dll")]
    private static extern bool AttachConsole(int dwProcessId);

    [DllImport("kernel32.dll")]
    private static extern bool AllocConsole();

    // STA is required by Avalonia on Windows (native dialogs, clipboard, OLE drag-drop).
    // It is harmless for the console/CLI path.
    [STAThread]
    private static int Main(string[] args)
    {
        bool gui = args.Length == 0 || Cli.IsGuiCommand(args);

        // The exe builds as a Windows-subsystem app (see csproj), so it never gets a console of
        // its own at startup — a bare double-click opens straight to the desktop UI with nothing
        // flashing behind it. CLI commands still need one: reattach to the launching terminal's
        // console if there is one, otherwise open a fresh window (e.g. drag-and-drop onto the
        // exe). This must run before any Console access, since the handles resolve lazily.
        if (!gui && OperatingSystem.IsWindows() && !AttachConsole(AttachParentProcess))
            AllocConsole();

        // Ensure arrows, box-drawing and check marks render on legacy Windows code pages.
        try { Console.OutputEncoding = Encoding.UTF8; } catch { /* stdout may be redirected */ }

        // PdfSharp needs a font resolver before any XFont is built — including when merely
        // *reading* a form, since its field constructors build one. Do it once, for every path.
        Pdf.PdfFonts.UseInstalledFonts();

        // No arguments → launch the desktop UI. Everything else is the CLI.
        if (args.Length == 0)
            return GuiEntry.Run(args);

        return Cli.RunAsync(args).GetAwaiter().GetResult();
    }
}
