using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using PdfSharp.Pdf;
using PdfStudio.Gui.Mvvm;
using PdfStudio.Gui.Services;
using PdfStudio.Pdf;

namespace PdfStudio.Gui.ViewModels;

/// <summary>
/// The Organize tab: open one PDF and run page operations — rotate, remove, extract,
/// reorder, split — all backed by <see cref="PdfPageService"/>. Shows a live page preview.
/// </summary>
public sealed class OrganizeViewModel : TabViewModelBase
{
    public OrganizeViewModel()
    {
        OpenCommand = new AsyncRelayCommand(OpenAsync);
        RotateCommand = new AsyncRelayCommand(RotateAsync, HasDoc);
        RemoveCommand = new AsyncRelayCommand(RemoveAsync, HasDoc);
        ExtractCommand = new AsyncRelayCommand(ExtractAsync, HasDoc);
        ReorderCommand = new AsyncRelayCommand(ReorderAsync, HasDoc);
        SplitCommand = new AsyncRelayCommand(SplitAsync, HasDoc);
        PreviewPages.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasPreview));
    }

    /// <summary>True once the opened PDF's pages have been rasterised for preview.</summary>
    public bool HasPreview => PreviewPages.Count > 0;

    private bool HasDoc() => File.Exists(PdfPath);

    private string _pdfPath = "";
    public string PdfPath
    {
        get => _pdfPath;
        set => SetProperty(ref _pdfPath, value, nameof(PdfPath), nameof(FileLabel), nameof(HasDocument));
    }
    public bool HasDocument => File.Exists(PdfPath);
    public string FileLabel => HasDocument ? Path.GetFileName(PdfPath) : "No document open";

    private string _password = "";
    public string Password { get => _password; set => SetProperty(ref _password, value); }

    private int _pageCount;
    public int PageCount { get => _pageCount; set => SetProperty(ref _pageCount, value, nameof(PageCount), nameof(PageCountLabel)); }
    public string PageCountLabel => PageCount > 0 ? $"{PageCount} pages" : "";

    public ObservableCollection<Bitmap> PreviewPages { get; } = [];

    // Operation inputs
    public IReadOnlyList<string> RotateChoices { get; } = ["90", "180", "270", "-90"];
    private string _rotateDegrees = "90";
    public string RotateDegrees { get => _rotateDegrees; set => SetProperty(ref _rotateDegrees, value); }
    private string _rotateRange = "all";
    public string RotateRange { get => _rotateRange; set => SetProperty(ref _rotateRange, value); }

    private string _removeRange = "";
    public string RemoveRange { get => _removeRange; set => SetProperty(ref _removeRange, value); }

    private string _extractRange = "";
    public string ExtractRange { get => _extractRange; set => SetProperty(ref _extractRange, value); }

    private string _reorderOrder = "";
    public string ReorderOrder { get => _reorderOrder; set => SetProperty(ref _reorderOrder, value); }

    public IReadOnlyList<string> SplitModes { get; } = ["One file per page", "Every N pages", "By ranges"];
    private string _splitMode = "One file per page";
    public string SplitMode { get => _splitMode; set => SetProperty(ref _splitMode, value); }
    private int _splitEvery = 10;
    public int SplitEvery { get => _splitEvery; set => SetProperty(ref _splitEvery, Math.Max(1, value)); }
    private string _splitRanges = "1-3,4-6";
    public string SplitRanges { get => _splitRanges; set => SetProperty(ref _splitRanges, value); }

    public AsyncRelayCommand OpenCommand { get; }
    public AsyncRelayCommand RotateCommand { get; }
    public AsyncRelayCommand RemoveCommand { get; }
    public AsyncRelayCommand ExtractCommand { get; }
    public AsyncRelayCommand ReorderCommand { get; }
    public AsyncRelayCommand SplitCommand { get; }

    private async Task OpenAsync()
    {
        var path = await FilePicker.OpenFileAsync("Open PDF", FilePicker.Pdf);
        if (path is null) return;
        PdfPath = path;
        await ReloadAsync();
        RefreshOpCommands();
    }

    private async Task ReloadAsync()
    {
        await RunAsync(async () =>
        {
            var (count, pages) = await Task.Run(() =>
            {
                using var doc = OpenImport();
                int c = doc?.PageCount ?? 0;
                IReadOnlyList<Bitmap> imgs = [];
                try { imgs = PdfRasterizer.RenderFile(PdfPath, 1.6); }
                catch { /* encrypted / unrenderable — page ops can still work */ }
                return (c, imgs);
            });
            PageCount = count;
            PreviewPages.Clear();
            foreach (var p in pages) PreviewPages.Add(p);
            SetStatus(count > 0 ? $"Opened {FileLabel} — {count} pages" : "Opened, but could not read pages.",
                      count > 0 ? StatusKind.Success : StatusKind.Error);
        });
    }

    private PdfDocument? OpenImport() =>
        PdfDocumentAccess.TryOpenForImport(PdfPath, NullIfEmpty(Password), interactive: false);
    private PdfDocument? OpenEdit() =>
        PdfDocumentAccess.TryOpenForEdit(PdfPath, NullIfEmpty(Password), interactive: false);
    private static string? NullIfEmpty(string s) => string.IsNullOrEmpty(s) ? null : s;

    private async Task<string?> AskOutput(string suffix)
    {
        var name = Path.GetFileNameWithoutExtension(PdfPath) + $" ({suffix}).pdf";
        return await FilePicker.SaveFileAsync($"Save ({suffix})", name, FilePicker.Pdf, "pdf");
    }

    private async Task RotateAsync()
    {
        var outPath = await AskOutput("rotated");
        if (outPath is null) return;
        int degrees = int.Parse(RotateDegrees);
        await RunAsync(async () =>
        {
            int changed = await Task.Run(() =>
            {
                using var doc = OpenEdit() ?? throw new InvalidOperationException("Could not open the PDF.");
                var pages = PageRange.Parse(RotateRange, doc.PageCount);
                return PdfPageService.RotatePages(doc, pages, degrees, outPath);
            });
            SetStatus($"Rotated {changed} page(s) → {Path.GetFileName(outPath)}", StatusKind.Success);
        }, "Rotating…");
    }

    private async Task RemoveAsync()
    {
        var outPath = await AskOutput("removed");
        if (outPath is null) return;
        await RunAsync(async () =>
        {
            int remaining = await Task.Run(() =>
            {
                using var doc = OpenEdit() ?? throw new InvalidOperationException("Could not open the PDF.");
                var pages = PageRange.Parse(RemoveRange, doc.PageCount);
                return PdfPageService.RemovePages(doc, pages, outPath);
            });
            SetStatus($"Removed pages, {remaining} remaining → {Path.GetFileName(outPath)}", StatusKind.Success);
        }, "Removing pages…");
    }

    private async Task ExtractAsync()
    {
        var outPath = await AskOutput("extract");
        if (outPath is null) return;
        await RunAsync(async () =>
        {
            int count = await Task.Run(() =>
            {
                using var doc = OpenImport() ?? throw new InvalidOperationException("Could not open the PDF.");
                var pages = PageRange.ParseOrdered(ExtractRange, doc.PageCount);
                return PdfPageService.ExtractTo(doc, pages, outPath);
            });
            SetStatus($"Extracted {count} page(s) → {Path.GetFileName(outPath)}", StatusKind.Success);
        }, "Extracting…");
    }

    private async Task ReorderAsync()
    {
        var outPath = await AskOutput("reordered");
        if (outPath is null) return;
        await RunAsync(async () =>
        {
            int count = await Task.Run(() =>
            {
                using var doc = OpenImport() ?? throw new InvalidOperationException("Could not open the PDF.");
                var order = PageRange.ParseOrdered(ReorderOrder, doc.PageCount);
                return PdfPageService.ReorderTo(doc, order, outPath);
            });
            SetStatus($"Reordered into {count} page(s) → {Path.GetFileName(outPath)}", StatusKind.Success);
        }, "Reordering…");
    }

    private async Task SplitAsync()
    {
        var folder = await FilePicker.OpenFolderAsync("Choose an output folder for the split files");
        if (folder is null) return;
        var baseName = Path.GetFileNameWithoutExtension(PdfPath);
        await RunAsync(async () =>
        {
            var written = await Task.Run(() =>
            {
                using var doc = OpenImport() ?? throw new InvalidOperationException("Could not open the PDF.");
                var groups = BuildSplitGroups(doc.PageCount);
                return PdfPageService.WriteGroups(doc, folder, baseName, groups);
            });
            SetStatus($"Wrote {written.Count} file(s) to {folder}", StatusKind.Success);
        }, "Splitting…");
    }

    private IReadOnlyList<IReadOnlyList<int>> BuildSplitGroups(int pageCount)
    {
        switch (SplitMode)
        {
            case "Every N pages":
                var chunks = new List<IReadOnlyList<int>>();
                for (int start = 1; start <= pageCount; start += SplitEvery)
                    chunks.Add(Enumerable.Range(start, Math.Min(SplitEvery, pageCount - start + 1)).ToArray());
                return chunks;

            case "By ranges":
                var groups = new List<IReadOnlyList<int>>();
                foreach (var part in SplitRanges.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    groups.Add(PageRange.ParseOrdered(part, pageCount).ToArray());
                if (groups.Count == 0) throw new InvalidOperationException("Enter at least one range.");
                return groups;

            default: // One file per page
                return Enumerable.Range(1, pageCount).Select(p => (IReadOnlyList<int>)new[] { p }).ToArray();
        }
    }

    private void RefreshOpCommands()
    {
        RotateCommand.RaiseCanExecuteChanged();
        RemoveCommand.RaiseCanExecuteChanged();
        ExtractCommand.RaiseCanExecuteChanged();
        ReorderCommand.RaiseCanExecuteChanged();
        SplitCommand.RaiseCanExecuteChanged();
    }
}
