using SkiaSharp;

namespace PdfStudio.Imaging;

/// <summary>
/// Decodes a local image with SkiaSharp and re-encodes it to a compact <c>data:</c> URI for
/// embedding in Markdown. The Author-tab preview and the exported PDF both render through
/// headless Chromium, which serves the document from a loopback origin and cannot reach local
/// file paths — so the pixels must travel inline.
///
/// WebP is used because it is dramatically smaller than the PNG/JPEG the source usually is and
/// Chromium renders it natively. (AVIF would be smaller still, but SkiaSharp's Win32 native
/// build ships without the AVIF encoder — <c>Encode(Avif, …)</c> returns <c>null</c> — so it is
/// not an option here.) Transparent images encode losslessly to keep crisp edges; opaque ones
/// use lossy WebP. If WebP is ever unavailable we fall back to PNG/JPEG, mirroring
/// <see cref="ImagePdfService"/>.
/// </summary>
public static class ImageEmbedder
{
    /// <summary>An image re-encoded for inline embedding, with its embedded pixel size.</summary>
    /// <param name="DataUri">A <c>data:&lt;mime&gt;;base64,…</c> URI ready to drop into Markdown.</param>
    /// <param name="Width">Embedded width in pixels (after any optimization downscale).</param>
    /// <param name="Height">Embedded height in pixels (after any optimization downscale).</param>
    /// <param name="Mime">MIME type of the encoded bytes (e.g. <c>image/webp</c>).</param>
    /// <param name="EncodedBytes">Size of the encoded (pre-base64) payload, for reporting.</param>
    /// <param name="SourceWidth">Width of the original file in pixels, before optimization.</param>
    /// <param name="SourceHeight">Height of the original file in pixels, before optimization.</param>
    public sealed record Embedded(
        string DataUri, int Width, int Height, string Mime, long EncodedBytes,
        int SourceWidth, int SourceHeight);

    /// <summary>Quality for lossy (opaque) WebP. 82 keeps photos clean while shrinking well.</summary>
    private const int WebpQuality = 82;

    /// <summary>
    /// Longest edge (px) an optimized image is downsampled to. A full-width image on A4 prints
    /// at ~300 DPI at this size (170mm content ≈ 6.7in × 300 ≈ 2000px), so it stays crisp for
    /// print while large phone photos shrink from tens of megapixels to a fraction of the data.
    /// </summary>
    private const int MaxOptimizedEdge = 2000;

    /// <summary>
    /// Reads <paramref name="path"/>, re-encodes it to a compact WebP (PNG/JPEG fallback) and
    /// returns it as a <c>data:</c> URI plus the image's dimensions. When <paramref name="optimize"/>
    /// is set (the default), images larger than <see cref="MaxOptimizedEdge"/> on their longest
    /// edge are downscaled first — preserving aspect ratio — so the embedded blob stays small.
    /// </summary>
    /// <exception cref="InvalidOperationException">The file can't be decoded or encoded.</exception>
    public static Embedded Embed(string path, bool optimize = true)
    {
        using var decoded = SKBitmap.Decode(path)
            ?? throw new InvalidOperationException(
                $"Could not read image (unsupported or corrupt): {Path.GetFileName(path)}");
        if (decoded.Width <= 0 || decoded.Height <= 0)
            throw new InvalidOperationException($"Image has no pixels: {Path.GetFileName(path)}");

        int sourceWidth = decoded.Width, sourceHeight = decoded.Height;

        // Optionally shrink oversized images so a full-page photo doesn't carry millions of
        // pixels the PDF can never show. Aspect ratio is preserved; small images are untouched.
        using var scaled = optimize ? Downscale(decoded, MaxOptimizedEdge) : null;
        var bitmap = scaled ?? decoded;

        bool transparent = ImagePdfService.HasActualTransparency(bitmap);
        using var image = SKImage.FromBitmap(bitmap);

        var (bytes, mime) = EncodeWebp(image, transparent)
                         ?? EncodeFallback(image, transparent, path);

        var dataUri = $"data:{mime};base64,{Convert.ToBase64String(bytes)}";
        return new Embedded(dataUri, bitmap.Width, bitmap.Height, mime, bytes.Length,
                            sourceWidth, sourceHeight);
    }

    /// <summary>
    /// Returns a copy of <paramref name="src"/> scaled so its longest edge is at most
    /// <paramref name="maxEdge"/> px, preserving aspect ratio; or <c>null</c> when it already
    /// fits and no resize is needed. High-quality Mitchell resampling keeps downscales clean.
    /// </summary>
    private static SKBitmap? Downscale(SKBitmap src, int maxEdge)
    {
        int longest = Math.Max(src.Width, src.Height);
        if (longest <= maxEdge) return null;

        double scale = (double)maxEdge / longest;
        int w = Math.Max(1, (int)Math.Round(src.Width * scale));
        int h = Math.Max(1, (int)Math.Round(src.Height * scale));

        var info = new SKImageInfo(w, h, src.ColorType, src.AlphaType);
        var sampling = new SKSamplingOptions(SKCubicResampler.Mitchell);
        return src.Resize(info, sampling)
            ?? throw new InvalidOperationException("Failed to resize image for optimization.");
    }

    /// <summary>Encodes to WebP; returns <c>null</c> if the native encoder is unavailable.</summary>
    private static (byte[] bytes, string mime)? EncodeWebp(SKImage image, bool transparent)
    {
        if (transparent)
        {
            // Lossless preserves alpha edges (logos, screenshots) without ringing artifacts.
            using var pixels = image.PeekPixels();
            if (pixels is null) return null;
            using var ms = new MemoryStream();
            var opts = new SKWebpEncoderOptions(SKWebpEncoderCompression.Lossless, 100);
            return pixels.Encode(ms, opts) ? (ms.ToArray(), "image/webp") : null;
        }

        using var data = image.Encode(SKEncodedImageFormat.Webp, WebpQuality);
        return data is null ? null : (data.ToArray(), "image/webp");
    }

    /// <summary>PNG (transparent) / JPEG (opaque) fallback, matching <see cref="ImagePdfService"/>.</summary>
    private static (byte[] bytes, string mime) EncodeFallback(SKImage image, bool transparent, string path)
    {
        var format = transparent ? SKEncodedImageFormat.Png : SKEncodedImageFormat.Jpeg;
        var mime   = transparent ? "image/png" : "image/jpeg";
        int quality = transparent ? 100 : WebpQuality;

        using var data = image.Encode(format, quality)
            ?? throw new InvalidOperationException(
                $"Failed to encode image: {Path.GetFileName(path)}");
        return (data.ToArray(), mime);
    }
}
