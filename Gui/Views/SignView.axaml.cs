using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using PdfSharp.Drawing;
using PdfStudio.Gui.ViewModels;
using PdfStudio.Pdf.Forms;

namespace PdfStudio.Gui.Views;

/// <summary>
/// The Sign &amp; Fill page surface: drag a box on the rendered page to place a signature block or
/// a form field.
///
/// Pointer handling lives here rather than in the view model because the pixel→point transform is
/// a purely visual concern (it depends on the on-screen size of the page), and because
/// RelayCommand cannot carry a parameter.
/// </summary>
public partial class SignView : UserControl
{
    private readonly Canvas _overlay;
    private readonly Border _pageFrame;
    private readonly List<ToggleButton> _tools = [];

    private Point _dragStart;
    private Rectangle? _rubberBand;
    private bool _dragging;

    public SignView()
    {
        AvaloniaXamlLoader.Load(this);

        _overlay = this.FindControl<Canvas>("Overlay")!;
        _pageFrame = this.FindControl<Border>("PageFrame")!;

        foreach (var name in new[] { "ToolSignature", "ToolText", "ToolCheck", "ToolCombo", "ToolSigField" })
            if (this.FindControl<ToggleButton>(name) is { } t) _tools.Add(t);

        _overlay.PointerPressed += OnPointerPressed;
        _overlay.PointerMoved += OnPointerMoved;
        _overlay.PointerReleased += OnPointerReleased;

        DataContextChanged += (_, _) => Hook();
        Hook();
    }

    private SignViewModel? Vm => DataContext as SignViewModel;

    private void Hook()
    {
        if (Vm is not { } vm) return;
        vm.PropertyChanged += (_, e) =>
        {
            // Redraw the adorners whenever the page, zoom, or placement set changes.
            if (e.PropertyName is nameof(SignViewModel.PagePlacements)
                or nameof(SignViewModel.CurrentPageImage)
                or nameof(SignViewModel.PageWidth)
                or nameof(SignViewModel.Tool)
                or nameof(SignViewModel.ActiveHighlightRect)
                or nameof(SignViewModel.StepValue)
                or nameof(SignViewModel.StepSelectedOption)
                or nameof(SignViewModel.StepChecked)
                or nameof(SignViewModel.SignaturePreview)
                or nameof(SignViewModel.SignedMarksOnPage)
                or nameof(SignViewModel.CompletedStepPreviewsOnPage))
            {
                SyncToolButtons();
                Dispatcher.UIThread.Post(DrawAdorners);
            }
        };
    }

    // ---------------------------------------------------------------- tools

    private void OnToolClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm || sender is not ToggleButton clicked) return;

        var tool = Enum.TryParse<PlacementTool>(clicked.Tag as string, out var t) ? t : PlacementTool.Select;

        // Clicking the active tool turns it off — the buttons behave as one exclusive group.
        vm.Tool = vm.Tool == tool ? PlacementTool.Select : tool;
        SyncToolButtons();
    }

    private void SyncToolButtons()
    {
        if (Vm is not { } vm) return;
        foreach (var b in _tools)
            b.IsChecked = (b.Tag as string) == vm.Tool.ToString();
    }

    // ---------------------------------------------------------------- drag to place

    private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (Vm is not { HasDoc: true } vm || vm.Tool == PlacementTool.Select) return;

        _dragStart = e.GetPosition(_overlay);
        _dragging = true;

        _rubberBand = new Rectangle
        {
            Stroke = new SolidColorBrush(Color.FromRgb(45, 106, 159)),
            StrokeThickness = 1.5,
            StrokeDashArray = [4, 3],
            Fill = new SolidColorBrush(Color.FromArgb(40, 45, 106, 159)),
        };
        Canvas.SetLeft(_rubberBand, _dragStart.X);
        Canvas.SetTop(_rubberBand, _dragStart.Y);
        _overlay.Children.Add(_rubberBand);

        e.Pointer.Capture(_overlay);
    }

    private void OnPointerMoved(object? sender, PointerEventArgs e)
    {
        if (!_dragging || _rubberBand is null) return;

        var p = e.GetPosition(_overlay);
        var r = Norm(_dragStart, p);

        Canvas.SetLeft(_rubberBand, r.X);
        Canvas.SetTop(_rubberBand, r.Y);
        _rubberBand.Width = r.Width;
        _rubberBand.Height = r.Height;
    }

    private async void OnPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_dragging || Vm is not { } vm) return;

        _dragging = false;
        e.Pointer.Capture(null);

        var end = e.GetPosition(_overlay);
        var box = Norm(_dragStart, end);

        if (_rubberBand is not null)
        {
            _overlay.Children.Remove(_rubberBand);
            _rubberBand = null;
        }

        // Ignore a stray click.
        if (box.Width < 6 || box.Height < 6) { DrawAdorners(); return; }

        await vm.AddPlacementAsync(ToPdfPoints(box, vm));
        DrawAdorners();
    }

    private static Rect Norm(Point a, Point b) => new(
        Math.Min(a.X, b.X), Math.Min(a.Y, b.Y),
        Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));

    // ---------------------------------------------------------------- coordinate transform
    //
    // Three coordinate spaces are in play:
    //   • PDF space   — a widget's /Rect or a placement's rect: bottom-left origin, unrotated,
    //                    in the page's own points. This is what every field/placement rect is
    //                    stored in, and what PDFium's rendering ignores when laying out pixels
    //                    (it bakes /Rotate into the bitmap itself).
    //   • Display space — top-left origin, in points, *as rendered* — i.e. after applying
    //                    /Rotate, so its width/height match the on-screen bitmap's aspect ratio.
    //   • Screen space — display space scaled to device-independent pixels.
    //
    // Going PDF → screen therefore means: rotate, then flip Y (bottom-left → top-left), then
    // scale. The rotation step is a no-op for the (overwhelmingly common) unrotated case.

    /// <summary>Device-independent pixels per display point, on each axis independently — derived
    /// from the overlay's *actual measured* size rather than assumed from zoom, so any rounding
    /// difference between PdfSharp's page size and PDFium's rendered pixel size self-corrects
    /// instead of quietly warping the overlay relative to the image beneath it.</summary>
    private (double X, double Y) Scale(SignViewModel vm)
    {
        double dw = vm.CurrentPageDisplayWidthPoints;
        double dh = vm.CurrentPageDisplayHeightPoints;

        double displayedW = _overlay.Bounds.Width > 0 ? _overlay.Bounds.Width : dw * vm.Zoom;
        double displayedH = _overlay.Bounds.Height > 0 ? _overlay.Bounds.Height : dh * vm.Zoom;

        return (dw > 0 ? displayedW / dw : 1, dh > 0 ? displayedH / dh : 1);
    }

    /// <summary>PDF-space point → display-space point (shift out of the page's own box origin,
    /// rotate, then flip Y to a top-left origin). The origin shift matters for pages whose
    /// /MediaBox doesn't start at (0,0), or that declare a /CropBox inset from it — PDFium
    /// rasterises relative to that box's lower-left corner, not absolute PDF space, so skipping
    /// it would leave every widget a few points off from where it actually renders.</summary>
    private static Point PdfToDisplay(double x, double y, SignViewModel vm)
    {
        x -= vm.CurrentPageOriginX;
        y -= vm.CurrentPageOriginY;
        return vm.CurrentPageRotation switch
        {
            90 => new Point(y, x),
            180 => new Point(vm.CurrentPageWidthPoints - x, y),
            270 => new Point(vm.CurrentPageHeightPoints - y, vm.CurrentPageWidthPoints - x),
            _ => new Point(x, vm.CurrentPageHeightPoints - y),
        };
    }

    /// <summary>Display-space point → PDF-space point (the inverse of <see cref="PdfToDisplay"/>).</summary>
    private static Point DisplayToPdf(double x, double y, SignViewModel vm)
    {
        var p = vm.CurrentPageRotation switch
        {
            90 => new Point(y, x),
            180 => new Point(vm.CurrentPageWidthPoints - x, y),
            270 => new Point(vm.CurrentPageWidthPoints - y, vm.CurrentPageHeightPoints - x),
            _ => new Point(x, vm.CurrentPageHeightPoints - y),
        };
        return new Point(p.X + vm.CurrentPageOriginX, p.Y + vm.CurrentPageOriginY);
    }

    /// <summary>
    /// Screen rect → PDF rect (the inverse of <see cref="ToScreen"/>). Screen space is top-left
    /// origin; PDF user space is bottom-left and unrotated — see the coordinate-space note above.
    /// </summary>
    private XRect ToPdfPoints(Rect r, SignViewModel vm)
    {
        var (sx, sy) = Scale(vm);

        // Two opposite corners, screen → display → PDF, then normalised — rotation can swap
        // which corner ends up top-left/bottom-right, so min/max rather than assuming an order.
        var a = DisplayToPdf(r.X / sx, r.Y / sy, vm);
        var b = DisplayToPdf((r.X + r.Width) / sx, (r.Y + r.Height) / sy, vm);

        double x = Math.Min(a.X, b.X), y = Math.Min(a.Y, b.Y);
        return new XRect(x, y, Math.Abs(b.X - a.X), Math.Abs(b.Y - a.Y));
    }

    /// <summary>PDF rect → screen rect (the inverse of <see cref="ToPdfPoints"/>).</summary>
    private Rect ToScreen(XRect r, SignViewModel vm)
    {
        var (sx, sy) = Scale(vm);

        var a = PdfToDisplay(r.X, r.Y, vm);
        var b = PdfToDisplay(r.X + r.Width, r.Y + r.Height, vm);

        double x = Math.Min(a.X, b.X) * sx, y = Math.Min(a.Y, b.Y) * sy;
        double w = Math.Abs(b.X - a.X) * sx, h = Math.Abs(b.Y - a.Y) * sy;
        return new Rect(x, y, w, h);
    }

    // ---------------------------------------------------------------- adorners

    /// <summary>Redraws the boxes for everything placed on the page currently shown.</summary>
    private void DrawAdorners()
    {
        if (Vm is not { } vm) return;

        _overlay.Children.Clear();
        if (!vm.HasDoc) return;

        // Signatures already on the document. PDFium doesn't draw signature-field appearances, so
        // without this a signed block would look empty in the preview — we badge it ourselves.
        foreach (var mark in vm.SignedMarksOnPage)
        {
            var mr = ToScreen(mark.Rect, vm);
            var colour = mark.Intact ? Color.FromRgb(33, 128, 74) : Color.FromRgb(176, 58, 46);

            var box = new Rectangle
            {
                Width = Math.Max(1, mr.Width),
                Height = Math.Max(1, mr.Height),
                Stroke = new SolidColorBrush(colour),
                StrokeThickness = 1.5,
                Fill = new SolidColorBrush(Color.FromArgb(30, colour.R, colour.G, colour.B)),
                RadiusX = 2,
                RadiusY = 2,
            };
            Canvas.SetLeft(box, mr.X);
            Canvas.SetTop(box, mr.Y);
            _overlay.Children.Add(box);

            // The actual captured signature (drawn, typed, or an uploaded picture), when we know
            // it's ours — otherwise the badge below is all there is to show.
            if (mark.Image is { Length: > 0 } imgBytes && TryDecode(imgBytes) is { } sigBmp)
            {
                var img = new Image
                {
                    Source = sigBmp,
                    Stretch = Stretch.Uniform,
                    Width = Math.Max(1, mr.Width) - 6,
                    Height = Math.Max(1, mr.Height) - 6,
                    HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left,
                    IsHitTestVisible = false,
                };
                Canvas.SetLeft(img, mr.X + 3);
                Canvas.SetTop(img, mr.Y + 3);
                _overlay.Children.Add(img);
            }

            var chip = new TextBlock
            {
                Text = (mark.Intact ? "✓ Signed" : "⚠ Signed") +
                       (string.IsNullOrWhiteSpace(mark.Signer) ? "" : $" · {mark.Signer}"),
                FontSize = 10,
                FontWeight = FontWeight.SemiBold,
                Padding = new Thickness(4, 1),
                Foreground = Brushes.White,
                Background = new SolidColorBrush(colour),
                IsHitTestVisible = false,
            };
            Canvas.SetLeft(chip, mr.X);
            Canvas.SetTop(chip, Math.Max(0, mr.Y - 15));
            _overlay.Children.Add(chip);
        }

        // Every field already filled or chosen-to-sign earlier in this walk, on the page shown —
        // so the preview keeps what you entered visible as you move on, not just the active field.
        // Not gated on vm.SessionActive: the view model keeps yielding these for a walk that just
        // finished but isn't saved yet, so the overlay doesn't go blank while the save prompt is up.
        foreach (var p in vm.CompletedStepPreviewsOnPage)
        {
            var r = ToScreen(p.Rect, vm);

            var box = new Rectangle
            {
                Width = Math.Max(1, r.Width),
                Height = Math.Max(1, r.Height),
                Stroke = new SolidColorBrush(Color.FromRgb(63, 143, 88)),
                StrokeThickness = 1.25,
                StrokeDashArray = [3, 2],
                Fill = new SolidColorBrush(Color.FromArgb(22, 63, 143, 88)),
                RadiusX = 2,
                RadiusY = 2,
                IsHitTestVisible = false,
            };
            Canvas.SetLeft(box, r.X);
            Canvas.SetTop(box, r.Y);
            _overlay.Children.Add(box);

            if (p.IsSignature) DrawPreviewSignature(r, vm.SignaturePreview);
            else if (p.Kind == FormFieldKind.CheckBox) { if (!string.IsNullOrEmpty(p.Text)) DrawPreviewCheck(r); }
            else DrawPreviewText(r, p.Text, active: false, multiline: p.Multiline);
        }

        // During a guided session, spotlight the field the walk is currently on.
        if (vm.ActiveHighlightRect is { } active && vm.ActiveHighlightPage == vm.CurrentPage)
        {
            var r = ToScreen(active, vm);
            var glow = new Rectangle
            {
                Width = Math.Max(1, r.Width),
                Height = Math.Max(1, r.Height),
                Stroke = new SolidColorBrush(Color.FromRgb(214, 128, 0)),
                StrokeThickness = 2.5,
                Fill = new SolidColorBrush(Color.FromArgb(48, 245, 176, 0)),
                RadiusX = 2,
                RadiusY = 2,
            };
            Canvas.SetLeft(glow, r.X);
            Canvas.SetTop(glow, r.Y);
            _overlay.Children.Add(glow);

            var here = new TextBlock
            {
                Text = "Here",
                FontSize = 10,
                FontWeight = FontWeight.SemiBold,
                Padding = new Thickness(4, 1),
                Foreground = Brushes.White,
                Background = new SolidColorBrush(Color.FromRgb(214, 128, 0)),
                IsHitTestVisible = false,
            };
            Canvas.SetLeft(here, r.X);
            Canvas.SetTop(here, Math.Max(0, r.Y - 15));
            _overlay.Children.Add(here);

            // What the walk step actually holds right now, so it shows up as you go rather than
            // only after the whole session is saved and the page is re-rasterised.
            if (vm.SessionActive) DrawStepPreview(vm, r);
        }

        foreach (var p in vm.PagePlacements)
        {
            var r = ToScreen(p.Rect, vm);
            bool isSignature = p.Tool == PlacementTool.Signature;

            var box = new Rectangle
            {
                Width = Math.Max(1, r.Width),
                Height = Math.Max(1, r.Height),
                Stroke = new SolidColorBrush(isSignature
                    ? Color.FromRgb(45, 106, 159)
                    : Color.FromRgb(120, 130, 145)),
                StrokeThickness = 1.5,
                Fill = new SolidColorBrush(isSignature
                    ? Color.FromArgb(36, 45, 106, 159)
                    : Color.FromArgb(28, 120, 130, 145)),
                RadiusX = 2,
                RadiusY = 2,
            };
            Canvas.SetLeft(box, r.X);
            Canvas.SetTop(box, r.Y);
            _overlay.Children.Add(box);

            var tag = new TextBlock
            {
                Text = p.Label,
                FontSize = 10,
                Padding = new Thickness(4, 1),
                Foreground = Brushes.White,
                Background = new SolidColorBrush(isSignature
                    ? Color.FromRgb(45, 106, 159)
                    : Color.FromRgb(120, 130, 145)),
                IsHitTestVisible = false,
            };
            Canvas.SetLeft(tag, r.X);
            Canvas.SetTop(tag, Math.Max(0, r.Y - 15));
            _overlay.Children.Add(tag);
        }
    }

    /// <summary>
    /// Draws what the guided-walk step currently holds directly onto the canvas, inside the active
    /// highlight rect <paramref name="r"/> — the captured signature image, the typed text, the
    /// chosen option, or a check mark. This is what makes the page look "live" while filling it in:
    /// nothing is re-rendered from the PDF until the whole session is saved, so without this the
    /// canvas would show nothing changing as you type or capture a signature.
    /// </summary>
    private void DrawStepPreview(SignViewModel vm, Rect r)
    {
        if (vm.StepIsSignature)
        {
            if (vm.HasSignatureImage) DrawPreviewSignature(r, vm.SignaturePreview);
            return;
        }

        if (vm.StepIsCheck)
        {
            if (vm.StepChecked) DrawPreviewCheck(r);
            return;
        }

        string text = vm.StepIsChoice ? (vm.StepSelectedOption ?? "") : vm.StepValue ?? "";
        DrawPreviewText(r, text, active: true, multiline: vm.StepIsMultiline);
    }

    /// <summary>The captured signature image, fit into a preview rect — shared by the live active
    /// step and every already-completed signature step on the page.</summary>
    private void DrawPreviewSignature(Rect r, Bitmap? bmp)
    {
        if (bmp is null) return;

        var img = new Image
        {
            Source = bmp,
            Stretch = Stretch.Uniform,
            Width = Math.Max(1, r.Width) - 6,
            Height = Math.Max(1, r.Height) - 6,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left,
            IsHitTestVisible = false,
        };
        Canvas.SetLeft(img, r.X + 3);
        Canvas.SetTop(img, r.Y + 3);
        _overlay.Children.Add(img);
    }

    /// <summary>A typed/chosen value, fit into a preview rect — shared by the live active step
    /// (bright background) and every already-completed step on the page (a calmer, "already filled"
    /// tint so it reads as done rather than as the thing you're doing right now). Font size and
    /// layout mirror <c>PdfFieldAppearance.BuildText</c> — the code that actually builds the
    /// exported appearance stream — so the preview shows what will really be there: a single line,
    /// vertically centred, for a plain field; multiple lines wrapped and anchored to the top, for a
    /// multiline one. Without matching that, a multiline field previewed bigger and centred instead
    /// of top-anchored looked nothing like the box it would actually render into.</summary>
    private void DrawPreviewText(Rect r, string text, bool active, bool multiline)
    {
        if (string.IsNullOrEmpty(text)) return;

        // Two separate calculations, deliberately not mixed:
        //   • What point size the text IS — a fixed, industry-standard size (the same one
        //     PdfFieldAppearance.StandardFontSize gives the real exported appearance), identical
        //     for every field regardless of that field's own box height. Basing it on r.Height
        //     instead — as a previous version of this code did — made every field a different,
        //     seemingly arbitrary size purely because of how tall its box happened to be.
        //   • How big that fixed point size LOOKS on screen right now — purely current zoom, a
        //     later, unrelated multiplication (1 point ≈ 1 screen pixel at zoom 1, see Scale()).
        double zoom = Vm?.Zoom ?? 1.0;
        double fontSize = PdfFieldAppearance.StandardFontSize * zoom;

        var label = new TextBlock
        {
            Text = text,
            FontSize = fontSize,
            Foreground = Brushes.Black,
            Background = new SolidColorBrush(active
                ? Color.FromArgb(235, 255, 255, 255)
                : Color.FromArgb(210, 227, 244, 232)),
            Padding = new Thickness(3, 0),
            Width = Math.Max(1, r.Width) - 4,
            IsHitTestVisible = false,
        };

        if (multiline)
        {
            // Top-anchored and wrapped, like the real appearance stream — not a single centred
            // line — and clipped to the field's own height so overflow doesn't spill past the box,
            // the same as the exported appearance's /BBox would clip it.
            label.TextWrapping = Avalonia.Media.TextWrapping.Wrap;
            label.Height = Math.Max(1, r.Height);
            label.ClipToBounds = true;
            Canvas.SetTop(label, r.Y);
        }
        else
        {
            label.TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis;
            Canvas.SetTop(label, r.Y + Math.Max(0, (r.Height - fontSize) / 2 - 1));
        }

        Canvas.SetLeft(label, r.X + 2);
        _overlay.Children.Add(label);
    }

    /// <summary>A checked checkbox, fit into a preview rect — drawn as a vector tick rather than a
    /// font glyph so it always shows up regardless of how small the box is (a font glyph in a
    /// narrow TextBlock could get ellipsis-trimmed away to nothing).</summary>
    private void DrawPreviewCheck(Rect r)
    {
        double w = Math.Max(1, r.Width), h = Math.Max(1, r.Height);
        double pad = Math.Min(w, h) * 0.2;

        var tick = new Polyline
        {
            Points =
            [
                new Point(r.X + pad, r.Y + h * 0.55),
                new Point(r.X + w * 0.42, r.Y + h - pad),
                new Point(r.X + w - pad, r.Y + pad),
            ],
            Stroke = Brushes.Black,
            StrokeThickness = Math.Max(1.5, Math.Min(w, h) * 0.16),
            StrokeLineCap = PenLineCap.Round,
            StrokeJoin = PenLineJoin.Round,
            IsHitTestVisible = false,
        };
        _overlay.Children.Add(tick);
    }

    /// <summary>Decodes image bytes for the overlay. A bad or unreadable image must never crash
    /// the canvas — it just means no thumbnail is shown.</summary>
    private static Bitmap? TryDecode(byte[] bytes)
    {
        try
        {
            using var ms = new MemoryStream(bytes);
            return new Bitmap(ms);
        }
        catch
        {
            return null;
        }
    }
}
