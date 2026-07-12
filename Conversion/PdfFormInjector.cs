using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfSharp.Pdf.Advanced;
using PdfSharp.Pdf.IO;
using PdfStudio.Pdf.Forms;

namespace PdfStudio.Conversion;

/// <summary>Where a signature block ended up, in PDF points (bottom-left origin).</summary>
public sealed record SignaturePlacement(int PageIndex, XRect Rect, string Name);

/// <summary>What an injection pass did.</summary>
/// <param name="Fields">How many interactive fields were created.</param>
/// <param name="Signature">The first signature block, if the document has one.</param>
/// <param name="Missing">Fields whose box the browser never emitted — reported, never swallowed.</param>
public sealed record FormInjection(int Fields, SignaturePlacement? Signature, IReadOnlyList<string> Missing)
{
    public static readonly FormInjection None = new(0, null, []);
}

/// <summary>
/// Turns the sentinel link annotations Chromium left behind (see <see cref="FormFieldProcessor"/>)
/// into real AcroForm fields.
///
/// <para>This is what makes a Markdown document able to produce a genuine, fillable PDF form: the
/// browser lays the boxes out and records each one's page and rectangle as a <c>/Link</c>
/// annotation; we read those coordinates, drop the links, and build widgets in their place with
/// <see cref="PdfFormBuilder"/>. Reflow, pagination and page size are handled by the layout engine,
/// not guessed at by us.</para>
/// </summary>
public static class PdfFormInjector
{
    /// <summary>
    /// The sentinel every field box points at; the trailing number is the field's index.
    /// <c>.invalid</c> is reserved by RFC 2606 and can never resolve, so a link that somehow
    /// survives goes nowhere rather than somewhere.
    /// </summary>
    public const string UrlPrefix = "https://pdfstudio.invalid/f/";

    /// <summary>Opens <paramref name="path"/>, injects the fields, and saves it back.</summary>
    /// <param name="createSignatureField">When true a <c>/Sig</c> field is created so the document
    /// can be signed later. Pass false when this document is about to be signed here and now —
    /// the signer creates its own field, and two would collide.</param>
    public static FormInjection InjectFile(
        string path, IReadOnlyList<AuthoredField> fields, bool createSignatureField = true)
    {
        if (fields.Count == 0) return FormInjection.None;

        // Read through a MemoryStream so the file isn't held open while we save back over it.
        using var ms = new MemoryStream(File.ReadAllBytes(path));
        using var doc = PdfReader.Open(ms, PdfDocumentOpenMode.Modify);
        var result = Inject(doc, fields, createSignatureField);
        doc.Save(path);
        return result;
    }

    /// <summary>In-memory equivalent of <see cref="InjectFile"/> — no disk access. Returns the
    /// original bytes unchanged when there are no fields to inject.</summary>
    public static (byte[] Bytes, FormInjection Result) InjectBytes(
        byte[] pdfBytes, IReadOnlyList<AuthoredField> fields, bool createSignatureField = true)
    {
        if (fields.Count == 0) return (pdfBytes, FormInjection.None);

        using var ms = new MemoryStream(pdfBytes);
        using var doc = PdfReader.Open(ms, PdfDocumentOpenMode.Modify);
        var result = Inject(doc, fields, createSignatureField);

        using var outStream = new MemoryStream();
        doc.Save(outStream);
        return (outStream.ToArray(), result);
    }

    /// <summary>Injects the fields into an open document.</summary>
    public static FormInjection Inject(
        PdfDocument doc, IReadOnlyList<AuthoredField> fields, bool createSignatureField = true)
    {
        if (fields.Count == 0) return FormInjection.None;

        var placed = Harvest(doc);
        var toAdd = new List<NewField>();
        var missing = new List<string>();
        SignaturePlacement? signature = null;

        for (int i = 0; i < fields.Count; i++)
        {
            var f = fields[i];

            // The box never made it into the render (an unreachable page, a layout the browser
            // dropped). Say which field went missing rather than quietly shipping a short form.
            if (!placed.TryGetValue(i, out var at))
            {
                missing.Add(f.Name);
                continue;
            }

            if (f.Kind == AuthoredFieldKind.Signature)
            {
                if (signature is null)
                {
                    // The first block is the one *we* sign into. PdfSharp signs by re-saving the
                    // whole file, so we can only apply one signature here (see the README).
                    signature = new SignaturePlacement(at.Page, at.Rect, f.Name);

                    // When we're about to sign, the signer builds its own widget at this rect —
                    // an empty field here would collide with it.
                    if (!createSignatureField) continue;
                }

                // Any *further* blocks always become empty signature fields, so the other parties
                // to a two-party document have somewhere to sign. (Falls through to ToNewField.)
            }

            toAdd.Add(ToNewField(f, at.Page, at.Rect));
        }

        int added = toAdd.Count == 0 ? 0 : PdfFormBuilder.AddFields(doc, toAdd);
        return new FormInjection(added, signature, missing);
    }

    // ── Harvesting ────────────────────────────────────────────────────────────────

    private readonly record struct Spot(int Page, XRect Rect);

    /// <summary>Finds every sentinel link, records where it landed, and removes it — a field box
    /// is a placeholder, not a hyperlink. Real links are left untouched.</summary>
    private static Dictionary<int, Spot> Harvest(PdfDocument doc)
    {
        var found = new Dictionary<int, Spot>();

        for (int p = 0; p < doc.PageCount; p++)
        {
            var page = doc.Pages[p];
            var annots = page.Elements.GetArray("/Annots");
            if (annots is null) continue;

            var survivors = new PdfArray(doc);
            bool removedAny = false;

            foreach (var item in annots.Elements)
            {
                var dict = Deref(item);
                int index = dict is null ? -1 : IndexOf(dict);
                XRect? rect = index < 0 ? null : ReadRect(dict!);

                if (index < 0 || rect is null)
                {
                    survivors.Elements.Add(item);   // a real link, or something we don't own
                    continue;
                }

                found[index] = new Spot(p, rect.Value);
                removedAny = true;
            }

            if (removedAny) page.Elements.SetValue("/Annots", survivors);
        }

        return found;
    }

    /// <summary>The field index encoded in a link's URI, or -1 if this isn't one of ours.</summary>
    private static int IndexOf(PdfDictionary annot)
    {
        if (annot.Elements.GetName("/Subtype") != "/Link") return -1;

        var action = annot.Elements.GetDictionary("/A");
        string uri = action?.Elements.GetString("/URI") ?? "";
        if (!uri.StartsWith(UrlPrefix, StringComparison.Ordinal)) return -1;

        return int.TryParse(uri[UrlPrefix.Length..], out int index) ? index : -1;
    }

    private static PdfDictionary? Deref(PdfItem item) => item switch
    {
        PdfReference r => r.Value as PdfDictionary,
        PdfDictionary d => d,
        _ => null,
    };

    /// <summary>A normalised /Rect (PDF points, bottom-left origin).</summary>
    private static XRect? ReadRect(PdfDictionary annot)
    {
        var a = annot.Elements.GetArray("/Rect");
        if (a is null || a.Elements.Count != 4) return null;

        double x1 = a.Elements.GetReal(0), y1 = a.Elements.GetReal(1);
        double x2 = a.Elements.GetReal(2), y2 = a.Elements.GetReal(3);

        var rect = new XRect(
            Math.Min(x1, x2), Math.Min(y1, y2), Math.Abs(x2 - x1), Math.Abs(y2 - y1));

        return rect.Width <= 0 || rect.Height <= 0 ? null : rect;
    }

    // ── Mapping ───────────────────────────────────────────────────────────────────

    private static NewField ToNewField(AuthoredField f, int page, XRect rect) => f.Kind switch
    {
        AuthoredFieldKind.Text => new NewField(
            FormFieldKind.Text, f.Name, page, rect,
            Value: f.Value, Required: f.Required, ReadOnly: f.ReadOnly, Multiline: f.Multiline,
            FontSize: f.Multiline ? 10 : FitFont(rect.Height)),

        AuthoredFieldKind.CheckBox => new NewField(
            FormFieldKind.CheckBox, f.Name, page, rect,
            Value: f.Checked ? "yes" : "off", Required: f.Required, ReadOnly: f.ReadOnly),

        AuthoredFieldKind.Choice => new NewField(
            FormFieldKind.ComboBox, f.Name, page, rect,
            Value: f.Value, Options: f.Options, Required: f.Required, ReadOnly: f.ReadOnly,
            FontSize: FitFont(rect.Height)),

        AuthoredFieldKind.Signature => new NewField(
            FormFieldKind.Signature, f.Name, page, rect),

        _ => throw new InvalidOperationException($"Unsupported field kind '{f.Kind}'."),
    };

    /// <summary>A font that sits comfortably inside a box of this height.</summary>
    private static double FitFont(double height) => Math.Clamp(Math.Round(height * 0.6), 7, 12);
}
