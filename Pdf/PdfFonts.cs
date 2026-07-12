using PdfSharp.Fonts;

namespace PdfStudio.Pdf;

/// <summary>
/// Font resolution for PdfSharp, configured once for the whole process.
///
/// <para>PdfSharp has no fonts of its own: any <c>XFont</c> — drawing a watermark, rendering a
/// signature block, or merely <i>reading</i> an AcroForm, whose field constructors build an
/// <c>XFont</c> from the field's <c>/DA</c> — throws unless a resolver is registered. That makes
/// this a process-wide concern, not something each service can own: a document that is both signed
/// and fillable is opened by code paths (<c>verify</c>, <c>info</c>) that never touch the signing
/// or form services at all.</para>
///
/// <para><see cref="PdfFontResolver"/> — not PdfSharp's own <c>UseWindowsFontsUnderWindows</c> —
/// is what's registered here, and on every OS, not just Windows: that switch only ever wired up
/// GDI's font store, which is a no-op off Windows and leaves Linux/macOS with no resolver at all,
/// so any <c>XFont</c> there throws. The custom resolver covers all three platforms the app
/// ships for (see its own doc comment for how).</para>
/// </summary>
public static class PdfFonts
{
    private static bool _configured;

    /// <summary>Lets <c>XFont</c> resolve real font bytes on this machine — installed fonts where
    /// found, one of the app's own bundled faces otherwise — on Windows, Linux and macOS alike.
    /// Idempotent.</summary>
    public static void UseInstalledFonts()
    {
        if (_configured) return;
        _configured = true;

        GlobalFontSettings.FontResolver = new PdfFontResolver();
    }
}
