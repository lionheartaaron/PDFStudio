using PdfSharp.Drawing;
using PdfSharp.Pdf;

namespace PdfStudio.Pdf;

/// <summary>Where to place an image stamp on the page.</summary>
public enum StampPosition { Center, TopLeft, TopRight, BottomLeft, BottomRight }

/// <summary>Options for a text watermark.</summary>
internal sealed class WatermarkOptions
{
    public string Text = "DRAFT";
    public double Opacity = 0.15;
    public string Color = "red";
    public double FontSize = 72;
    public double Angle = 45;
    public IReadOnlyList<int>? Pages;   // null = every page
}

/// <summary>
/// Draws text watermarks and image stamps onto existing pages, and produces
/// N-up (2/4 pages per sheet) layouts. All drawing requires the source document
/// to be opened in <c>Modify</c> mode.
/// </summary>
public static class PdfWatermarkService
{
    static PdfWatermarkService() => PdfFonts.UseInstalledFonts();

    /// <summary>Stamps semi-transparent, rotated text across the selected pages. Returns pages stamped.</summary>
    internal static int TextWatermark(PdfDocument doc, WatermarkOptions o, string outputPath)
    {
        var color = ResolveColor(o.Color);
        color.A = Math.Clamp(o.Opacity, 0.0, 1.0);
        var brush = new XSolidBrush(color);
        var font = new XFont("Arial", o.FontSize, XFontStyleEx.Bold);
        var pages = o.Pages?.ToHashSet();

        int stamped = 0;
        for (int i = 0; i < doc.PageCount; i++)
        {
            if (pages is not null && !pages.Contains(i + 1)) continue;

            var page = doc.Pages[i];
            using var gfx = XGraphics.FromPdfPage(page, XGraphicsPdfPageOptions.Append);
            double w = page.Width.Point, h = page.Height.Point;

            gfx.TranslateTransform(w / 2, h / 2);
            gfx.RotateTransform(-o.Angle);
            gfx.DrawString(o.Text, font, brush, new XPoint(0, 0), XStringFormats.Center);
            stamped++;
        }

        doc.Save(outputPath);
        return stamped;
    }

    /// <summary>Stamps an image onto the selected pages at a fixed corner/center. Returns pages stamped.</summary>
    internal static int ImageStamp(
        PdfDocument doc, string imagePath, StampPosition position, double scale, IReadOnlyList<int>? onlyPages, string outputPath)
    {
        using var image = XImage.FromFile(imagePath);
        var pages = onlyPages?.ToHashSet();

        int stamped = 0;
        for (int i = 0; i < doc.PageCount; i++)
        {
            if (pages is not null && !pages.Contains(i + 1)) continue;

            var page = doc.Pages[i];
            using var gfx = XGraphics.FromPdfPage(page, XGraphicsPdfPageOptions.Append);
            double pw = page.Width.Point, ph = page.Height.Point;

            // Fit the image to `scale` of the page width, preserving aspect ratio.
            double targetW = pw * Math.Clamp(scale, 0.05, 1.0);
            double targetH = targetW * image.PixelHeight / image.PixelWidth;
            const double margin = 24;
            double x = position switch
            {
                StampPosition.TopLeft or StampPosition.BottomLeft => margin,
                StampPosition.TopRight or StampPosition.BottomRight => pw - targetW - margin,
                _ => (pw - targetW) / 2,
            };
            double y = position switch
            {
                StampPosition.TopLeft or StampPosition.TopRight => margin,
                StampPosition.BottomLeft or StampPosition.BottomRight => ph - targetH - margin,
                _ => (ph - targetH) / 2,
            };

            gfx.DrawImage(image, x, y, targetW, targetH);
            stamped++;
        }

        doc.Save(outputPath);
        return stamped;
    }

    /// <summary>
    /// Produces an N-up (2 or 4 source pages per A4 sheet) document from a source
    /// file. Returns the number of sheets written.
    /// </summary>
    public static int NUp(string sourcePath, int per, bool landscape, string outputPath)
    {
        per = per == 4 ? 4 : 2;
        (int cols, int rows) = per == 4 ? (2, 2) : landscape ? (2, 1) : (1, 2);

        using var form = XPdfForm.FromFile(sourcePath);
        int total = form.PageCount;

        using var outDoc = new PdfDocument();
        const double margin = 18; // points

        int sheets = 0;
        for (int start = 0; start < total; start += per)
        {
            var page = outDoc.AddPage();
            page.Size = PdfSharp.PageSize.A4;
            page.Orientation = landscape
                ? PdfSharp.PageOrientation.Landscape
                : PdfSharp.PageOrientation.Portrait;

            using var gfx = XGraphics.FromPdfPage(page);
            double pw = page.Width.Point, ph = page.Height.Point;
            double cellW = (pw - margin * (cols + 1)) / cols;
            double cellH = (ph - margin * (rows + 1)) / rows;

            for (int k = 0; k < per && start + k < total; k++)
            {
                form.PageNumber = start + k + 1;
                int cx = k % cols, cy = k / cols;
                double cellX = margin + cx * (cellW + margin);
                double cellY = margin + cy * (cellH + margin);

                // Fit the source page into the cell, preserving aspect ratio.
                double aspect = form.PointWidth / form.PointHeight;
                double drawW = cellW, drawH = cellW / aspect;
                if (drawH > cellH) { drawH = cellH; drawW = cellH * aspect; }
                double offX = cellX + (cellW - drawW) / 2;
                double offY = cellY + (cellH - drawH) / 2;

                gfx.DrawImage(form, offX, offY, drawW, drawH);
            }
            sheets++;
        }

        outDoc.Save(outputPath);
        return sheets;
    }

    private static XColor ResolveColor(string name)
    {
        name = name.Trim();
        if (name.StartsWith('#'))
        {
            var hex = name[1..];
            if (hex.Length == 6 &&
                int.TryParse(hex[..2], System.Globalization.NumberStyles.HexNumber, null, out int r) &&
                int.TryParse(hex[2..4], System.Globalization.NumberStyles.HexNumber, null, out int g) &&
                int.TryParse(hex[4..], System.Globalization.NumberStyles.HexNumber, null, out int b))
                return XColor.FromArgb(r, g, b);
        }

        return name.ToLowerInvariant() switch
        {
            "red" => XColors.Red,
            "blue" => XColors.Blue,
            "green" => XColors.Green,
            "black" => XColors.Black,
            "gray" or "grey" => XColors.Gray,
            "orange" => XColors.Orange,
            "purple" => XColors.Purple,
            "yellow" => XColors.Gold,
            _ => XColors.Red,
        };
    }
}
