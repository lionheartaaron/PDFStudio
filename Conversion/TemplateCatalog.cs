namespace PdfStudio.Conversion;

/// <summary>
/// A starter document offered in the Author "New" dialog's template gallery. The Markdown body
/// ships embedded (see <see cref="ResourceName"/>); the rest is searchable metadata. A template
/// suggests a <see cref="DocumentStyle"/> that best fits its look, which the dialog preselects.
/// </summary>
public sealed record TemplateInfo(
    string Id,
    string Name,
    string Description,
    string Category,
    string ResourceName,
    string SuggestedStyle);

/// <summary>
/// The built-in template gallery. Templates are code-defined (so they're searchable without
/// touching disk) and their bodies are read from embedded resources on demand. Lives in
/// <c>Conversion/</c> so any future CLI "new" command could reuse it.
/// </summary>
public static class TemplateCatalog
{
    /// <summary>The templates, in display order. "Blank" is first so it's the natural default.</summary>
    public static IReadOnlyList<TemplateInfo> All { get; } =
    [
        new("blank", "Blank", "An empty page — just a title to start from.",
            "Basic", "blank.md", "Default Blue"),
        new("report", "Project Report", "Executive summary, findings table and a recommendation.",
            "Business", "report.md", "Corporate"),
        new("letter", "Business Letter", "A classic block letter with sender, date and salutation.",
            "Business", "letter.md", "Corporate"),
        new("meeting-notes", "Meeting Notes", "Agenda, decisions and a checkbox action list.",
            "Business", "meeting-notes.md", "Default Blue"),
        new("resume", "Résumé / CV", "Summary, experience, skills and education sections.",
            "Personal", "resume.md", "Default Blue"),
        new("article", "Article", "A long-form writing layout with pull quotes and sections.",
            "Writing", "article.md", "Autumn"),
        new("fax-memo", "Fax Memo", "A monospaced, fax-style memorandum with a routing header.",
            "Business", "fax-memo.md", "Japan Business"),
        new("flyer", "Event Flyer", "A bright, playful invitation for an event or gathering.",
            "Personal", "flyer.md", "Festival"),

        // Signable documents. Every [[…]] marker becomes a real AcroForm field on export, and the
        // two-party ones carry a signature block each so both sides can sign in turn.
        new("contract", "Services Agreement", "A two-party contract: scope, fees, term — and a signature block for each side.",
            "Legal", "contract.md", "Corporate"),
        new("nda", "Non-Disclosure Agreement", "A mutual NDA with fillable parties, term and two signature blocks.",
            "Legal", "nda.md", "Corporate"),
        new("consent-form", "Photo & Media Release", "A consent form with checkboxes, dropdowns and a signature.",
            "Forms", "consent-form.md", "Default Blue"),
        new("application", "Application Form", "A worked example of every field type: text, area, checkbox, dropdown, signature.",
            "Forms", "application.md", "Default Blue"),
    ];

    /// <summary>The distinct categories, in first-seen order, for grouping/filtering.</summary>
    public static IReadOnlyList<string> Categories { get; } =
        All.Select(t => t.Category).Distinct().ToList();

    /// <summary>Reads a template's Markdown body from the embedded resource. Returns a minimal
    /// fallback (never null/throws) if the resource is somehow missing, mirroring the sample loader.</summary>
    public static string LoadBody(TemplateInfo template)
    {
        using var stream = typeof(TemplateCatalog).Assembly.GetManifestResourceStream(template.ResourceName);
        if (stream is null) return $"# {template.Name}\n\n";
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <summary>Filters <see cref="All"/> by a free-text query over name, description and category
    /// (case-insensitive, whitespace-trimmed). A blank query returns everything.</summary>
    public static IEnumerable<TemplateInfo> Search(string? query)
    {
        var q = query?.Trim();
        if (string.IsNullOrEmpty(q)) return All;
        return All.Where(t =>
            t.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
            t.Description.Contains(q, StringComparison.OrdinalIgnoreCase) ||
            t.Category.Contains(q, StringComparison.OrdinalIgnoreCase));
    }
}
