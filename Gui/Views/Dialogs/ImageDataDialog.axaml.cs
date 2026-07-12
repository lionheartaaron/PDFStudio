using System;
using System.IO;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Media.Imaging;
using PdfStudio.Gui.Services;
using PdfStudio.Imaging;

namespace PdfStudio.Gui.Views.Dialogs;

/// <summary>
/// Views a single embedded base64 image (the blob the editor collapses into a chip) and offers to
/// replace it. Opened by clicking a chip in the Author editor. The dialog decodes the payload for a
/// preview and reports its type and size; <b>Replace…</b> browses for a new image, re-embeds it via
/// <see cref="ImageEmbedder"/>, and returns the fresh <c>data:</c> URI so the caller can swap the
/// blob in place. Returns <c>null</c> when the image is left unchanged.
/// </summary>
public partial class ImageDataDialog : Window
{
    private readonly Image _preview;
    private readonly Border _previewFrame;
    private readonly TextBlock _info;
    private readonly string _dataUri;

    public ImageDataDialog() : this("data:image/png;base64,") { }

    public ImageDataDialog(string dataUri)
    {
        AvaloniaXamlLoader.Load(this);
        _preview = this.FindControl<Image>("Preview")!;
        _previewFrame = this.FindControl<Border>("PreviewFrame")!;
        _info = this.FindControl<TextBlock>("Info")!;
        _dataUri = dataUri;

        LoadPreview(dataUri);
    }

    /// <summary>Decodes the data URI for the preview thumbnail and the type/size caption. On any
    /// failure the preview is hidden and only the size (from the base64 length) is shown.</summary>
    private void LoadPreview(string dataUri)
    {
        var (mime, base64) = SplitDataUri(dataUri);
        long bytes = DecodedByteLength(base64);

        try
        {
            byte[] data = Convert.FromBase64String(base64);
            using var ms = new MemoryStream(data);
            var bitmap = new Bitmap(ms);
            _preview.Source = bitmap;
            _info.Text = $"{FormatMime(mime)} · {bitmap.PixelSize.Width} × {bitmap.PixelSize.Height} px · {FormatBytes(bytes)}";
        }
        catch
        {
            _previewFrame.IsVisible = false;
            _info.Text = $"{FormatMime(mime)} · {FormatBytes(bytes)} (preview unavailable)";
        }
    }

    private async void OnReplace(object? sender, RoutedEventArgs e)
    {
        var path = await FilePicker.OpenFileAsync("Choose a replacement image", FilePicker.Images);
        if (path is null) return;
        try
        {
            var embedded = await Task.Run(() => ImageEmbedder.Embed(path));
            Close(embedded.DataUri);
        }
        catch
        {
            _info.Text = "Couldn't read that image — the embedded one was kept.";
        }
    }

    private async void OnCopy(object? sender, RoutedEventArgs e)
    {
        if (Clipboard is { } cb) await cb.SetTextAsync(_dataUri);
    }

    private void OnClose(object? sender, RoutedEventArgs e) => Close(null);

    /// <summary>Splits a <c>data:&lt;mime&gt;;base64,&lt;blob&gt;</c> URI into its MIME and base64 parts.</summary>
    private static (string mime, string base64) SplitDataUri(string dataUri)
    {
        int comma = dataUri.IndexOf(',');
        string header = comma >= 0 ? dataUri[..comma] : dataUri;
        string base64 = comma >= 0 ? dataUri[(comma + 1)..] : "";
        string mime = header.StartsWith("data:", StringComparison.Ordinal)
            ? header[5..].Split(';')[0]
            : "";
        return (mime, base64);
    }

    private static long DecodedByteLength(string base64)
    {
        int len = base64.Length;
        int padding = 0;
        if (len > 0 && base64[len - 1] == '=') padding++;
        if (len > 1 && base64[len - 2] == '=') padding++;
        return (long)len * 3 / 4 - padding;
    }

    private static string FormatMime(string mime) => mime switch
    {
        "image/webp" => "WebP",
        "image/png" => "PNG",
        "image/jpeg" => "JPEG",
        "image/gif" => "GIF",
        "" => "Image",
        _ => mime,
    };

    private static string FormatBytes(long bytes) =>
        bytes >= 1024 * 1024 ? $"{bytes / (1024.0 * 1024.0):0.0} MB" : $"{bytes / 1024.0:0.#} KB";

    /// <summary>Shows the dialog; returns a replacement <c>data:</c> URI, or <c>null</c> if unchanged.</summary>
    public static Task<string?> ShowAsync(Window owner, string dataUri) =>
        new ImageDataDialog(dataUri).ShowDialog<string?>(owner);
}
