using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace PdfStudio.Conversion;

/// <summary>What kind of interactive field a marker asks for.</summary>
public enum AuthoredFieldKind { Text, CheckBox, Choice, Signature }

/// <summary>
/// One form field an author placed in a document. <see cref="Width"/>/<see cref="Height"/> are CSS
/// pixels — the size of the box laid out in the page flow. Where it *lands* is decided by the
/// browser at render time and harvested afterwards by <see cref="PdfFormInjector"/>.
/// </summary>
public sealed record AuthoredField(
    AuthoredFieldKind Kind,
    string Name,
    double Width,
    double Height,
    IReadOnlyList<string> Options,
    string? Value = null,
    bool Required = false,
    bool ReadOnly = false,
    bool Multiline = false,
    bool Checked = false);

/// <summary>
/// The single source of truth for the field markers an author drops into a document:
///
/// <list type="bullet">
///   <item><c>[[text: full_name]]</c> — a text box.</item>
///   <item><c>[[text: address size=300x72 multiline required]]</c> — sized, multi-line, mandatory.</item>
///   <item><c>[[check: agree checked]]</c> — a checkbox.</item>
///   <item><c>[[choice: plan; Basic, Pro, Premium]]</c> — a dropdown; options follow the <c>;</c>.</item>
///   <item><c>[[sign: applicant]]</c> — where a digital signature is drawn.</item>
/// </list>
///
/// <para>The syntax is deliberately bracket-based: Markdig leaves <c>[[…]]</c> alone (an unmatched
/// link label is literal text), it survives inside pipe-table cells — unlike anything using
/// <c>|</c> — and it needs no quotes, which Markdig would escape to <c>&amp;quot;</c>. Options come
/// after a <c>;</c> so they may contain spaces.</para>
///
/// <para><see cref="FormFieldProcessor"/> turns the markers into sized boxes in the HTML;
/// <see cref="PdfFormInjector"/> turns those boxes into real AcroForm fields in the PDF.</para>
/// </summary>
public static partial class FieldMarkers
{
    /// <summary>Matches one marker: <c>[[kind: name attrs; options]]</c>.</summary>
    public static readonly Regex Marker = BuildMarker();

    [GeneratedRegex(
        @"\[\[\s*(?<kind>text|check|choice|sign)\s*:\s*(?<name>[A-Za-z0-9_.\-]+)(?<attrs>[^;\]]*)(?:;(?<options>[^\]]*))?\]\]",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex BuildMarker();

    /// <summary>The default box size (CSS px) for each kind — a sensible, print-friendly default
    /// the author can override with <c>size=WxH</c>.</summary>
    public static (double Width, double Height) DefaultSize(AuthoredFieldKind kind, bool multiline = false) =>
        kind switch
        {
            AuthoredFieldKind.CheckBox => (14, 14),
            AuthoredFieldKind.Choice => (200, 24),
            AuthoredFieldKind.Signature => (220, 64),
            _ => multiline ? (320, 72) : (240, 24),
        };

    /// <summary>
    /// Parses one <see cref="Marker"/> match. Returns false with a human-readable
    /// <paramref name="error"/> when the marker is malformed — the caller shows it in the
    /// document rather than silently dropping the field.
    /// </summary>
    public static bool TryParse(Match m, out AuthoredField field, out string error)
    {
        field = null!;
        error = "";

        var kind = m.Groups["kind"].Value.ToLowerInvariant() switch
        {
            "text" => AuthoredFieldKind.Text,
            "check" => AuthoredFieldKind.CheckBox,
            "choice" => AuthoredFieldKind.Choice,
            _ => AuthoredFieldKind.Signature,
        };
        string name = m.Groups["name"].Value;

        bool required = false, readOnly = false, multiline = false, chked = false;
        string? value = null;
        double? w = null, h = null;

        foreach (var token in m.Groups["attrs"].Value.Split(
                     (char[])[' ', '\t'], StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = token.IndexOf('=');
            string key = (eq < 0 ? token : token[..eq]).ToLowerInvariant();
            string val = eq < 0 ? "" : token[(eq + 1)..];

            switch (key)
            {
                case "required": required = true; break;
                case "readonly": readOnly = true; break;
                case "multiline": multiline = true; break;
                case "checked": chked = true; break;

                case "size":
                    if (!TryParseSize(val, out double pw, out double ph))
                    {
                        error = $"“{val}” is not a size — write it as size=240x24.";
                        return false;
                    }
                    w = pw; h = ph;
                    break;

                case "value":
                    value = val;
                    break;

                default:
                    error = $"“{token}” is not a field option "
                          + "(expected size=, value=, required, readonly, multiline or checked).";
                    return false;
            }
        }

        var options = m.Groups["options"].Success
            ? m.Groups["options"].Value
                .Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(o => o.Trim())
                .Where(o => o.Length > 0)
                .ToList()
            : [];

        if (kind == AuthoredFieldKind.Choice && options.Count == 0)
        {
            error = $"the dropdown “{name}” has no options — write [[choice: {name}; One, Two, Three]].";
            return false;
        }
        if (kind != AuthoredFieldKind.Choice && options.Count > 0)
        {
            error = $"only a dropdown takes options, and “{name}” is a {Word(kind)}.";
            return false;
        }
        if (multiline && kind != AuthoredFieldKind.Text)
        {
            error = $"only a text field can be multiline, and “{name}” is a {Word(kind)}.";
            return false;
        }

        var (dw, dh) = DefaultSize(kind, multiline);
        field = new AuthoredField(
            kind, name, w ?? dw, h ?? dh, options,
            Value: value, Required: required, ReadOnly: readOnly,
            Multiline: multiline, Checked: chked);
        return true;
    }

    /// <summary>Renders a field back to its marker text — used by the Insert Field dialog.</summary>
    public static string Build(AuthoredField f)
    {
        string kind = f.Kind switch
        {
            AuthoredFieldKind.CheckBox => "check",
            AuthoredFieldKind.Choice => "choice",
            AuthoredFieldKind.Signature => "sign",
            _ => "text",
        };

        var sb = new StringBuilder("[[").Append(kind).Append(": ").Append(f.Name);

        // Only spell out a size that differs from the default for this kind, so the common
        // marker stays short and readable.
        var (dw, dh) = DefaultSize(f.Kind, f.Multiline);
        if (Math.Abs(f.Width - dw) > 0.01 || Math.Abs(f.Height - dh) > 0.01)
            sb.Append(" size=").Append(Num(f.Width)).Append('x').Append(Num(f.Height));

        if (!string.IsNullOrWhiteSpace(f.Value) && f.Kind != AuthoredFieldKind.CheckBox)
            sb.Append(" value=").Append(f.Value!.Trim().Replace(' ', '_'));

        if (f.Multiline) sb.Append(" multiline");
        if (f.Required) sb.Append(" required");
        if (f.ReadOnly) sb.Append(" readonly");
        if (f.Checked && f.Kind == AuthoredFieldKind.CheckBox) sb.Append(" checked");

        if (f.Options.Count > 0)
            sb.Append("; ").Append(string.Join(", ", f.Options));

        return sb.Append("]]").ToString();
    }

    /// <summary>True when the document contains at least one signature marker.</summary>
    public static bool HasSignature(string? markdown) =>
        !string.IsNullOrEmpty(markdown)
        && Marker.Matches(markdown).Any(m => m.Groups["kind"].Value.Equals("sign", StringComparison.OrdinalIgnoreCase));

    private static bool TryParseSize(string s, out double w, out double h)
    {
        w = h = 0;
        var parts = s.Split('x', 'X');
        return parts.Length == 2
               && double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out w)
               && double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out h)
               && w > 0 && h > 0;
    }

    private static string Num(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);

    private static string Word(AuthoredFieldKind kind) => kind switch
    {
        AuthoredFieldKind.CheckBox => "checkbox",
        AuthoredFieldKind.Choice => "dropdown",
        AuthoredFieldKind.Signature => "signature block",
        _ => "text field",
    };
}
