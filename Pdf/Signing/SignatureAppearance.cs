using PdfSharp.Drawing;
using PdfSharp.Pdf.Annotations;

namespace PdfStudio.Pdf.Signing;

/// <summary>
/// Draws the *visible* block of a digital signature: the handwritten (or typed) signature
/// image if one was captured, then the signer, date, reason and location.
///
/// This is only the appearance. The cryptographic signature is what actually protects the
/// document — the picture is a courtesy to the human reader.
/// </summary>
internal sealed class SignatureAppearance(
    string signerName,
    DateTime signedAt,
    string? reason,
    string? location,
    byte[]? signatureImage) : IAnnotationAppearanceHandler
{
    private static readonly XColor Ink = XColor.FromArgb(31, 41, 55);      // near-black
    private static readonly XColor Muted = XColor.FromArgb(107, 114, 128); // grey
    private static readonly XColor Accent = XColor.FromArgb(45, 106, 159); // the PDFStudio blue
    private static readonly XColor Wash = XColor.FromArgb(244, 248, 252);

    public void DrawAppearance(XGraphics gfx, XRect rect)
    {
        gfx.DrawRectangle(new XSolidBrush(Wash), rect);
        gfx.DrawRectangle(new XPen(Accent, 1.0), rect);

        const double pad = 5;
        double x = rect.X + pad;
        double w = rect.Width - pad * 2;

        // The signature image (or the name in its place) occupies the top ~55%.
        double imageH = rect.Height * 0.55;
        double y = rect.Y + pad;
        bool drewImage = false;

        if (signatureImage is { Length: > 0 })
        {
            try
            {
                using var stream = new MemoryStream(signatureImage);
                using var image = XImage.FromStream(stream);
                // Fit inside the band, preserving aspect ratio, left-aligned.
                double scale = Math.Min(w / image.PixelWidth, imageH / image.PixelHeight);
                double dw = image.PixelWidth * scale, dh = image.PixelHeight * scale;
                gfx.DrawImage(image, x, y + (imageH - dh) / 2, dw, dh);
                drewImage = true;
            }
            catch
            {
                // A bad image must never sink the signature — fall back to the typed name.
            }
        }

        if (!drewImage)
        {
            var nameFont = ScriptFont(Math.Max(11, imageH * 0.55));
            gfx.DrawString(signerName, nameFont, new XSolidBrush(Ink),
                new XRect(x, y, w, imageH), XStringFormats.CenterLeft);
        }

        // Detail lines beneath.
        double ty = rect.Y + imageH + pad * 0.5;
        double lineH = Math.Max(6.5, (rect.Height - imageH - pad * 2) / 3.2);
        var small = new XFont("Arial", Math.Clamp(lineH * 0.78, 5.5, 8.0));

        void Line(string text)
        {
            if (ty + lineH > rect.Y + rect.Height || string.IsNullOrWhiteSpace(text)) return;
            gfx.DrawString(text, small, new XSolidBrush(Muted),
                new XRect(x, ty, w, lineH), XStringFormats.CenterLeft);
            ty += lineH;
        }

        Line($"Digitally signed by {signerName}");
        Line($"Date: {signedAt:yyyy-MM-dd HH:mm} {TimeZoneInfo.Local.StandardName}");
        if (!string.IsNullOrWhiteSpace(reason)) Line($"Reason: {reason}");
        if (!string.IsNullOrWhiteSpace(location)) Line($"Location: {location}");
    }

    /// <summary>
    /// A handwriting-ish face for the typed name, falling back to italic Arial.
    /// XFont throws on a family the machine doesn't have, so every candidate is tried in turn —
    /// a missing font must never be the reason a signature fails.
    /// </summary>
    private static XFont ScriptFont(double size)
    {
        string[] candidates = ["Segoe Script", "Brush Script MT", "Lucida Handwriting", "Gabriola"];
        foreach (var family in candidates)
        {
            try { return new XFont(family, size, XFontStyleEx.Regular); }
            catch { /* not installed — try the next */ }
        }
        return new XFont("Arial", size, XFontStyleEx.BoldItalic);
    }
}
