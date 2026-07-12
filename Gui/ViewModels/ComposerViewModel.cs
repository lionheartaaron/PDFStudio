using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using PdfStudio.Gui.Mvvm;
using PdfStudio.Gui.Services;

namespace PdfStudio.Gui.ViewModels;

/// <summary>One row in the composer's source list.</summary>
public sealed class ComposeItem(string path, SourceKind kind)
{
    public string Path { get; } = path;
    public SourceKind Kind { get; } = kind;
    public string Name => System.IO.Path.GetFileName(Path);
    public string KindLabel => Kind switch
    {
        SourceKind.Pdf => "PDF",
        SourceKind.Image => "Image",
        SourceKind.Markdown => "Markdown",
        _ => "?",
    };
    public string Glyph => Kind switch
    {
        SourceKind.Pdf => "📄",
        SourceKind.Image => "🖼",
        SourceKind.Markdown => "📝",
        _ => "•",
    };
}

/// <summary>
/// The Composer tab: pick a mix of Markdown, image and PDF sources, order them, set
/// metadata and security, then export one combined PDF (or preview it in place).
/// </summary>
public sealed class ComposerViewModel : TabViewModelBase
{
    private static readonly string PreviewPdfPath =
        System.IO.Path.Combine(System.IO.Path.GetTempPath(), "PDFStudio", "composer-preview.pdf");

    public ComposerViewModel()
    {
        AddSourcesCommand = new AsyncRelayCommand(AddSourcesAsync);
        RemoveCommand = new RelayCommand(RemoveSelected, () => SelectedIndex >= 0);
        ClearCommand = new RelayCommand(() => { Sources.Clear(); RefreshCommands(); });
        MoveUpCommand = new RelayCommand(() => Move(-1), () => SelectedIndex > 0);
        MoveDownCommand = new RelayCommand(() => Move(1), () => SelectedIndex >= 0 && SelectedIndex < Sources.Count - 1);
        PreviewCommand = new AsyncRelayCommand(PreviewAsync, () => Sources.Count > 0);
        ExportCommand = new AsyncRelayCommand(ExportAsync, () => Sources.Count > 0);

        Author = App.Settings.DefaultAuthor;
        Sources.CollectionChanged += (_, _) => { RefreshCommands(); OnPropertyChanged(nameof(HasSources)); };
        PreviewPages.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasPreview));
    }

    public ObservableCollection<ComposeItem> Sources { get; } = [];

    /// <summary>True when there is at least one source — drives the empty-state placeholder.</summary>
    public bool HasSources => Sources.Count > 0;
    /// <summary>True once a preview has been rendered — drives the preview empty-state placeholder.</summary>
    public bool HasPreview => PreviewPages.Count > 0;

    private int _selectedIndex = -1;
    public int SelectedIndex { get => _selectedIndex; set { if (SetProperty(ref _selectedIndex, value)) RefreshCommands(); } }

    // Metadata
    private string _title = "";
    public string Title { get => _title; set => SetProperty(ref _title, value); }
    private string _author = "";
    public string Author { get => _author; set => SetProperty(ref _author, value); }
    private string _subject = "";
    public string Subject { get => _subject; set => SetProperty(ref _subject, value); }
    private string _keywords = "";
    public string Keywords { get => _keywords; set => SetProperty(ref _keywords, value); }

    // Security
    private bool _encrypt;
    public bool Encrypt { get => _encrypt; set => SetProperty(ref _encrypt, value); }
    private string _userPassword = "";
    public string UserPassword { get => _userPassword; set => SetProperty(ref _userPassword, value); }
    private string _ownerPassword = "";
    public string OwnerPassword { get => _ownerPassword; set => SetProperty(ref _ownerPassword, value); }
    private bool _aes256 = true;
    public bool Aes256 { get => _aes256; set => SetProperty(ref _aes256, value); }
    private bool _denyPrint;
    public bool DenyPrint { get => _denyPrint; set => SetProperty(ref _denyPrint, value); }
    private bool _denyCopy;
    public bool DenyCopy { get => _denyCopy; set => SetProperty(ref _denyCopy, value); }
    private bool _denyModify;
    public bool DenyModify { get => _denyModify; set => SetProperty(ref _denyModify, value); }
    private bool _denyAnnotate;
    public bool DenyAnnotate { get => _denyAnnotate; set => SetProperty(ref _denyAnnotate, value); }

    // Preview
    public ObservableCollection<Bitmap> PreviewPages { get; } = [];

    public AsyncRelayCommand AddSourcesCommand { get; }
    public RelayCommand RemoveCommand { get; }
    public RelayCommand ClearCommand { get; }
    public RelayCommand MoveUpCommand { get; }
    public RelayCommand MoveDownCommand { get; }
    public AsyncRelayCommand PreviewCommand { get; }
    public AsyncRelayCommand ExportCommand { get; }

    private async Task AddSourcesAsync()
    {
        var files = await FilePicker.OpenFilesAsync("Add sources", FilePicker.Sources);
        AddFiles(files);
    }

    /// <summary>Adds files (used by the picker and by drag-and-drop), skipping unknown types.</summary>
    public void AddFiles(IEnumerable<string> paths)
    {
        int added = 0, skipped = 0;
        foreach (var p in paths)
        {
            var kind = PdfBuildService.Classify(p);
            if (kind is null) { skipped++; continue; }
            Sources.Add(new ComposeItem(p, kind.Value));
            added++;
        }
        if (added > 0 || skipped > 0)
            SetStatus($"Added {added} source{(added == 1 ? "" : "s")}" +
                      (skipped > 0 ? $", skipped {skipped} unsupported" : ""),
                      error: added == 0 && skipped > 0);
    }

    private void RemoveSelected()
    {
        int i = SelectedIndex;
        if (i < 0 || i >= Sources.Count) return;
        Sources.RemoveAt(i);
        SelectedIndex = Math.Min(i, Sources.Count - 1);
    }

    private void Move(int delta)
    {
        int i = SelectedIndex, j = i + delta;
        if (i < 0 || j < 0 || j >= Sources.Count) return;
        Sources.Move(i, j);
        SelectedIndex = j;
    }

    private void RefreshCommands()
    {
        RemoveCommand.RaiseCanExecuteChanged();
        MoveUpCommand.RaiseCanExecuteChanged();
        MoveDownCommand.RaiseCanExecuteChanged();
        PreviewCommand.RaiseCanExecuteChanged();
        ExportCommand.RaiseCanExecuteChanged();
    }

    private ComposeOptions BuildOptions() => new()
    {
        Title = Title, Author = Author, Subject = Subject, Keywords = Keywords,
        Creator = "PDFStudio",
        Encrypt = Encrypt,
        UserPassword = UserPassword,
        OwnerPassword = OwnerPassword,
        Aes256 = Aes256,
        DenyPrint = DenyPrint, DenyCopy = DenyCopy, DenyModify = DenyModify, DenyAnnotate = DenyAnnotate,
    };

    private ComposeSource[] Snapshot() =>
        Sources.Select(s => new ComposeSource(s.Path, s.Kind)).ToArray();

    private async Task PreviewAsync()
    {
        var sources = Snapshot();
        var progress = new Progress<string>(m => SetStatus(m));
        await RunAsync(async () =>
        {
            var pages = await Task.Run(async () =>
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(PreviewPdfPath)!);
                // Preview without encryption so the rasteriser can open it.
                var opts = BuildOptions();
                opts.Encrypt = false;
                await PdfBuildService.ComposeAsync(sources, PreviewPdfPath, opts, progress);
                return PdfRasterizer.RenderFile(PreviewPdfPath);
            });
            PreviewPages.Clear();
            foreach (var p in pages) PreviewPages.Add(p);
            SetStatus($"Preview ready — {pages.Count} page{(pages.Count == 1 ? "" : "s")}", StatusKind.Success);
        }, "Building preview…");
    }

    private async Task ExportAsync()
    {
        var outPath = await FilePicker.SaveFileAsync(
            "Export composed PDF",
            string.IsNullOrWhiteSpace(Title) ? "composed.pdf" : Title + ".pdf",
            FilePicker.Pdf, "pdf");
        if (outPath is null) return;

        var sources = Snapshot();
        var options = BuildOptions();
        var progress = new Progress<string>(m => SetStatus(m));

        await RunAsync(async () =>
        {
            int pages = await Task.Run(() => PdfBuildService.ComposeAsync(sources, outPath, options, progress));
            SetStatus($"Exported {pages} page{(pages == 1 ? "" : "s")} → {Path.GetFileName(outPath)}", StatusKind.Success);
        }, "Composing…");
    }
}
