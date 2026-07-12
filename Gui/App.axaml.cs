using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;
using PdfStudio.Gui.Services;
using PdfStudio.Gui.ViewModels;
using PdfStudio.Gui.Views;

namespace PdfStudio.Gui;

public partial class App : Application
{
    /// <summary>Loaded user preferences, shared across the app.</summary>
    public static AppSettings Settings { get; private set; } = new();

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        Settings = AppSettings.Load();
        ApplyTheme(Settings.Theme);

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // A PDF path passed on the command line (e.g. `pdfstudio open file.pdf`, or a future
            // file association) opens straight into the app.
            string? initialPdf = desktop.Args?
                .FirstOrDefault(a => a.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)
                                     && File.Exists(a));

            desktop.MainWindow = new MainWindow(initialPdf) { DataContext = new MainWindowViewModel() };
        }

        base.OnFrameworkInitializationCompleted();
    }

    public static void ApplyTheme(AppTheme theme) =>
        Current!.RequestedThemeVariant = theme switch
        {
            AppTheme.Light => ThemeVariant.Light,
            AppTheme.Dark => ThemeVariant.Dark,
            _ => ThemeVariant.Default,
        };
}
