using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using PdfStudio.Gui.Services;

namespace PdfStudio.Gui.Views.Dialogs;

/// <summary>
/// Captures a signature's *appearance* three ways: drawn freehand, typed in a handwriting face,
/// or imported as an image. Returns a transparent PNG.
///
/// Avalonia has no InkCanvas, so strokes are captured as polylines on a Canvas and rendered to a
/// bitmap with RenderTargetBitmap.
/// </summary>
public partial class SignatureCaptureDialog : Window
{
    /// <summary>The captured signature, as PNG bytes with a transparent background.</summary>
    public sealed record Result(byte[] Png);

    private static readonly string[] ScriptFonts =
        ["Segoe Script", "Brush Script MT", "Lucida Handwriting", "Gabriola", "Georgia"];

    private readonly Canvas _ink;
    private readonly TabControl _tabs;
    private readonly TextBox _typedName;
    private readonly ComboBox _typedFont;
    private readonly TextBlock _typedPreview;
    private readonly Image _imagePreview;
    private readonly TextBlock _imageLabel;
    private readonly Button _useButton;

    private Polyline? _stroke;
    private byte[]? _importedPng;

    public SignatureCaptureDialog()
    {
        AvaloniaXamlLoader.Load(this);

        _ink = this.FindControl<Canvas>("InkCanvas")!;
        _tabs = this.FindControl<TabControl>("Tabs")!;
        _typedName = this.FindControl<TextBox>("TypedName")!;
        _typedFont = this.FindControl<ComboBox>("TypedFont")!;
        _typedPreview = this.FindControl<TextBlock>("TypedPreview")!;
        _imagePreview = this.FindControl<Image>("ImagePreview")!;
        _imageLabel = this.FindControl<TextBlock>("ImageLabel")!;
        _useButton = this.FindControl<Button>("UseButton")!;

        // Only offer handwriting faces the machine actually has.
        var installed = FontManager.Current.SystemFonts.Select(f => f.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var available = ScriptFonts.Where(installed.Contains).ToList();
        if (available.Count == 0) available.Add("Arial");
        _typedFont.ItemsSource = available;
        _typedFont.SelectedIndex = 0;

        _typedName.TextChanged += (_, _) => UpdateTypedPreview();
        _typedFont.SelectionChanged += (_, _) => UpdateTypedPreview();

        _ink.PointerPressed += OnInkPressed;
        _ink.PointerMoved += OnInkMoved;
        _ink.PointerReleased += OnInkReleased;

        UpdateTypedPreview();
    }

    // ---------------------------------------------------------------- draw

    private void OnInkPressed(object? sender, PointerPressedEventArgs e)
    {
        var p = e.GetPosition(_ink);
        _stroke = new Polyline
        {
            Stroke = Brushes.Black,
            StrokeThickness = 2.4,
            StrokeLineCap = PenLineCap.Round,
            StrokeJoin = PenLineJoin.Round,
            Points = [p],
        };
        _ink.Children.Add(_stroke);
        e.Pointer.Capture(_ink);
    }

    private void OnInkMoved(object? sender, PointerEventArgs e)
    {
        if (_stroke is null) return;
        // Points is a copy-on-read collection — reassign to force a redraw.
        var pts = new List<Point>(_stroke.Points) { e.GetPosition(_ink) };
        _stroke.Points = pts;
    }

    private void OnInkReleased(object? sender, PointerReleasedEventArgs e)
    {
        _stroke = null;
        e.Pointer.Capture(null);
    }

    private void OnClearInk(object? sender, RoutedEventArgs e) => _ink.Children.Clear();

    // ---------------------------------------------------------------- type

    private void UpdateTypedPreview()
    {
        _typedPreview.Text = string.IsNullOrWhiteSpace(_typedName.Text) ? "" : _typedName.Text;
        if (_typedFont.SelectedItem is string family)
            _typedPreview.FontFamily = new FontFamily(family);
    }

    // ---------------------------------------------------------------- image

    private async void OnPickImage(object? sender, RoutedEventArgs e)
    {
        var path = await FilePicker.OpenFileAsync("Choose a signature image", FilePicker.Images);
        if (path is null) return;

        try
        {
            _importedPng = await File.ReadAllBytesAsync(path);
            using var ms = new MemoryStream(_importedPng);
            _imagePreview.Source = new Bitmap(ms);
            _imageLabel.Text = System.IO.Path.GetFileName(path);
        }
        catch (Exception ex)
        {
            _importedPng = null;
            _imagePreview.Source = null;
            _imageLabel.Text = $"Could not read that image: {ex.Message}";
        }
    }

    // ---------------------------------------------------------------- result

    private void OnCancel(object? sender, RoutedEventArgs e) => Close(null);

    private void OnUse(object? sender, RoutedEventArgs e)
    {
        byte[]? png = _tabs.SelectedIndex switch
        {
            0 => RenderInk(),
            1 => RenderTyped(),
            _ => _importedPng,
        };

        if (png is null || png.Length == 0)
        {
            // Nothing to use — say so rather than closing with an empty signature.
            _useButton.Content = _tabs.SelectedIndex switch
            {
                0 => "Draw something first",
                1 => "Type a name first",
                _ => "Choose an image first",
            };
            return;
        }

        Close(new Result(png));
    }

    /// <summary>Renders the drawn strokes to a transparent PNG, cropped to the ink.</summary>
    private byte[]? RenderInk()
    {
        if (_ink.Children.Count == 0) return null;

        // Bounds of the ink, so the signature isn't mostly empty canvas.
        double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
        foreach (var child in _ink.Children)
        {
            if (child is not Polyline pl) continue;
            foreach (var p in pl.Points)
            {
                minX = Math.Min(minX, p.X); minY = Math.Min(minY, p.Y);
                maxX = Math.Max(maxX, p.X); maxY = Math.Max(maxY, p.Y);
            }
        }
        if (minX > maxX || minY > maxY) return null;

        const double pad = 8;
        minX = Math.Max(0, minX - pad); minY = Math.Max(0, minY - pad);
        maxX += pad; maxY += pad;

        double w = Math.Max(1, maxX - minX), h = Math.Max(1, maxY - minY);

        // Render at 2× so the signature stays crisp when scaled into the PDF.
        const double scale = 2.0;
        var target = new RenderTargetBitmap(
            new PixelSize((int)(w * scale), (int)(h * scale)), new Vector(96 * scale, 96 * scale));

        using (var ctx = target.CreateDrawingContext())
        {
            var pen = new Pen(Brushes.Black, 2.4, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
            foreach (var child in _ink.Children)
            {
                if (child is not Polyline pl || pl.Points.Count < 2) continue;

                var geo = new StreamGeometry();
                using (var g = geo.Open())
                {
                    g.BeginFigure(Shift(pl.Points[0]), false);
                    for (int i = 1; i < pl.Points.Count; i++) g.LineTo(Shift(pl.Points[i]));
                    g.EndFigure(false);
                }
                ctx.DrawGeometry(null, pen, geo);
            }
        }

        return Encode(target);

        Point Shift(Point p) => new(p.X - minX, p.Y - minY);
    }

    /// <summary>Renders the typed name to a transparent PNG.</summary>
    private byte[]? RenderTyped()
    {
        var name = _typedName.Text;
        if (string.IsNullOrWhiteSpace(name)) return null;

        string family = _typedFont.SelectedItem as string ?? "Arial";
        var typeface = new Typeface(new FontFamily(family));
        var text = new FormattedText(
            name, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            typeface, 56, Brushes.Black);

        const double pad = 12;
        int w = (int)Math.Ceiling(text.Width + pad * 2);
        int h = (int)Math.Ceiling(text.Height + pad * 2);
        if (w <= 0 || h <= 0) return null;

        const double scale = 2.0;
        var target = new RenderTargetBitmap(
            new PixelSize((int)(w * scale), (int)(h * scale)), new Vector(96 * scale, 96 * scale));

        using (var ctx = target.CreateDrawingContext())
            ctx.DrawText(text, new Point(pad, pad));

        return Encode(target);
    }

    private static byte[] Encode(RenderTargetBitmap bmp)
    {
        using var ms = new MemoryStream();
        bmp.Save(ms, new PngBitmapEncoderOptions());   // PNG, alpha preserved
        return ms.ToArray();
    }

    /// <summary>Shows the dialog. Returns the signature PNG, or <c>null</c> if cancelled.</summary>
    public static Task<Result?> ShowAsync(Window owner) =>
        new SignatureCaptureDialog().ShowDialog<Result?>(owner);
}
