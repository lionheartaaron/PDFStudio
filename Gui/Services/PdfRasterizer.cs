using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Docnet.Core;
using Docnet.Core.Models;

namespace PdfStudio.Gui.Services;

/// <summary>
/// Renders PDF pages to Avalonia bitmaps using PDFium (via Docnet.Core). Used to show a
/// true, paginated preview of exactly what a document looks like. All calls run on a
/// background thread and are serialised — the underlying PDFium library is a single,
/// non-reentrant native instance.
/// </summary>
public static class PdfRasterizer
{
    private static readonly object Sync = new();

    /// <summary>
    /// Rasterises every page of a PDF file. <paramref name="scale"/> multiplies the native
    /// point dimensions (2.0 ≈ 144 DPI, sharp on screen). Rendered on white.
    /// <paramref name="annotations"/> draws widget annotations (form fields) too — PDFium omits
    /// them by default, so a form would otherwise preview as a blank page.
    /// </summary>
    public static IReadOnlyList<Bitmap> RenderFile(string pdfPath, double scale = 2.0, bool annotations = false) =>
        RenderBytes(File.ReadAllBytes(pdfPath), scale, annotations);

    public static IReadOnlyList<Bitmap> RenderBytes(byte[] pdfBytes, double scale = 2.0, bool annotations = false)
    {
        // Only the native PDFium calls need the lock. Extract every page's raw BGRA buffer
        // while holding it, then release it before doing any managed pixel work — that keeps
        // the (non-reentrant) native critical section as short as possible, so a concurrent
        // rasterization elsewhere in the app isn't blocked behind CPU-bound byte munging.
        var raw = new List<(byte[] Bgra, int W, int H)>();
        lock (Sync)
        {
            using var docReader = DocLib.Instance.GetDocReader(pdfBytes, new PageDimensions(scale));
            int count = docReader.GetPageCount();
            for (int i = 0; i < count; i++)
            {
                using var pageReader = docReader.GetPageReader(i);
                int w = pageReader.GetPageWidth();
                int h = pageReader.GetPageHeight();
                if (w <= 0 || h <= 0) continue;

                // BGRA8888, transparent where blank.
                var bgra = annotations
                    ? pageReader.GetImage(RenderFlags.RenderAnnotations)
                    : pageReader.GetImage();
                raw.Add((bgra, w, h));
            }
        }

        // Alpha-flattening is pure per-pixel byte math with no PDFium involvement — safe (and
        // worth it on multi-page documents) to run across pages in parallel.
        Parallel.ForEach(raw, p => CompositeOverWhite(p.Bgra));

        var pages = new List<Bitmap>(raw.Count);
        foreach (var (bgra, w, h) in raw)
            pages.Add(ToBitmap(bgra, w, h));
        return pages;
    }


    /// <summary>Returns the page count of a PDF without keeping the rasterised pages.</summary>
    public static int PageCount(string pdfPath)
    {
        lock (Sync)
        {
            using var docReader = DocLib.Instance.GetDocReader(
                File.ReadAllBytes(pdfPath), new PageDimensions(1));
            return docReader.GetPageCount();
        }
    }

    // Flatten straight-alpha PDFium output onto an opaque white page, so blank areas and
    // anti-aliased edges read correctly regardless of the viewer's theme.
    private static void CompositeOverWhite(byte[] bgra)
    {
        for (int i = 0; i + 3 < bgra.Length; i += 4)
        {
            byte a = bgra[i + 3];
            if (a == 255) continue;
            int inv = 255 - a;
            bgra[i]     = (byte)((bgra[i]     * a + 255 * inv) / 255); // B
            bgra[i + 1] = (byte)((bgra[i + 1] * a + 255 * inv) / 255); // G
            bgra[i + 2] = (byte)((bgra[i + 2] * a + 255 * inv) / 255); // R
            bgra[i + 3] = 255;
        }
    }

    private static Bitmap ToBitmap(byte[] bgra, int w, int h)
    {
        var bmp = new WriteableBitmap(
            new PixelSize(w, h), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Unpremul);
        using var fb = bmp.Lock();

        int srcStride = w * 4;
        int dstStride = fb.RowBytes;
        if (dstStride == srcStride)
        {
            Marshal.Copy(bgra, 0, fb.Address, Math.Min(bgra.Length, srcStride * h));
        }
        else
        {
            // Destination rows are padded — copy one scanline at a time.
            for (int y = 0; y < h; y++)
                Marshal.Copy(bgra, y * srcStride, fb.Address + y * dstStride, srcStride);
        }
        return bmp;
    }
}
