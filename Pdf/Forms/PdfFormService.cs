using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;
using PdfSharp.Pdf.AcroForms;
using PdfSharp.Pdf.Advanced;

namespace PdfStudio.Pdf.Forms;

/// <summary>The kind of an AcroForm field.</summary>
public enum FormFieldKind { Text, CheckBox, RadioGroup, ComboBox, ListBox, PushButton, Signature, Unknown }

/// <summary>One fillable field in a PDF form.</summary>
public sealed record FormField(
    string Name,
    FormFieldKind Kind,
    string? Value,
    bool ReadOnly,
    bool Required,
    IReadOnlyList<string> Options,
    int PageIndex,
    XRect? Rect,
    bool Multiline = false);

/// <summary>
/// Reads, fills and flattens AcroForm fields.
///
/// Two PdfSharp quirks drive the design here, both confirmed by experiment:
///   • <c>PdfDocument.AcroForm</c> <b>throws</b> when the document has no form rather than
///     returning null — so every read path must check the catalog first.
///   • <c>PdfDocument.Flatten()</c> is a <b>no-op</b>: it leaves the fields and widgets in
///     place. So <see cref="Flatten"/> burns the values into the page content itself.
/// </summary>
public static class PdfFormService
{
    // Reading a form builds an XFont per field, so a resolver must exist first.
    static PdfFormService() => PdfFonts.UseInstalledFonts();

    /// <summary>The document's AcroForm, or null when it has no form. Never throws.</summary>
    public static PdfAcroForm? AcroFormOf(PdfDocument doc) =>
        doc.Internals.Catalog.Elements.ContainsKey("/AcroForm") ? doc.AcroForm : null;

    /// <summary>True when the document has at least one form field.</summary>
    public static bool HasForm(PdfDocument doc) => (AcroFormOf(doc)?.Fields.Count ?? 0) > 0;

    /// <summary>Lists every field in the document. Empty when there is no form.</summary>
    public static IReadOnlyList<FormField> List(PdfDocument doc)
    {
        var acro = AcroFormOf(doc);
        if (acro is null) return [];

        var pageOf = BuildWidgetPageMap(doc);
        var fields = new List<FormField>();

        foreach (var name in acro.Fields.Names)
        {
            var f = acro.Fields[name];
            if (f is null) continue;
            fields.Add(Describe(name, f, pageOf));
        }
        return fields;
    }

    private static FormField Describe(
        string name, PdfAcroField field, Dictionary<PdfObjectID, int> pageOf)
    {
        var kind = KindOf(field);
        var flags = field.Flags;

        // A field's widget may be the field dictionary itself (the common "merged" form) or
        // sit in /Kids. Take the first widget we can find for position purposes.
        var widget = FirstWidget(field);

        int pageIndex = 0;
        if (widget is not null && widget.Reference is { } r && pageOf.TryGetValue(r.ObjectID, out int pi))
            pageIndex = pi;

        return new FormField(
            Name: name,
            Kind: kind,
            Value: ValueOf(field, kind),
            ReadOnly: (flags & PdfAcroFieldFlags.ReadOnly) != 0,
            Required: (flags & PdfAcroFieldFlags.Required) != 0,
            Options: OptionsOf(field),
            PageIndex: pageIndex,
            Rect: RectOf(widget),
            Multiline: kind == FormFieldKind.Text && widget is not null && (IntOf(widget, "/Ff") & 0x1000) != 0);
    }

    internal static FormFieldKind KindOf(PdfAcroField field) => field switch
    {
        PdfTextField => FormFieldKind.Text,
        PdfCheckBoxField => FormFieldKind.CheckBox,
        PdfRadioButtonField => FormFieldKind.RadioGroup,
        PdfComboBoxField => FormFieldKind.ComboBox,
        PdfListBoxField => FormFieldKind.ListBox,
        PdfPushButtonField => FormFieldKind.PushButton,
        PdfSignatureField => FormFieldKind.Signature,
        _ => FormFieldKind.Unknown,
    };

    private static string? ValueOf(PdfAcroField field, FormFieldKind kind)
    {
        switch (kind)
        {
            case FormFieldKind.Signature:
                return field.Elements.ContainsKey("/V") ? "(signed)" : null;

            case FormFieldKind.CheckBox when field is PdfCheckBoxField cb:
                return cb.Checked ? "Yes" : "Off";

            default:
                var text = TextAt(field, "/V");
                return string.IsNullOrEmpty(text) ? null : text;
        }
    }

    private static PdfItem? Deref(PdfItem? item) => item is PdfReference r ? r.Value : item;

    private static IReadOnlyList<string> OptionsOf(PdfAcroField field)
    {
        var opt = field.Elements.GetArray("/Opt");
        if (opt is null)
        {
            // A radio group written by another tool may carry no /Opt — its options are then
            // the buttons' own "on" state names.
            if (field is PdfRadioButtonField && field.Elements.GetArray("/Kids") is { } kids)
            {
                var states = new List<string>(kids.Elements.Count);
                for (int i = 0; i < kids.Elements.Count; i++)
                    if (OnStateOf(kids.Elements.GetDictionary(i)) is { } on) states.Add(on);
                return states;
            }
            return [];
        }

        var list = new List<string>(opt.Elements.Count);
        for (int i = 0; i < opt.Elements.Count; i++)
        {
            // An /Opt entry is either a string, or a [export, display] pair.
            switch (opt.Elements[i])
            {
                case PdfString s: list.Add(s.Value); break;
                case PdfArray pair when pair.Elements.Count > 0:
                    list.Add(pair.Elements[pair.Elements.Count - 1] is PdfString d ? d.Value : pair.Elements[0].ToString() ?? "");
                    break;
            }
        }
        return list;
    }

    /// <summary>The field dictionary itself if it is a widget, else its first kid.</summary>
    private static PdfDictionary? FirstWidget(PdfAcroField field)
    {
        if (field.Elements.GetName("/Subtype") == "/Widget") return field;

        var kids = field.Elements.GetArray("/Kids");
        if (kids is null || kids.Elements.Count == 0) return null;
        return kids.Elements.GetDictionary(0);
    }

    private static XRect? RectOf(PdfDictionary? widget) => widget is null ? null : ReadRect(widget);

    /// <summary>
    /// A widget's /Rect in PDF user space (bottom-left origin), normalised.
    ///
    /// Must handle both representations: /Rect is a plain PdfArray as read from the file, but
    /// PdfSharp *rewrites it into a PdfRectangle object* the moment a field is materialised as a
    /// PdfTextField. After that, GetArray("/Rect") returns null — so reading only the array form
    /// silently skips every text field that has been touched.
    /// </summary>
    private static XRect? ReadRect(PdfDictionary widget)
    {
        if (!widget.Elements.ContainsKey("/Rect")) return null;

        double x1, y1, x2, y2;
        if (widget.Elements.GetArray("/Rect") is { } a && a.Elements.Count == 4)
        {
            x1 = a.Elements.GetReal(0); y1 = a.Elements.GetReal(1);
            x2 = a.Elements.GetReal(2); y2 = a.Elements.GetReal(3);
        }
        else
        {
            var r = widget.Elements.GetRectangle("/Rect");
            if (r.IsZero) return null;
            x1 = r.X1; y1 = r.Y1; x2 = r.X2; y2 = r.Y2;
        }

        return new XRect(Math.Min(x1, x2), Math.Min(y1, y2), Math.Abs(x2 - x1), Math.Abs(y2 - y1));
    }

    /// <summary>Maps each widget annotation's object ID to the page it sits on.</summary>
    private static Dictionary<PdfObjectID, int> BuildWidgetPageMap(PdfDocument doc)
    {
        var map = new Dictionary<PdfObjectID, int>();
        for (int i = 0; i < doc.PageCount; i++)
        {
            var annots = doc.Pages[i].Elements.GetArray("/Annots");
            if (annots is null) continue;

            for (int k = 0; k < annots.Elements.Count; k++)
                if (annots.Elements[k] is PdfReference r)
                    map[r.ObjectID] = i;
        }
        return map;
    }

    /// <summary>
    /// Sets field values by name (case-sensitive, as PDF field names are).
    /// Returns the number of fields actually changed. Unknown names are reported, not ignored.
    ///
    /// <para><paramref name="lockFilled"/> marks each field this call actually sets as read-only
    /// (the /Ff bit a viewer refuses to let anyone edit) once it's written. Off by default — the
    /// standalone "fill a form" tool and `form fill` are meant to stay editable so the same form
    /// can be filled again later. The guided signing walk turns this on: a field you filled in
    /// while signing should be as final as the signature is, and a field you skipped (someone
    /// else's) should stay open for them.</para>
    /// </summary>
    public static int Fill(
        PdfDocument doc, IReadOnlyDictionary<string, string> values, out IReadOnlyList<string> unknown,
        bool lockFilled = false)
    {
        var acro = AcroFormOf(doc)
            ?? throw new InvalidOperationException("This PDF has no form fields to fill.");

        var missing = new List<string>();
        int filled = 0;

        foreach (var (key, raw) in values)
        {
            var field = acro.Fields[key];
            if (field is null) { missing.Add(key); continue; }

            bool ok = true;
            switch (field)
            {
                case PdfTextField:
                    {
                        // NOT PdfSharp's `t.Text = raw` setter: it draws its own appearance with a
                        // hardcoded 10pt Courier New, ignoring the field's /DA entirely — the value
                        // ends up in /V correctly but renders in the wrong font/size everywhere.
                        // Set /V and build the appearance ourselves, honouring /DA and the field's
                        // own box, so the value is both correct and visible (our own PDFium-based
                        // preview never regenerates appearances from /NeedAppearances, and neither
                        // do most non-Acrobat viewers).
                        field.Elements.SetString("/V", raw);

                        var widget = FirstWidget(field);
                        if (widget is not null && ReadRect(widget) is { } r && r.Width > 1 && r.Height > 1)
                        {
                            bool multiline = (IntOf(widget, "/Ff") & 0x1000) != 0;
                            double fontSize = FontSizeFromDa(widget);
                            var ap = new PdfDictionary(doc);
                            ap.Elements.SetReference("/N", PdfFieldAppearance.BuildText(doc, r, raw, fontSize, multiline));
                            field.Elements.SetValue("/AP", ap);
                        }
                        filled++;
                        break;
                    }

                case PdfCheckBoxField cb:
                    cb.Checked = IsTruthy(raw);
                    filled++;
                    break;

                case PdfComboBoxField or PdfListBoxField:
                    {
                        var options = OptionsOf(field);
                        int idx = IndexOfOption(options, raw);
                        if (idx < 0)
                            throw new InvalidOperationException(
                                $"'{raw}' is not an option for '{key}'. Choose one of: {string.Join(", ", options)}");

                        // NOT PdfSharp's SelectedIndex setter: it writes the option's raw PDF
                        // representation, so /V ends up as the literal "(Premium)" — parentheses
                        // and all — which is then what every viewer displays. Set /V ourselves.
                        field.Elements.SetString("/V", options[idx]);

                        // Build a real appearance rather than relying on /NeedAppearances — our own
                        // preview (and most non-Acrobat viewers) never regenerate one, so the field
                        // would render blank despite /V being correct.
                        var widget = FirstWidget(field);
                        if (widget is not null && ReadRect(widget) is { } r && r.Width > 1 && r.Height > 1)
                        {
                            double fontSize = FontSizeFromDa(widget);
                            var ap = new PdfDictionary(doc);
                            ap.Elements.SetReference("/N", PdfFieldAppearance.BuildText(doc, r, options[idx], fontSize, multiline: false));
                            field.Elements.SetValue("/AP", ap);
                        }
                        else
                        {
                            field.Elements.Remove("/AP");
                        }

                        if (field is PdfListBoxField)
                        {
                            var sel = new PdfArray(doc);
                            sel.Elements.Add(new PdfInteger(idx));
                            field.Elements.SetValue("/I", sel);
                        }
                        filled++;
                        break;
                    }

                case PdfRadioButtonField:
                    {
                        var options = OptionsOf(field);
                        int idx = IndexOfOption(options, raw);
                        if (idx < 0)
                            throw new InvalidOperationException(
                                $"'{raw}' is not an option for the radio group '{key}'. " +
                                $"Choose one of: {string.Join(", ", options)}");

                        SelectRadio(field, idx);
                        filled++;
                        break;
                    }

                case PdfSignatureField:
                    throw new InvalidOperationException(
                        $"'{key}' is a signature field — use `pdfstudio sign` rather than `form fill`.");

                default:
                    missing.Add(key);
                    ok = false;
                    break;
            }

            if (ok && lockFilled)
                field.Elements.SetInteger("/Ff", field.Elements.GetInteger("/Ff") | 1);
        }

        // Explicitly false, not just left alone — every case above already built a real /AP from
        // the new value (see the comment in PdfFormBuilder.EnsureAcroForm for why: Acrobat
        // honouring /NeedAppearances would throw those appearances away and regenerate its own,
        // undoing exactly what this method just did).
        acro.Elements.SetBoolean("/NeedAppearances", false);

        unknown = missing;
        return filled;
    }

    private static int IndexOfOption(IReadOnlyList<string> options, string value)
    {
        for (int i = 0; i < options.Count; i++)
            if (string.Equals(options[i], value, StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }

    /// <summary>
    /// Selects the n-th button of a radio group: the parent's /V and the chosen kid's /AS are set
    /// to that kid's "on" state name; every other kid goes to /Off.
    /// </summary>
    private static void SelectRadio(PdfAcroField field, int index)
    {
        var kids = field.Elements.GetArray("/Kids");
        if (kids is null || kids.Elements.Count == 0)
            throw new InvalidOperationException($"Radio group '{field.Name}' has no buttons.");
        if (index < 0 || index >= kids.Elements.Count)
            throw new InvalidOperationException($"Radio group '{field.Name}' has no option {index + 1}.");

        string chosen = OnStateOf(kids.Elements.GetDictionary(index)) ?? "Off";

        for (int i = 0; i < kids.Elements.Count; i++)
        {
            var kid = kids.Elements.GetDictionary(i);
            kid?.Elements.SetName("/AS", i == index ? $"/{chosen}" : "/Off");
        }
        field.Elements.SetName("/V", $"/{chosen}");
    }

    /// <summary>A radio button's "on" state — the /AP /N key that isn't /Off.</summary>
    private static string? OnStateOf(PdfDictionary? kid)
    {
        var n = kid?.Elements.GetDictionary("/AP")?.Elements.GetDictionary("/N");
        if (n is null) return null;

        foreach (var key in n.Elements.Keys)
            if (key != "/Off") return key.TrimStart('/');
        return null;
    }

    private static bool IsTruthy(string s) =>
        s.Trim().ToLowerInvariant() is "yes" or "y" or "true" or "1" or "on" or "checked" or "x";

    /// <summary>
    /// Burns the current field values into the page content and removes the form, producing a
    /// flat, non-editable PDF that renders identically in every viewer.
    ///
    /// PdfSharp's own <c>Flatten()</c> does not do this (verified: it leaves the widgets in
    /// place), so we draw the values ourselves and then strip the widgets.
    /// Returns the number of widgets flattened.
    /// </summary>
    public static int Flatten(PdfDocument doc)
    {
        if (AcroFormOf(doc) is null) return 0;

        int flattened = 0;

        for (int p = 0; p < doc.PageCount; p++)
        {
            var page = doc.Pages[p];
            var annots = page.Elements.GetArray("/Annots");
            if (annots is null || annots.Elements.Count == 0) continue;

            using var gfx = XGraphics.FromPdfPage(page, XGraphicsPdfPageOptions.Append);
            double pageHeight = page.Height.Point;
            var survivors = new PdfArray(doc);

            for (int i = 0; i < annots.Elements.Count; i++)
            {
                var widget = annots.Elements.GetDictionary(i);
                if (widget is null || widget.Elements.GetName("/Subtype") != "/Widget")
                {
                    // Not a form widget (a link, say) — leave it alone.
                    survivors.Elements.Add(annots.Elements[i]);
                    continue;
                }

                if (Draw(gfx, widget, pageHeight)) flattened++;
            }

            if (survivors.Elements.Count > 0) page.Elements.SetValue("/Annots", survivors);
            else page.Elements.Remove("/Annots");
        }

        doc.Internals.Catalog.Elements.Remove("/AcroForm");
        return flattened;
    }

    /// <summary>Draws one widget's value as page content. Returns false if there was nothing to draw.</summary>
    private static bool Draw(XGraphics gfx, PdfDictionary widget, double pageHeight)
    {
        var pdfRect = ReadRect(widget);
        if (pdfRect is not { } rect) return false;

        // PDF user space is bottom-left origin; XGraphics is top-left. Flip Y.
        var box = new XRect(rect.X, pageHeight - (rect.Y + rect.Height), rect.Width, rect.Height);
        if (box.Width <= 0 || box.Height <= 0) return false;

        // /FT may be inherited from a parent field.
        string ft = Inherited(widget, "/FT");

        switch (ft)
        {
            case "/Btn":
                {
                    string on = Inherited(widget, "/V");
                    bool isChecked = on is not ("" or "/Off");
                    gfx.DrawRectangle(new XPen(XColors.Black, 0.75), box);
                    if (isChecked)
                        gfx.DrawLines(new XPen(XColors.Black, 1.6),
                        [
                            new XPoint(box.X + box.Width * 0.22, box.Y + box.Height * 0.52),
                            new XPoint(box.X + box.Width * 0.43, box.Y + box.Height * 0.76),
                            new XPoint(box.X + box.Width * 0.80, box.Y + box.Height * 0.24),
                        ]);
                    return true;
                }

            case "/Tx" or "/Ch":
                {
                    string text = ValueString(widget);
                    if (string.IsNullOrEmpty(text)) return false;

                    bool multiline = (IntOf(widget, "/Ff") & 4096) != 0 || box.Height > 30;
                    double size = FontSizeFromDa(widget);
                    var font = new XFont("Arial", size);
                    var inner = new XRect(box.X + 2, box.Y + 1, Math.Max(1, box.Width - 4), Math.Max(1, box.Height - 2));

                    if (multiline) DrawWrapped(gfx, text, font, inner);
                    else gfx.DrawString(text, font, XBrushes.Black, inner, XStringFormats.CenterLeft);
                    return true;
                }

            default:
                // Signature fields and push buttons have nothing meaningful to burn in.
                return false;
        }
    }

    /// <summary>Naive greedy word wrap — enough for a flattened multi-line text field.</summary>
    private static void DrawWrapped(XGraphics gfx, string text, XFont font, XRect box)
    {
        double lineHeight = font.GetHeight();
        double y = box.Y;
        var line = new System.Text.StringBuilder();

        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var probe = line.Length == 0 ? word : $"{line} {word}";
            if (gfx.MeasureString(probe, font).Width > box.Width && line.Length > 0)
            {
                if (y + lineHeight > box.Y + box.Height) return;   // out of room
                gfx.DrawString(line.ToString(), font, XBrushes.Black,
                    new XRect(box.X, y, box.Width, lineHeight), XStringFormats.TopLeft);
                y += lineHeight;
                line.Clear().Append(word);
            }
            else
            {
                line.Clear().Append(probe);
            }
        }

        if (line.Length > 0 && y + lineHeight <= box.Y + box.Height)
            gfx.DrawString(line.ToString(), font, XBrushes.Black,
                new XRect(box.X, y, box.Width, lineHeight), XStringFormats.TopLeft);
    }

    private static string ValueString(PdfDictionary widget) => TextAt(widget, "/V");

    /// <summary>Reads an inherited key as text, walking up /Parent. Names keep their leading slash.</summary>
    private static string Inherited(PdfDictionary d, string key)
    {
        var owner = OwnerOf(d, key);
        if (owner is null) return "";
        if (Deref(owner.Elements.GetValue(key)) is PdfName n) return n.Value;   // e.g. "/Tx"
        return owner.Elements.GetString(key);
    }

    private static int IntOf(PdfDictionary d, string key) =>
        OwnerOf(d, key) is { } owner ? owner.Elements.GetInteger(key) : 0;

    /// <summary>
    /// Reads a possibly-inherited value as display text.
    ///
    /// Deliberately defers to PdfSharp's <c>Elements.GetString</c> rather than pattern-matching
    /// the item: a filled text field's /V is an *indirect reference*, not a direct PdfString, and
    /// GetString resolves that (a naive `is PdfString` check reads every filled field as empty).
    /// Names are handled separately since GetString would not unwrap them.
    /// </summary>
    private static string TextAt(PdfDictionary d, string key)
    {
        var owner = OwnerOf(d, key);
        if (owner is null) return "";

        var raw = Deref(owner.Elements.GetValue(key));
        if (raw is PdfName n) return n.Value.TrimStart('/');
        if (raw is PdfArray a && a.Elements.Count > 0)
            return Deref(a.Elements[0]) is PdfString first ? first.Value : "";

        try { return owner.Elements.GetString(key); }
        catch { return ""; }
    }

    /// <summary>The dictionary that actually carries <paramref name="key"/>, walking up /Parent.</summary>
    private static PdfDictionary? OwnerOf(PdfDictionary d, string key)
    {
        var cur = d;
        for (int guard = 0; cur is not null && guard < 16; guard++)
        {
            if (cur.Elements.ContainsKey(key)) return cur;
            cur = cur.Elements.GetDictionary("/Parent");
        }
        return null;
    }

    /// <summary>Reads the font size out of a /DA string like "/Helv 10 Tf 0 g". 0 (auto, or /DA
    /// missing/unparsable) → <see cref="PdfFieldAppearance.StandardFontSize"/>, the same fixed
    /// size every auto-sized field gets, regardless of that field's own box height — see the note
    /// on <see cref="PdfFieldAppearance.StandardFontSize"/> for why it's deliberately not
    /// box-height-dependent.</summary>
    private static double FontSizeFromDa(PdfDictionary widget)
    {
        var da = TextAt(widget, "/DA");
        if (string.IsNullOrEmpty(da)) return PdfFieldAppearance.StandardFontSize;

        var parts = da.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (int i = 1; i < parts.Length; i++)
            if (parts[i] == "Tf" && double.TryParse(parts[i - 1], out double size))
                return size > 0 ? size : PdfFieldAppearance.StandardFontSize;

        return PdfFieldAppearance.StandardFontSize;
    }
}
