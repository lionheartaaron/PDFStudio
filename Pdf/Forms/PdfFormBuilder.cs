using System.Globalization;
using System.Text;
using PdfSharp.Drawing;
using PdfSharp.Pdf;

namespace PdfStudio.Pdf.Forms;

/// <summary>A field to add to a document. <see cref="Rect"/> is in PDF points, origin bottom-left.</summary>
public sealed record NewField(
    FormFieldKind Kind,
    string Name,
    int PageIndex,
    XRect Rect,
    string? Value = null,
    IReadOnlyList<string>? Options = null,
    bool Required = false,
    bool ReadOnly = false,
    bool Multiline = false,
    double FontSize = PdfFieldAppearance.StandardFontSize);

/// <summary>
/// Creates AcroForm fields from scratch.
///
/// PdfSharp can read and fill forms but cannot build them — every concrete field constructor
/// (<c>PdfTextField</c> and friends) is <c>internal</c>, as is the field-collection factory. So
/// we write the PDF dictionaries directly: one merged field/widget dictionary per field,
/// registered in both the page's <c>/Annots</c> and the form's <c>/Fields</c>.
///
/// Verified by round-tripping through PdfSharp's own AcroForm parser (the fields come back as
/// PdfTextField / PdfCheckBoxField / PdfComboBoxField / PdfSignatureField) and by rendering them
/// with PDFium, which draws them as a real interactive form.
/// </summary>
public static class PdfFormBuilder
{
    // AcroForm field flags (PDF 32000-1, table 226/228/230).
    private const int FfReadOnly = 1 << 0;
    private const int FfRequired = 1 << 1;
    private const int FfMultiline = 1 << 12;   // 4096
    private const int FfRadio = 1 << 15;   // 32768
    private const int FfCombo = 1 << 17;   // 131072

    private const int AnnotFlagPrint = 4;

    /// <summary>Adds the fields to the document. Returns the number added.</summary>
    public static int AddFields(PdfDocument doc, IEnumerable<NewField> fields)
    {
        var list = fields.ToList();
        if (list.Count == 0) return 0;

        var existing = new HashSet<string>(
            PdfFormService.List(doc).Select(f => f.Name), StringComparer.Ordinal);

        var acro = EnsureAcroForm(doc);
        var formFields = acro.Elements.GetArray("/Fields")!;

        foreach (var f in list)
        {
            if (string.IsNullOrWhiteSpace(f.Name))
                throw new InvalidOperationException("Every form field needs a name.");
            if (!existing.Add(f.Name))
                throw new InvalidOperationException($"There is already a field named '{f.Name}'.");
            if (f.PageIndex < 0 || f.PageIndex >= doc.PageCount)
                throw new InvalidOperationException(
                    $"Field '{f.Name}' is on page {f.PageIndex + 1}, but the document has {doc.PageCount} page(s).");
            if (f.Rect.Width <= 0 || f.Rect.Height <= 0)
                throw new InvalidOperationException($"Field '{f.Name}' has an empty rectangle.");

            var page = doc.Pages[f.PageIndex];
            var widget = BuildField(doc, f);

            doc.Internals.AddObject(widget);

            var annots = page.Elements.GetArray("/Annots");
            if (annots is null)
            {
                annots = new PdfArray(doc);
                page.Elements.SetValue("/Annots", annots);
            }
            annots.Elements.Add(widget.Reference!);
            formFields.Elements.Add(widget.Reference!);
        }

        doc.SetRequiredVersion(16);   // PDF 1.6 — comfortably covers AcroForm features
        return list.Count;
    }

    private static PdfDictionary BuildField(PdfDocument doc, NewField f)
    {
        var d = new PdfDictionary(doc);

        d.Elements.SetName("/Type", "/Annot");
        d.Elements.SetName("/Subtype", "/Widget");
        d.Elements.SetString("/T", f.Name);
        d.Elements.SetInteger("/F", AnnotFlagPrint);
        d.Elements.SetValue("/Rect", RectArray(doc, f.Rect));

        int flags = 0;
        if (f.ReadOnly) flags |= FfReadOnly;
        if (f.Required) flags |= FfRequired;

        // Appearance: a light background with a hairline border, matching the app's look.
        var mk = new PdfDictionary(doc);
        mk.Elements.SetValue("/BC", Numbers(doc, 0.45, 0.45, 0.45));
        mk.Elements.SetValue("/BG", Numbers(doc, 0.97, 0.97, 1.00));
        d.Elements.SetValue("/MK", mk);

        switch (f.Kind)
        {
            case FormFieldKind.Text:
                d.Elements.SetName("/FT", "/Tx");
                d.Elements.SetString("/DA", $"/Helv {f.FontSize:0.##} Tf 0 g");
                d.Elements.SetString("/V", f.Value ?? "");
                if (f.Multiline) flags |= FfMultiline;
                if (!string.IsNullOrEmpty(f.Value))
                {
                    var textAp = new PdfDictionary(doc);
                    textAp.Elements.SetReference("/N",
                        PdfFieldAppearance.BuildText(doc, f.Rect, f.Value, f.FontSize, f.Multiline));
                    d.Elements.SetValue("/AP", textAp);
                }
                break;

            case FormFieldKind.CheckBox:
                d.Elements.SetName("/FT", "/Btn");
                d.Elements.SetString("/DA", "/ZaDb 0 Tf 0 g");
                // Checkboxes need explicit appearance states — /NeedAppearances is not reliably
                // honoured for buttons, so a viewer with no /AP would show nothing at all.
                bool on = f.Value is not null && IsTruthy(f.Value);
                d.Elements.SetName("/V", on ? "/Yes" : "/Off");
                d.Elements.SetName("/AS", on ? "/Yes" : "/Off");
                d.Elements.SetValue("/AP", CheckBoxAppearance(doc, f.Rect));
                break;

            case FormFieldKind.ComboBox:
            case FormFieldKind.ListBox:
                {
                    d.Elements.SetName("/FT", "/Ch");
                    d.Elements.SetString("/DA", $"/Helv {f.FontSize:0.##} Tf 0 g");
                    if (f.Kind == FormFieldKind.ComboBox) flags |= FfCombo;

                    var options = f.Options ?? [];
                    if (options.Count == 0)
                        throw new InvalidOperationException($"'{f.Name}' is a choice field but has no options.");

                    var opt = new PdfArray(doc);
                    foreach (var o in options) opt.Elements.Add(new PdfString(o));
                    d.Elements.SetValue("/Opt", opt);

                    var selected = f.Value is not null && options.Contains(f.Value) ? f.Value : options[0];
                    d.Elements.SetString("/V", selected);

                    var choiceAp = new PdfDictionary(doc);
                    choiceAp.Elements.SetReference("/N",
                        PdfFieldAppearance.BuildText(doc, f.Rect, selected, f.FontSize, multiline: false));
                    d.Elements.SetValue("/AP", choiceAp);
                    break;
                }

            case FormFieldKind.RadioGroup:
                {
                    // A radio group is a parent field whose /Kids are the individual buttons,
                    // each with its own on-state name. They are laid out across the rect.
                    d.Elements.SetName("/FT", "/Btn");
                    d.Elements.SetString("/DA", "/ZaDb 0 Tf 0 g");
                    flags |= FfRadio;

                    var options = f.Options ?? [];
                    if (options.Count < 2)
                        throw new InvalidOperationException($"Radio group '{f.Name}' needs at least two options.");

                    d.Elements.Remove("/Rect");   // the parent is not itself a widget
                    d.Elements.Remove("/Subtype");
                    d.Elements.Remove("/Type");
                    d.Elements.Remove("/MK");
                    d.Elements.SetName("/V", $"/{Sanitize(options[0])}");

                    var kids = new PdfArray(doc);
                    double size = Math.Min(f.Rect.Height, f.Rect.Width / options.Count);
                    for (int i = 0; i < options.Count; i++)
                    {
                        string on2 = Sanitize(options[i]);
                        var kid = new PdfDictionary(doc);
                        kid.Elements.SetName("/Type", "/Annot");
                        kid.Elements.SetName("/Subtype", "/Widget");
                        kid.Elements.SetInteger("/F", AnnotFlagPrint);

                        var box = new XRect(
                            f.Rect.X + i * (f.Rect.Width / options.Count), f.Rect.Y, size, size);
                        kid.Elements.SetValue("/Rect", RectArray(doc, box));
                        kid.Elements.SetName("/AS", i == 0 ? $"/{on2}" : "/Off");
                        kid.Elements.SetValue("/AP", RadioAppearance(doc, box, on2));
                        kid.Elements.SetReference("/Parent", d);

                        doc.Internals.AddObject(kid);
                        kids.Elements.Add(kid.Reference!);

                        // The kid widgets live on the page, not the parent.
                        var page = doc.Pages[f.PageIndex];
                        var annots = page.Elements.GetArray("/Annots");
                        if (annots is null)
                        {
                            annots = new PdfArray(doc);
                            page.Elements.SetValue("/Annots", annots);
                        }
                        annots.Elements.Add(kid.Reference!);
                    }
                    d.Elements.SetValue("/Kids", kids);
                    break;
                }

            case FormFieldKind.Signature:
                d.Elements.SetName("/FT", "/Sig");
                d.Elements.Remove("/MK");
                break;

            default:
                throw new InvalidOperationException($"Cannot create a field of kind '{f.Kind}'.");
        }

        if (flags != 0) d.Elements.SetInteger("/Ff", flags);
        return d;
    }

    /// <summary>
    /// Ensures the catalog has an /AcroForm with the default resources every field's /DA
    /// refers to (the standard-14 Helvetica and ZapfDingbats — no font embedding needed).
    /// </summary>
    private static PdfDictionary EnsureAcroForm(PdfDocument doc)
    {
        var catalog = doc.Internals.Catalog;
        var acro = catalog.Elements.GetDictionary("/AcroForm");
        if (acro is null)
        {
            acro = new PdfDictionary(doc);
            doc.Internals.AddObject(acro);
            catalog.Elements.SetReference("/AcroForm", acro);
        }

        if (acro.Elements.GetArray("/Fields") is null)
            acro.Elements.SetValue("/Fields", new PdfArray(doc));

        // Explicitly false, not just left unset: every field we create gets a real /AP built by
        // hand (see the cases below, and PdfFieldAppearance), which is what makes it render in
        // PDFStudio's own PDFium-based preview and in every non-Acrobat viewer. Acrobat honours
        // /NeedAppearances by throwing every existing /AP away and regenerating its own — which
        // does not wrap multiline text the way ours does, and (worse) does not know how to draw a
        // signature field's appearance at all, so a captured signature image would vanish the
        // moment it was opened in Acrobat. Setting it false (rather than leaving whatever a
        // source PDF already had) means every viewer, Acrobat included, just shows what we built.
        acro.Elements.SetBoolean("/NeedAppearances", false);
        acro.Elements.SetString("/DA", "/Helv 0 Tf 0 g");

        var dr = new PdfDictionary(doc);
        var fonts = new PdfDictionary(doc);
        fonts.Elements.SetReference("/Helv", StandardFont(doc, "/Helvetica", "/WinAnsiEncoding"));
        fonts.Elements.SetReference("/ZaDb", StandardFont(doc, "/ZapfDingbats", null));
        dr.Elements.SetValue("/Font", fonts);
        acro.Elements.SetValue("/DR", dr);

        return acro;
    }

    private static PdfDictionary StandardFont(PdfDocument doc, string baseFont, string? encoding)
    {
        var f = new PdfDictionary(doc);
        f.Elements.SetName("/Type", "/Font");
        f.Elements.SetName("/Subtype", "/Type1");
        f.Elements.SetName("/BaseFont", baseFont);
        if (encoding is not null) f.Elements.SetName("/Encoding", encoding);
        doc.Internals.AddObject(f);
        return f;
    }

    /// <summary>/AP with an /N dictionary of on/off appearance streams for a checkbox.</summary>
    private static PdfDictionary CheckBoxAppearance(PdfDocument doc, XRect rect)
    {
        double w = rect.Width, h = rect.Height;

        var n = new PdfDictionary(doc);
        n.Elements.SetReference("/Yes", FormXObject(doc, w, h, BoxContent(w, h, tick: true)));
        n.Elements.SetReference("/Off", FormXObject(doc, w, h, BoxContent(w, h, tick: false)));

        var ap = new PdfDictionary(doc);
        ap.Elements.SetValue("/N", n);
        return ap;
    }

    /// <summary>/AP for one radio button — a dot when on, empty when off.</summary>
    private static PdfDictionary RadioAppearance(PdfDocument doc, XRect rect, string onState)
    {
        double w = rect.Width, h = rect.Height;

        var n = new PdfDictionary(doc);
        n.Elements.SetReference($"/{onState}", FormXObject(doc, w, h, DotContent(w, h, dot: true)));
        n.Elements.SetReference("/Off", FormXObject(doc, w, h, DotContent(w, h, dot: false)));

        var ap = new PdfDictionary(doc);
        ap.Elements.SetValue("/N", n);
        return ap;
    }

    /// <summary>
    /// A checkbox's box and, when ticked, its check mark — drawn as plain vector paths rather than
    /// a ZapfDingbats glyph, and baked into <i>both</i> the Yes and Off streams rather than left to
    /// the widget's /MK. /MK is only ever consulted by a viewer that has to synthesize its own
    /// appearance; with a real /AP present (as here), every spec-compliant viewer draws only this,
    /// so a box left out of the stream itself is a box that never appears at all. A font glyph's
    /// metrics also vary enough between viewers that a ZapfDingbats tick routinely lands off
    /// centre; a hand-drawn path always lands exactly on the geometry it was told to.
    /// </summary>
    private static string BoxContent(double w, double h, bool tick)
    {
        double size = Math.Min(w, h);
        double bx = (w - size) / 2, by = (h - size) / 2;

        var c = new StringBuilder($"""
            q 0.97 0.97 1.0 rg 0.45 0.45 0.45 RG 1 w
            {F(bx + 0.5)} {F(by + 0.5)} {F(size - 1)} {F(size - 1)} re B

            """);

        if (tick)
        {
            double x1 = bx + size * 0.20, y1 = by + size * 0.50;
            double x2 = bx + size * 0.42, y2 = by + size * 0.24;
            double x3 = bx + size * 0.82, y3 = by + size * 0.74;
            c.Append($"""
                0.122 0.161 0.216 RG {F(size * 0.16)} w 1 J 1 j
                {F(x1)} {F(y1)} m {F(x2)} {F(y2)} l {F(x3)} {F(y3)} l S

                """);
        }

        return c.Append("Q\n").ToString();
    }

    /// <summary>A radio button's circle and, when chosen, its filled dot — vector paths for the
    /// same reason as <see cref="BoxContent"/>, baked into both the on and Off streams.</summary>
    private static string DotContent(double w, double h, bool dot)
    {
        double size = Math.Min(w, h);
        double cx = w / 2, cy = h / 2, r = (size - 1) / 2;

        var c = new StringBuilder("q 0.97 0.97 1.0 rg 0.45 0.45 0.45 RG 1 w\n");
        AppendCircle(c, cx, cy, r);
        c.Append("B\n");

        if (dot)
        {
            c.Append("0.122 0.161 0.216 rg\n");
            AppendCircle(c, cx, cy, r * 0.45);
            c.Append("f\n");
        }

        return c.Append("Q\n").ToString();
    }

    /// <summary>Appends a circle of radius <paramref name="r"/> centred at (cx, cy) to the current
    /// path, as four cubic Béziers — PDF content streams have no native circle operator.</summary>
    private static void AppendCircle(StringBuilder c, double cx, double cy, double r)
    {
        const double k = 0.5522847498;   // control-point offset for a Bézier circle approximation
        double o = r * k;
        c.Append(CultureInfo.InvariantCulture, $"""
            {F(cx + r)} {F(cy)} m
            {F(cx + r)} {F(cy + o)} {F(cx + o)} {F(cy + r)} {F(cx)} {F(cy + r)} c
            {F(cx - o)} {F(cy + r)} {F(cx - r)} {F(cy + o)} {F(cx - r)} {F(cy)} c
            {F(cx - r)} {F(cy - o)} {F(cx - o)} {F(cy - r)} {F(cx)} {F(cy - r)} c
            {F(cx + o)} {F(cy - r)} {F(cx + r)} {F(cy - o)} {F(cx + r)} {F(cy)} c

            """);
    }

    private static string F(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

    private static PdfDictionary FormXObject(PdfDocument doc, double w, double h, string content)
    {
        var s = new PdfDictionary(doc);
        s.Elements.SetName("/Type", "/XObject");
        s.Elements.SetName("/Subtype", "/Form");
        s.Elements.SetValue("/BBox", RectArray(doc, new XRect(0, 0, w, h)));
        s.CreateStream(System.Text.Encoding.ASCII.GetBytes(content));
        doc.Internals.AddObject(s);
        return s;
    }

    /// <summary>A /Rect (or /BBox) as an explicit 4-number array, in PDF user space.</summary>
    private static PdfArray RectArray(PdfDocument doc, XRect r)
    {
        var a = new PdfArray(doc);
        foreach (var v in new[] { r.X, r.Y, r.X + r.Width, r.Y + r.Height })
            a.Elements.Add(new PdfReal(v));
        return a;
    }

    private static PdfArray Numbers(PdfDocument doc, params double[] values)
    {
        var a = new PdfArray(doc);
        foreach (var v in values) a.Elements.Add(new PdfReal(v));
        return a;
    }

    /// <summary>PDF name tokens cannot contain spaces or delimiters.</summary>
    private static string Sanitize(string s)
    {
        var clean = new string(s.Where(char.IsLetterOrDigit).ToArray());
        return string.IsNullOrEmpty(clean) ? "Opt" : clean;
    }

    private static bool IsTruthy(string s) =>
        s.Trim().ToLowerInvariant() is "yes" or "y" or "true" or "1" or "on" or "checked" or "x";
}
