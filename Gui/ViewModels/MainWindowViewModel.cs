using PdfStudio.Gui.Mvvm;

namespace PdfStudio.Gui.ViewModels;

/// <summary>Root view model: owns one view model per tab.</summary>
public sealed class MainWindowViewModel : ObservableObject
{
    // Tab positions, matching the <TabItem> order in MainWindow.axaml. SelectedTab binds by index,
    // so these name the magic numbers the app switches to.
    public const int AuthorTab = 0;
    public const int SignTab = 5;

    public AuthorViewModel Author { get; } = new();
    public ComposerViewModel Composer { get; } = new();
    public ConverterViewModel Converter { get; } = new();
    public OrganizeViewModel Organize { get; } = new();
    public SecureViewModel Secure { get; } = new();
    public SignViewModel Sign { get; } = new();
    public SettingsViewModel Settings { get; } = new();

    public string Title => $"PDFStudio {PdfStudio.App.Cli.Version}";

    private int _selectedTab;
    public int SelectedTab { get => _selectedTab; set => SetProperty(ref _selectedTab, value); }

    /// <summary>
    /// Opens a PDF that arrived from outside a tab — a file passed on the command line, dropped on
    /// the window, or chosen from the app-level Open. It lands on <b>Sign &amp; Fill</b>: an
    /// unsigned document is most likely opened to sign or fill it, and a signed one to check it —
    /// both of which that tab is built for. (Markdown and other inputs open in the Author tab.)
    /// </summary>
    public async Task OpenPdfAsync(string path)
    {
        SelectedTab = SignTab;
        await Sign.LoadAsync(path);
    }
}
