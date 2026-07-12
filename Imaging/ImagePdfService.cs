using PdfSharp;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using SkiaSharp;

namespace PdfStudio.Imaging;

/// <summary>How the image is scaled onto the page.</summary>
public enum ImageFit
{
    /// <summary>Whole image visible, scaled to fit inside the page (may letterbox). Default.</summary>
    Contain,
    /// <summary>Image scaled to cover the whole page, cropping the overflow (centre-out).</summary>
    Cover,
    /// <summary>Image stretched to the page, ignoring aspect ratio.</summary>
    Stretch,
}

/// <summary>Target page size for image pages.</summary>
public enum ImagePageMode { A4, Letter, Legal, A3, A5, Fit }

/// <summary>Page orientation for fixed page sizes.</summary>
public enum ImageOrient { Auto, Portrait, Landscape }

/// <summary>Layout options for placing images on PDF pages.</summary>
public sealed class ImageLayoutOptions
{
    public ImagePageMode PageMode = ImagePageMode.A4;
    public ImageOrient Orient = ImageOrient.Auto;
    public ImageFit Fit = ImageFit.Contain;

    /// <summary>Margin around the image on fixed-size pages, in points (72 pt = 1 inch).</summary>
    public double MarginPt = 0;

    /// <summary>Pixels-per-inch used to size pages in <see cref="ImagePageMode.Fit"/> mode.</summary>
    public double Dpi = 96;

    /// <summary>JPEG quality (1–100) used when re-encoding opaque images.</summary>
    public int JpegQuality = 90;

    /// <summary>Page background painted before the image; <c>null</c> leaves it unpainted.</summary>
    public XColor? Background = XColors.White;
}

/// <summary>
/// Reads raster images (PNG, JPEG, WebP, GIF, BMP, …) with SkiaSharp and lays them out
/// as PDF pages: aspect-ratio preserved, centred, scaled to the target page size.
///
/// SkiaSharp decodes the many source formats uniformly, then each image is re-encoded to
/// a PDF-friendly stream (JPEG for opaque photos, PNG when transparency is present) and
/// embedded with PdfSharp.
/// </summary>
public static class ImagePdfService
{
    /// <summary>Image file extensions SkiaSharp can decode here (lower-case, with dot).</summary>
    public static readonly IReadOnlySet<string> SupportedExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".jpe", ".jfif", ".gif", ".bmp", ".webp", ".ico", ".wbmp",
    };

    /// <summary>True if <paramref name="path"/> has an extension we treat as a raster image.</summary>
    public static bool IsSupported(string path) =>
        SupportedExtensions.Contains(Path.GetExtension(path));

    /// <summary>
    /// Returns the supported image files in a folder, sorted alphabetically.
    /// </summary>
    public static string[] GetImageFiles(string folder) =>
        Directory.EnumerateFiles(folder, "*", SearchOption.TopDirectoryOnly)
            .Where(IsSupported)
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
            .ToArray();

    /// <summary>
    /// Builds a PDF with one page per image and saves it to <paramref name="outputPath"/>.
    /// Returns the number of pages written. Throws <see cref="InvalidOperationException"/>
    /// if an image cannot be decoded.
    /// </summary>
    public static int Convert(IReadOnlyList<string> images, string outputPath, ImageLayoutOptions options)
    {
        if (images is null || images.Count == 0)
            throw new InvalidOperationException("No image files supplied to convert.");

        using var doc = new PdfDocument();
        // XImage reads lazily from the encoded stream, so the streams must stay alive
        // until the document is saved. Collect them and dispose only afterwards.
        var keepAlive = new List<IDisposable>();
        try
        {
            foreach (var image in images)
                AddImagePage(doc, image, options, keepAlive);

            int pages = doc.PageCount;
            doc.Save(outputPath);
            return pages;
        }
        finally
        {
            foreach (var d in keepAlive) d.Dispose();
        }
    }

    /// <summary>
    /// Renders a single image as one page appended to an already-open document.
    /// Any streams/images that must outlive this call (until the doc is saved) are
    /// added to <paramref name="keepAlive"/> for the caller to dispose after saving.
    /// </summary>
    public static void AddImagePage(
        PdfDocument doc, string imagePath, ImageLayoutOptions o, List<IDisposable> keepAlive)
    {
        using var bitmap = SKBitmap.Decode(imagePath);
        if (bitmap is null)
            throw new InvalidOperationException(
                $"Could not read image (unsupported or corrupt): {Path.GetFileName(imagePath)}");

        int iw = bitmap.Width, ih = bitmap.Height;
        if (iw <= 0 || ih <= 0)
            throw new InvalidOperationException($"Image has no pixels: {Path.GetFileName(imagePath)}");

        var xImage = EncodeToXImage(bitmap, imagePath, o.JpegQuality, keepAlive);

        var page = doc.AddPage();
        double pw, ph;
        if (o.PageMode == ImagePageMode.Fit)
        {
            pw = iw * 72.0 / o.Dpi;
            ph = ih * 72.0 / o.Dpi;
            page.Width = XUnit.FromPoint(pw);
            page.Height = XUnit.FromPoint(ph);
        }
        else
        {
            page.Size = ToPageSize(o.PageMode);
            bool landscape = o.Orient switch
            {
                ImageOrient.Landscape => true,
                ImageOrient.Portrait => false,
                _ => iw > ih,           // Auto: match the image's own orientation
            };
            page.Orientation = landscape ? PageOrientation.Landscape : PageOrientation.Portrait;
            pw = page.Width.Point;
            ph = page.Height.Point;
        }

        using var gfx = XGraphics.FromPdfPage(page);
        if (o.Background is XColor bg)
            gfx.DrawRectangle(new XSolidBrush(bg), 0, 0, pw, ph);

        var (dw, dh, dx, dy) = ComputeRect(iw, ih, pw, ph, o);
        gfx.DrawImage(xImage, dx, dy, dw, dh);
    }

    // ── Layout maths ─────────────────────────────────────────────────────────────

    /// <summary>
    /// Computes the draw rectangle (width, height, x, y) for the image on a page of the
    /// given size, honouring the fit mode. Contain/Stretch respect the margin; Cover fills
    /// the whole sheet edge-to-edge and lets the overflow be clipped by the page bounds.
    /// The result is always centred.
    /// </summary>
    private static (double w, double h, double x, double y) ComputeRect(
        int iw, int ih, double pw, double ph, ImageLayoutOptions o)
    {
        double margin = o.PageMode == ImagePageMode.Fit ? 0 : Math.Max(0, o.MarginPt);
        double imgAspect = (double)iw / ih;

        double dw, dh;
        switch (o.Fit)
        {
            case ImageFit.Stretch:
                dw = pw - 2 * margin;
                dh = ph - 2 * margin;
                break;

            case ImageFit.Cover:
                // Fill the entire page (margins ignored); overflow is clipped by the page.
                if (imgAspect > pw / ph) { dh = ph; dw = ph * imgAspect; }
                else                     { dw = pw; dh = pw / imgAspect; }
                break;

            default: // Contain
                double availW = pw - 2 * margin, availH = ph - 2 * margin;
                if (imgAspect > availW / availH) { dw = availW; dh = availW / imgAspect; }
                else                             { dh = availH; dw = availH * imgAspect; }
                break;
        }

        return (dw, dh, (pw - dw) / 2, (ph - dh) / 2);
    }

    private static PageSize ToPageSize(ImagePageMode mode) => mode switch
    {
        ImagePageMode.Letter => PageSize.Letter,
        ImagePageMode.Legal  => PageSize.Legal,
        ImagePageMode.A3     => PageSize.A3,
        ImagePageMode.A5     => PageSize.A5,
        _                    => PageSize.A4,
    };

    // ── Decode / re-encode ───────────────────────────────────────────────────────

    /// <summary>
    /// Re-encodes a decoded bitmap into a stream PdfSharp can embed and wraps it as an
    /// <see cref="XImage"/>. Opaque images become JPEG (small); images with real
    /// transparency stay PNG (lossless, alpha preserved). The backing stream and image
    /// are added to <paramref name="keepAlive"/> — they must live until the doc is saved.
    /// </summary>
    private static XImage EncodeToXImage(SKBitmap bitmap, string sourcePath, int jpegQuality, List<IDisposable> keepAlive)
    {
        bool transparent = HasActualTransparency(bitmap);
        var format = transparent ? SKEncodedImageFormat.Png : SKEncodedImageFormat.Jpeg;
        int quality = transparent ? 100 : Math.Clamp(jpegQuality, 1, 100);

        using var skImage = SKImage.FromBitmap(bitmap);
        using var data = skImage.Encode(format, quality)
            ?? throw new InvalidOperationException(
                $"Failed to encode image: {Path.GetFileName(sourcePath)}");

        var ms = new MemoryStream(data.ToArray());
        keepAlive.Add(ms);
        var xImage = XImage.FromStream(ms);
        keepAlive.Add(xImage);
        return xImage;
    }

    /// <summary>
    /// True if any pixel is not fully opaque. Cheap byte scan for 32-bpp bitmaps
    /// (alpha is the last byte of each pixel for both RGBA and BGRA); otherwise falls
    /// back to the declared alpha type.
    /// </summary>
    internal static bool HasActualTransparency(SKBitmap bmp)
    {
        if (bmp.AlphaType == SKAlphaType.Opaque) return false;
        if (bmp.BytesPerPixel != 4) return bmp.AlphaType != SKAlphaType.Opaque;

        var span = bmp.GetPixelSpan();
        for (int i = 3; i < span.Length; i += 4)
            if (span[i] != 0xFF) return true;
        return false;
    }
}
