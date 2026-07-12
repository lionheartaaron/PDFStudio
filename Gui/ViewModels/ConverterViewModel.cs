using System.Collections.ObjectModel;
using PdfStudio.Conversion;
using PdfStudio.Gui.Mvvm;
using PdfStudio.Gui.Services;
using PdfStudio.Imaging;

namespace PdfStudio.Gui.ViewModels;

/// <summary>The Converter tab: images → PDF (with layout options) and Markdown → PDF.</summary>
public sealed class ConverterViewModel : TabViewModelBase
{
    public ConverterViewModel()
    {
        AddImagesCommand = new AsyncRelayCommand(AddImagesAsync);
        AddImageFolderCommand = new AsyncRelayCommand(AddImageFolderAsync);
        RemoveImageCommand = new RelayCommand(RemoveSelectedImage, () => SelectedImageIndex >= 0);
        ClearImagesCommand = new RelayCommand(() => Images.Clear());
        MoveImageUpCommand = new RelayCommand(() => Move(-1), () => SelectedImageIndex > 0);
        MoveImageDownCommand = new RelayCommand(() => Move(1), () => SelectedImageIndex >= 0 && SelectedImageIndex < Images.Count - 1);
        ConvertImagesCommand = new AsyncRelayCommand(ConvertImagesAsync, () => Images.Count > 0);

        BrowseMarkdownCommand = new AsyncRelayCommand(BrowseMarkdownAsync);
        ConvertMarkdownCommand = new AsyncRelayCommand(ConvertMarkdownAsync, () => File.Exists(MarkdownPath));

        PageSize = App.Settings.DefaultImagePageSize;
        Images.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasImages));
    }

    // ── Images → PDF ─────────────────────────────────────────────────────────────

    public ObservableCollection<string> Images { get; } = [];

    /// <summary>True when at least one image has been added — drives the empty-state placeholder.</summary>
    public bool HasImages => Images.Count > 0;

    private int _selectedImageIndex = -1;
    public int SelectedImageIndex
    {
        get => _selectedImageIndex;
        set { if (SetProperty(ref _selectedImageIndex, value)) RefreshImageCommands(); }
    }

    public IReadOnlyList<string> PageSizes { get; } = ["A4", "Letter", "Legal", "A3", "A5", "Fit"];
    private string _pageSize = "A4";
    public string PageSize { get => _pageSize; set => SetProperty(ref _pageSize, value); }

    public IReadOnlyList<string> Orientations { get; } = ["Auto", "Portrait", "Landscape"];
    private string _orientation = "Auto";
    public string Orientation { get => _orientation; set => SetProperty(ref _orientation, value); }

    public IReadOnlyList<string> FitModes { get; } = ["Contain", "Cover", "Stretch"];
    private string _fitMode = "Contain";
    public string FitMode { get => _fitMode; set => SetProperty(ref _fitMode, value); }

    private double _margin;
    public double Margin { get => _margin; set => SetProperty(ref _margin, Math.Max(0, value)); }

    private int _jpegQuality = 90;
    public int JpegQuality { get => _jpegQuality; set => SetProperty(ref _jpegQuality, Math.Clamp(value, 1, 100)); }

    public AsyncRelayCommand AddImagesCommand { get; }
    public AsyncRelayCommand AddImageFolderCommand { get; }
    public RelayCommand RemoveImageCommand { get; }
    public RelayCommand ClearImagesCommand { get; }
    public RelayCommand MoveImageUpCommand { get; }
    public RelayCommand MoveImageDownCommand { get; }
    public AsyncRelayCommand ConvertImagesCommand { get; }

    private async Task AddImagesAsync()
    {
        var files = await FilePicker.OpenFilesAsync("Add images", FilePicker.Images);
        foreach (var f in files) Images.Add(f);
        ConvertImagesCommand.RaiseCanExecuteChanged();
    }

    private async Task AddImageFolderAsync()
    {
        var folder = await FilePicker.OpenFolderAsync("Add a folder of images");
        if (folder is null) return;
        foreach (var f in ImagePdfService.GetImageFiles(folder)) Images.Add(f);
        ConvertImagesCommand.RaiseCanExecuteChanged();
    }

    private void RemoveSelectedImage()
    {
        int i = SelectedImageIndex;
        if (i < 0 || i >= Images.Count) return;
        Images.RemoveAt(i);
        SelectedImageIndex = Math.Min(i, Images.Count - 1);
        ConvertImagesCommand.RaiseCanExecuteChanged();
    }

    private void Move(int delta)
    {
        int i = SelectedImageIndex, j = i + delta;
        if (i < 0 || j < 0 || j >= Images.Count) return;
        Images.Move(i, j);
        SelectedImageIndex = j;
    }

    private void RefreshImageCommands()
    {
        RemoveImageCommand.RaiseCanExecuteChanged();
        MoveImageUpCommand.RaiseCanExecuteChanged();
        MoveImageDownCommand.RaiseCanExecuteChanged();
    }

    private async Task ConvertImagesAsync()
    {
        if (Images.Count == 0) { SetStatus("Add at least one image.", true); return; }

        var suggested = Path.GetFileNameWithoutExtension(Images[0]) + ".pdf";
        var outPath = await FilePicker.SaveFileAsync("Save PDF", suggested, FilePicker.Pdf, "pdf");
        if (outPath is null) return;

        var options = new ImageLayoutOptions
        {
            PageMode = Enum.Parse<ImagePageMode>(PageSize),
            Orient = Enum.Parse<ImageOrient>(Orientation),
            Fit = Enum.Parse<ImageFit>(FitMode),
            MarginPt = Margin,
            JpegQuality = JpegQuality,
        };
        var items = Images.ToArray();

        await RunAsync(async () =>
        {
            int pages = await Task.Run(() => ImagePdfService.Convert(items, outPath, options));
            SetStatus($"Wrote {pages} page{(pages == 1 ? "" : "s")} → {Path.GetFileName(outPath)}", StatusKind.Success);
        }, "Converting images…");
    }

    // ── Markdown → PDF ───────────────────────────────────────────────────────────

    private string _markdownPath = "";
    public string MarkdownPath
    {
        get => _markdownPath;
        set { if (SetProperty(ref _markdownPath, value)) ConvertMarkdownCommand.RaiseCanExecuteChanged(); }
    }

    public AsyncRelayCommand BrowseMarkdownCommand { get; }
    public AsyncRelayCommand ConvertMarkdownCommand { get; }

    private async Task BrowseMarkdownAsync()
    {
        var path = await FilePicker.OpenFileAsync("Choose a Markdown file", FilePicker.Markdown);
        if (path is not null) MarkdownPath = path;
    }

    private async Task ConvertMarkdownAsync()
    {
        if (!File.Exists(MarkdownPath)) { SetStatus("Choose a Markdown file first.", true); return; }

        var suggested = Path.GetFileNameWithoutExtension(MarkdownPath) + ".pdf";
        var outPath = await FilePicker.SaveFileAsync("Save PDF", suggested, FilePicker.Pdf, "pdf");
        if (outPath is null) return;

        await RunAsync(async () =>
        {
            SetStatus("Rendering (first run downloads Chromium)…");
            await MarkdownPdfPipeline.RenderFileAsync(MarkdownPath, outPath);
            SetStatus($"Rendered → {Path.GetFileName(outPath)}", StatusKind.Success);
        }, "Rendering Markdown…");
    }
}
