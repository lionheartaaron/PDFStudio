using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace PdfStudio.Conversion;

/// <summary>
/// Turns the <see cref="FieldMarkers"/> an author dropped into a document into sized boxes in the
/// HTML — each one an anchor pointing at a sentinel URL that encodes the field's index.
///
/// <para>The anchor is the trick that makes browser-authored forms possible. Chromium's
/// print-to-PDF emits a <c>/Link</c> annotation for every hyperlink, with the exact rectangle and
/// page the box was laid out on. So the browser — which alone knows where the box ended up after
/// reflow and pagination — hands us the coordinates, and <see cref="PdfFormInjector"/> swaps each
/// link for a real AcroForm widget. Nothing has to guess at layout.</para>
///
/// <para>The box's border is painted into the page by Chromium, so the field is visible in any
/// renderer — including a flattened or printed copy — while the widget on top makes it
/// interactive. Markers inside <c>&lt;code&gt;</c>/<c>&lt;pre&gt;</c> are left alone, so a document
/// can document the syntax without sprouting fields.</para>
/// </summary>
public static partial class FormFieldProcessor
{
    /// <summary>The rewritten HTML plus the fields it placed, in document order — the index of
    /// each field is the number in its sentinel URL.</summary>
    public sealed record Result(string Html, IReadOnlyList<AuthoredField> Fields);

    public static Result Apply(string htmlBody)
    {
        if (string.IsNullOrEmpty(htmlBody) || !htmlBody.Contains("[[", StringComparison.Ordinal))
            return new Result(htmlBody, []);

        var code = CodeRegions(htmlBody);
        var sb = new StringBuilder(htmlBody.Length + 128);
        var fields = new List<AuthoredField>();
        var names = new HashSet<string>(StringComparer.Ordinal);
        int last = 0;

        foreach (Match m in FieldMarkers.Marker.Matches(htmlBody))
        {
            sb.Append(htmlBody, last, m.Index - last);
            last = m.Index + m.Length;

            // A marker shown inside code is documentation, not a field.
            if (InCode(code, m.Index)) { sb.Append(m.Value); continue; }

            if (!FieldMarkers.TryParse(m, out var field, out string error))
            {
                sb.Append(Error(error));
                continue;
            }

            // Two fields with the same name would collide in the AcroForm; say so in the
            // document rather than failing the export half a minute later.
            if (!names.Add(field.Name))
            {
                sb.Append(Error($"there is already a field named “{field.Name}”."));
                continue;
            }

            sb.Append(Box(field, fields.Count));
            fields.Add(field);
        }

        sb.Append(htmlBody, last, htmlBody.Length - last);
        return new Result(sb.ToString(), fields);
    }

    /// <summary>One field, as an anchor sized to the box the author asked for.</summary>
    private static string Box(AuthoredField f, int index)
    {
        string kind = f.Kind switch
        {
            AuthoredFieldKind.CheckBox => "check",
            AuthoredFieldKind.Choice => "choice",
            AuthoredFieldKind.Signature => "sign",
            _ => f.Multiline ? "area" : "text",
        };

        return $"<a class=\"pdf-field pdf-field--{kind}\" "
             + $"href=\"{PdfFormInjector.UrlPrefix}{index}\" "
             + $"style=\"width:{Px(f.Width)}px;height:{Px(f.Height)}px\"></a>";
    }

    private static string Error(string message) =>
        $"<span class=\"pdf-field-error\">Form field: {WebUtility.HtmlEncode(message)}</span>";

    // ── Code regions ──────────────────────────────────────────────────────────────

    // Markdig escapes < and & inside code, but not [ — so a marker in a fenced block or inline
    // code reaches us verbatim and would otherwise become a real field.
    private static List<(int Start, int End)> CodeRegions(string html)
    {
        var regions = new List<(int, int)>();
        foreach (Match m in CodeBlock().Matches(html))
            regions.Add((m.Index, m.Index + m.Length));
        return regions;
    }

    private static bool InCode(List<(int Start, int End)> regions, int index)
    {
        foreach (var (start, end) in regions)
            if (index >= start && index < end) return true;
        return false;
    }

    [GeneratedRegex(@"<pre\b[\s\S]*?</pre>|<code\b[\s\S]*?</code>", RegexOptions.CultureInvariant)]
    private static partial Regex CodeBlock();

    // CSS never uses a comma as a decimal separator — force the invariant form.
    private static string Px(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);
}
