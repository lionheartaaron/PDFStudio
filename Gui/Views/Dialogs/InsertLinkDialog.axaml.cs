using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using PdfStudio.Gui.Services;
using PdfStudio.Imaging;

namespace PdfStudio.Gui.Views.Dialogs;

/// <summary>
/// Collects the text/URL for a Markdown link or image. In image mode a local file can be
/// browsed and is embedded as a base64 <c>data:</c> URI (re-encoded to compact WebP via
/// <see cref="ImageEmbedder"/>), since the PDF renderer serves the document from a loopback
/// origin and cannot reach local file paths. The dialog also offers a display width, expressed
/// as a percentage of the page's text column, emitted as Markdig's <c>{width=NN%}</c> attribute.
/// </summary>
public partial class InsertLinkDialog : Window
{
    /// <summary>
    /// The printable text column: A4 (210mm) minus <c>PdfExporter</c>'s 20mm left/right margins
    /// = 170mm. A CSS pixel is 1/96", and an <c>&lt;img&gt;</c> width percentage resolves against
    /// this box, so it's also the width at which an image renders at 100% (i.e. 1:1 at 96dpi).
    /// </summary>
    private const double PageContentWidthPx = (210 - 20 - 20) / 25.4 * 96; // ≈ 642.5

    private readonly bool _isImage;
    private readonly TextBox _textBox;
    private readonly TextBox _urlBox;
    private readonly StackPanel _imageOptions;
    private readonly NumericUpDown _scaleBox;
    private readonly TextBlock _sizeInfo;
    private readonly Button _recommendButton;
    private readonly CheckBox _optimizeCheck;

    /// <summary>Embedded pixel width of the image, or <c>null</c> when unknown
    /// (a plain URL was typed rather than a local file browsed).</summary>
    private int? _naturalWidth;

    /// <summary>The last local file browsed, so toggling <b>Optimize</b> can re-embed it.</summary>
    private string? _lastBrowsedPath;

    public InsertLinkDialog() : this(false, "") { }

    public InsertLinkDialog(bool isImage, string initialText)
    {
        AvaloniaXamlLoader.Load(this);
        _isImage = isImage;
        _textBox = this.FindControl<TextBox>("TextBox")!;
        _urlBox = this.FindControl<TextBox>("UrlBox")!;
        _imageOptions = this.FindControl<StackPanel>("ImageOptions")!;
        _scaleBox = this.FindControl<NumericUpDown>("ScaleBox")!;
        _sizeInfo = this.FindControl<TextBlock>("SizeInfo")!;
        _recommendButton = this.FindControl<Button>("RecommendButton")!;
        _optimizeCheck = this.FindControl<CheckBox>("OptimizeCheck")!;
        _optimizeCheck.IsCheckedChanged += OnOptimizeChanged;
        _textBox.Text = initialText;

        if (isImage)
        {
            Title = "Insert Image";
            this.FindControl<TextBlock>("Heading")!.Text = "Insert Image";
            this.FindControl<TextBlock>("TextLabel")!.Text = "Alt text";
            _textBox.PlaceholderText = "Describes the image";
            this.FindControl<TextBlock>("Hint")!.Text =
                "Paste an image URL, or browse for a local file (embedded so it renders in the PDF).";
            this.FindControl<Button>("BrowseButton")!.IsVisible = true;
            _imageOptions.IsVisible = true;
            // Width can only be recommended once we know the image's pixel size.
            _recommendButton.IsEnabled = false;
            _sizeInfo.Text = "Browse a local file to see its size and a recommended width.";
        }
        else
        {
            this.FindControl<TextBlock>("Hint")!.Text = "Links to http(s) addresses are clickable in the exported PDF.";
        }

        // Focus the field the user most likely fills first.
        Opened += (_, _) => (isImage ? _urlBox : _textBox).Focus();
    }

    private async void OnBrowse(object? sender, RoutedEventArgs e)
    {
        var path = await FilePicker.OpenFileAsync("Choose an image", FilePicker.Images);
        if (path is null) return;
        _lastBrowsedPath = path;
        await EmbedBrowsedAsync(path, resetScale: true);
    }

    /// <summary>Re-embeds the browsed file when <b>Optimize image</b> is toggled, so the change
    /// takes effect immediately. A hand-typed URL (no data blob of ours) is left untouched.</summary>
    private async void OnOptimizeChanged(object? sender, RoutedEventArgs e)
    {
        if (_lastBrowsedPath is string p &&
            (_urlBox.Text ?? "").StartsWith("data:", StringComparison.Ordinal))
            await EmbedBrowsedAsync(p, resetScale: false);
    }

    /// <summary>Decodes and embeds <paramref name="path"/> with the current Optimize setting,
    /// updating the URL, size caption and recommended width. On failure it falls back to the raw
    /// path. <paramref name="resetScale"/> re-applies the recommended width (only on a fresh browse,
    /// so a re-embed from a toggle keeps the user's chosen width).</summary>
    private async Task EmbedBrowsedAsync(string path, bool resetScale)
    {
        try
        {
            bool optimize = _optimizeCheck.IsChecked == true;
            // Decode + re-encode off the UI thread; large photos take a moment.
            var embedded = await Task.Run(() => ImageEmbedder.Embed(path, optimize));
            _urlBox.Text = embedded.DataUri;
            if (string.IsNullOrWhiteSpace(_textBox.Text))
                _textBox.Text = Path.GetFileNameWithoutExtension(path);

            _naturalWidth = embedded.Width;
            _recommendButton.IsEnabled = true;
            _sizeInfo.Text = DescribeEmbedded(embedded);
            if (resetScale) _scaleBox.Value = RecommendedPercent(embedded.Width);
        }
        catch
        {
            // Fall back to the raw path; better than nothing if the file can't be read.
            _urlBox.Text = path;
            _naturalWidth = null;
            _recommendButton.IsEnabled = false;
            _sizeInfo.Text = "Couldn't read the image — its size is unknown.";
        }
    }

    /// <summary>One-line caption: the encoded format/size, noting when optimization shrank the source.</summary>
    private static string DescribeEmbedded(ImageEmbedder.Embedded e)
    {
        string encoded = $"{FormatMime(e.Mime)} {FormatBytes(e.EncodedBytes)}";
        bool shrunk = e.Width != e.SourceWidth || e.Height != e.SourceHeight;
        return shrunk
            ? $"Optimized to {e.Width} × {e.Height} px (from {e.SourceWidth} × {e.SourceHeight}) · {encoded}"
            : $"{e.Width} × {e.Height} px · {encoded}";
    }

    /// <summary>Sets the width that renders the image at its natural size, capped to the page.</summary>
    private void OnRecommend(object? sender, RoutedEventArgs e)
    {
        if (_naturalWidth is int w) _scaleBox.Value = RecommendedPercent(w);
    }

    private void OnCancel(object? sender, RoutedEventArgs e) => Close(null);

    private void OnInsert(object? sender, RoutedEventArgs e)
    {
        var url = (_urlBox.Text ?? "").Trim();
        if (url.Length == 0) { _urlBox.Focus(); return; }

        var text = (_textBox.Text ?? "").Trim();
        if (text.Length == 0) text = _isImage ? "image" : url;

        Close(_isImage ? $"![{text}]({url}){WidthSuffix()}" : $"[{text}]({url})");
    }

    /// <summary>
    /// The Markdig <c>{width=NN%}</c> attribute for the chosen scale, or an empty string when
    /// none is needed. A 100% width is left off unless the image is known to be smaller than the
    /// page (where plain Markdown would show it at its natural size, not stretched to full width).
    /// </summary>
    private string WidthSuffix()
    {
        int pct = (int)Math.Round(_scaleBox.Value ?? 100m);
        bool sizeKnown = _naturalWidth is > 0;
        return pct < 100 || sizeKnown ? $"{{width={pct}%}}" : "";
    }

    /// <summary>The width (% of the page text column) that shows the image 1:1, capped to 100%.</summary>
    private static int RecommendedPercent(int naturalWidthPx)
    {
        double pct = naturalWidthPx / PageContentWidthPx * 100.0;
        return (int)Math.Clamp(Math.Round(pct), 1, 100);
    }

    private static string FormatMime(string mime) => mime switch
    {
        "image/webp" => "WebP",
        "image/png"  => "PNG",
        "image/jpeg" => "JPEG",
        _            => mime,
    };

    private static string FormatBytes(long bytes) =>
        bytes >= 1024 * 1024 ? $"{bytes / (1024.0 * 1024.0):0.0} MB" : $"{bytes / 1024.0:0.#} KB";

    /// <summary>Shows the link dialog; returns Markdown link text or <c>null</c> if cancelled.</summary>
    public static Task<string?> ShowLinkAsync(Window owner, string selectedText) =>
        new InsertLinkDialog(false, selectedText).ShowDialog<string?>(owner);

    /// <summary>Shows the image dialog; returns Markdown image text or <c>null</c> if cancelled.</summary>
    public static Task<string?> ShowImageAsync(Window owner, string selectedText) =>
        new InsertLinkDialog(true, selectedText).ShowDialog<string?>(owner);
}
