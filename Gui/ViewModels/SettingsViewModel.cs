using PdfStudio.Conversion;
using PdfStudio.Gui.Mvvm;
using PdfStudio.Gui.Services;

namespace PdfStudio.Gui.ViewModels;

/// <summary>The Settings tab: theme, export defaults, preview cadence and Chromium status.</summary>
public sealed class SettingsViewModel : TabViewModelBase
{
    private readonly AppSettings _s = App.Settings;

    public SettingsViewModel()
    {
        BrowseOutputCommand = new AsyncRelayCommand(BrowseOutputAsync);
        ClearOutputCommand = new RelayCommand(() => DefaultOutputFolder = "");
        EnsureChromiumCommand = new AsyncRelayCommand(EnsureChromiumAsync, () => !ChromiumInstalled);
        RefreshChromium();
    }

    public string Version => $"PDFStudio {PdfStudio.App.Cli.Version}";
    public string ConfigLocation => AppSettings.ConfigDirectory;

    public IReadOnlyList<string> Themes { get; } = ["System", "Light", "Dark"];
    public string SelectedTheme
    {
        get => _s.Theme.ToString();
        set
        {
            if (!Enum.TryParse<AppTheme>(value, out var theme) || theme == _s.Theme) return;
            _s.Theme = theme;
            App.ApplyTheme(theme);
            Persist();
            OnPropertyChanged();
        }
    }

    private string _defaultOutputFolder = App.Settings.DefaultOutputFolder;
    public string DefaultOutputFolder
    {
        get => _defaultOutputFolder;
        set { if (SetProperty(ref _defaultOutputFolder, value)) { _s.DefaultOutputFolder = value; Persist(); } }
    }

    private string _defaultAuthor = App.Settings.DefaultAuthor;
    public string DefaultAuthor
    {
        get => _defaultAuthor;
        set { if (SetProperty(ref _defaultAuthor, value)) { _s.DefaultAuthor = value; Persist(); } }
    }

    public IReadOnlyList<string> PageSizes { get; } = ["A4", "Letter", "Legal", "A3", "A5", "Fit"];
    private string _defaultImagePageSize = App.Settings.DefaultImagePageSize;
    public string DefaultImagePageSize
    {
        get => _defaultImagePageSize;
        set { if (SetProperty(ref _defaultImagePageSize, value)) { _s.DefaultImagePageSize = value; Persist(); } }
    }

    private bool _autoPreview = App.Settings.AutoPreview;
    public bool AutoPreview
    {
        get => _autoPreview;
        set { if (SetProperty(ref _autoPreview, value)) { _s.AutoPreview = value; Persist(); } }
    }

    private bool _showFrontmatterInEditor = App.Settings.ShowFrontmatterInEditor;
    /// <summary>Show the raw YAML frontmatter block in the Author editor (off by default).</summary>
    public bool ShowFrontmatterInEditor
    {
        get => _showFrontmatterInEditor;
        set
        {
            if (!SetProperty(ref _showFrontmatterInEditor, value)) return;
            _s.ShowFrontmatterInEditor = value;
            Persist();
            AppSettings.NotifyFrontmatterVisibilityChanged();   // refresh an open Author editor now
        }
    }

    private double _previewDebounceSeconds = App.Settings.PreviewDebounceSeconds;
    public double PreviewDebounceSeconds
    {
        get => _previewDebounceSeconds;
        set
        {
            var v = Math.Clamp(value, 0.5, 30);
            if (SetProperty(ref _previewDebounceSeconds, v)) { _s.PreviewDebounceSeconds = v; Persist(); }
        }
    }

    // ── Chromium ─────────────────────────────────────────────────────────────────

    private bool _chromiumInstalled;
    public bool ChromiumInstalled { get => _chromiumInstalled; private set => SetProperty(ref _chromiumInstalled, value); }

    private string _chromiumStatus = "";
    public string ChromiumStatus { get => _chromiumStatus; private set => SetProperty(ref _chromiumStatus, value); }

    public AsyncRelayCommand BrowseOutputCommand { get; }
    public RelayCommand ClearOutputCommand { get; }
    public AsyncRelayCommand EnsureChromiumCommand { get; }

    private void RefreshChromium()
    {
        ChromiumInstalled = PdfExporter.IsBrowserInstalled();
        ChromiumStatus = ChromiumInstalled
            ? "Chromium is installed — Markdown → PDF is ready."
            : "Chromium is not yet downloaded. It downloads automatically on first Markdown render, or fetch it now.";
        EnsureChromiumCommand.RaiseCanExecuteChanged();
    }

    private async Task BrowseOutputAsync()
    {
        var folder = await FilePicker.OpenFolderAsync("Choose a default output folder");
        if (folder is not null) DefaultOutputFolder = folder;
    }

    private async Task EnsureChromiumAsync()
    {
        await RunAsync(async () =>
        {
            var progress = new Progress<int>(p => ChromiumStatus = $"Downloading Chromium… {p}%");
            await PdfExporter.EnsureBrowserAsync(progress);
            RefreshChromium();
            SetStatus("Chromium is ready.");
        }, "Downloading Chromium…");
    }

    private void Persist() => _s.Save();
}
