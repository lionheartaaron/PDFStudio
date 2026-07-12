using System.IO.Compression;
using System.Runtime.InteropServices;
using PdfSharp.Pdf;
using SkiaSharp;

namespace PdfStudio.Pdf.Signing;

/// <summary>
/// Turns a captured signature (a PNG, usually with a transparent background) into a PDF image
/// XObject that can be referenced from an appearance stream.
///
/// <para><see cref="PdfIncrementalSigner"/> cannot use PdfSharp's <c>XGraphics.DrawImage</c>,
/// because it has to own the object graph it appends to the file. So the pixels are decoded here
/// and written as a plain <c>/DeviceRGB</c> image with the alpha channel carried in an
/// <c>/SMask</c> — which is how a PDF does transparency.</para>
/// </summary>
internal static class SignatureImageXObject
{
    /// <summary>
    /// Decodes <paramref name="png"/> and adds the image (and its soft mask, if it has one) to
    /// <paramref name="doc"/>. Returns false — rather than throwing — if the bytes are not an
    /// image we can read: a bad picture must never be the reason a signature fails.
    /// </summary>
    internal static bool TryBuild(
        PdfDocument doc, byte[] png, out PdfDictionary image, out int width, out int height)
    {
        image = null!;
        width = height = 0;

        try
        {
            using var decoded = SKImage.FromEncodedData(png);
            if (decoded is null || decoded.Width <= 0 || decoded.Height <= 0) return false;

            // Ask for straight (un-premultiplied) RGBA: premultiplied alpha would darken the
            // strokes as they fade out, because PDF composites with straight alpha.
            var info = new SKImageInfo(
                decoded.Width, decoded.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul);

            var rgba = new byte[info.BytesSize];
            var pinned = GCHandle.Alloc(rgba, GCHandleType.Pinned);
            try
            {
                if (!decoded.ReadPixels(info, pinned.AddrOfPinnedObject(), info.RowBytes, 0, 0))
                    return false;
            }
            finally
            {
                pinned.Free();
            }

            width = decoded.Width;
            height = decoded.Height;
            int pixels = width * height;

            var rgb = new byte[pixels * 3];
            var alpha = new byte[pixels];
            bool transparent = false;

            for (int i = 0; i < pixels; i++)
            {
                rgb[i * 3] = rgba[i * 4];
                rgb[i * 3 + 1] = rgba[i * 4 + 1];
                rgb[i * 3 + 2] = rgba[i * 4 + 2];
                alpha[i] = rgba[i * 4 + 3];
                if (alpha[i] != 255) transparent = true;
            }

            image = ImageObject(doc, width, height, "/DeviceRGB", Deflate(rgb));
            if (transparent)
                image.Elements.SetReference("/SMask",
                    ImageObject(doc, width, height, "/DeviceGray", Deflate(alpha)));

            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// The inverse of <see cref="TryBuild"/>: decodes an image XObject already embedded in a
    /// signature's appearance stream back into a PNG.
    ///
    /// <para>Our own PDFium-based rasteriser refuses to draw <c>/FT /Sig</c> widget appearances at
    /// all (a PDFium limitation, not a bug here), so a freshly-opened, already-signed document has
    /// no other way to show the actual captured signature in the preview — it has to be read
    /// straight back out of the PDF bytes rather than rendered.</para>
    /// </summary>
    internal static bool TryExtract(PdfDictionary image, out byte[] png)
    {
        png = [];
        try
        {
            int w = image.Elements.GetInteger("/Width");
            int h = image.Elements.GetInteger("/Height");
            if (w <= 0 || h <= 0 || (long)w * h > 64_000_000) return false;

            byte[]? rgb = image.Stream?.UnfilteredValue;
            if (rgb is null) return false;

            bool gray = image.Elements.GetName("/ColorSpace") == "/DeviceGray";
            int pixels = w * h;
            if (rgb.Length < (gray ? pixels : pixels * 3)) return false;

            byte[]? alpha = image.Elements.GetDictionary("/SMask")?.Stream?.UnfilteredValue;

            var rgba = new byte[pixels * 4];
            for (int i = 0; i < pixels; i++)
            {
                byte r, g, b;
                if (gray) { r = g = b = rgb[i]; }
                else { r = rgb[i * 3]; g = rgb[i * 3 + 1]; b = rgb[i * 3 + 2]; }
                rgba[i * 4] = r; rgba[i * 4 + 1] = g; rgba[i * 4 + 2] = b;
                rgba[i * 4 + 3] = alpha is { } a && a.Length > i ? a[i] : (byte)255;
            }

            var info = new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Unpremul);
            var pinned = GCHandle.Alloc(rgba, GCHandleType.Pinned);
            try
            {
                using var bmp = new SKBitmap();
                bmp.InstallPixels(info, pinned.AddrOfPinnedObject(), info.RowBytes);
                using var encoded = SKImage.FromBitmap(bmp).Encode(SKEncodedImageFormat.Png, 100);
                if (encoded is null) return false;
                png = encoded.ToArray();
                return png.Length > 0;
            }
            finally { pinned.Free(); }
        }
        catch
        {
            return false;
        }
    }

    private static PdfDictionary ImageObject(
        PdfDocument doc, int width, int height, string colorSpace, byte[] deflated)
    {
        var img = new PdfDictionary(doc);
        img.Elements.SetName("/Type", "/XObject");
        img.Elements.SetName("/Subtype", "/Image");
        img.Elements.SetInteger("/Width", width);
        img.Elements.SetInteger("/Height", height);
        img.Elements.SetName("/ColorSpace", colorSpace);
        img.Elements.SetInteger("/BitsPerComponent", 8);
        img.Elements.SetName("/Filter", "/FlateDecode");
        img.CreateStream(deflated);
        doc.Internals.AddObject(img);
        return img;
    }

    /// <summary>zlib-wrapped deflate — what a PDF means by <c>/FlateDecode</c>.</summary>
    private static byte[] Deflate(byte[] data)
    {
        using var output = new MemoryStream();
        using (var z = new ZLibStream(output, CompressionLevel.SmallestSize, leaveOpen: true))
            z.Write(data, 0, data.Length);
        return output.ToArray();
    }
}
