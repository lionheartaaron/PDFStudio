using PdfSharp.Pdf;

namespace PdfStudio.Pdf;

/// <summary>A snapshot of a document's standard information dictionary.</summary>
public sealed record PdfMetadata(
    string Title, string Author, string Subject, string Keywords,
    string Creator, string Producer, DateTime? Created, DateTime? Modified);

/// <summary>Describes a set of metadata edits requested on the command line.</summary>
internal sealed class MetadataEdits
{
    public string? Title, Author, Subject, Keywords, Creator;
    public DateTime? Created, Modified;
    public readonly List<(string Key, string Value)> Set = [];
    public readonly List<string> Remove = [];
    public bool Clear;

    public bool HasAny =>
        Clear || Title is not null || Author is not null || Subject is not null ||
        Keywords is not null || Creator is not null || Created is not null ||
        Modified is not null || Set.Count > 0 || Remove.Count > 0;
}

/// <summary>Reads and edits PDF document metadata (the /Info dictionary).</summary>
public static class PdfMetadataService
{
    /// <summary>The standard /Info keys, so custom keys can be listed separately.</summary>
    private static readonly HashSet<string> StandardKeys =
    [
        "/Title", "/Author", "/Subject", "/Keywords",
        "/Creator", "/Producer", "/CreationDate", "/ModDate", "/Trapped",
    ];

    /// <summary>Reads the standard information fields into an immutable snapshot.</summary>
    public static PdfMetadata Read(PdfDocument doc)
    {
        var i = doc.Info;
        return new PdfMetadata(
            i.Title, i.Author, i.Subject, i.Keywords, i.Creator, i.Producer,
            SafeDate(() => i.CreationDate), SafeDate(() => i.ModificationDate));

        static DateTime? SafeDate(Func<DateTime> get)
        {
            try { var d = get(); return d == DateTime.MinValue ? null : d; }
            catch { return null; }
        }
    }

    /// <summary>Lists non-standard /Info keys and their values.</summary>
    public static IReadOnlyList<(string Key, string Value)> CustomKeys(PdfDocument doc)
    {
        var list = new List<(string, string)>();
        foreach (var key in doc.Info.Elements.Keys)
        {
            if (StandardKeys.Contains(key)) continue;
            list.Add((key, ValueText(doc.Info.Elements[key])));
        }
        return list;

        // PdfString/PdfName's own ToString() returns the raw PDF token — "(value)" or "/value" —
        // not the value itself, so a naive ToString() would show custom metadata with literal
        // parentheses or a leading slash wrapped around it.
        static string ValueText(PdfItem? item) => item switch
        {
            PdfString s => s.Value,
            PdfName n => n.Value,
            null => string.Empty,
            _ => item.ToString() ?? string.Empty,
        };
    }

    /// <summary>Applies the requested edits in place. Returns the number of fields changed.</summary>
    internal static int Apply(PdfDocument doc, MetadataEdits e)
    {
        int changed = 0;
        if (e.Clear) { ClearAll(doc); changed++; }

        var info = doc.Info;
        if (e.Title    is not null) { info.Title    = e.Title;    changed++; }
        if (e.Author   is not null) { info.Author   = e.Author;   changed++; }
        if (e.Subject  is not null) { info.Subject  = e.Subject;  changed++; }
        if (e.Keywords is not null) { info.Keywords = e.Keywords; changed++; }
        if (e.Creator  is not null) { info.Creator  = e.Creator;  changed++; }
        if (e.Created  is not null) { info.CreationDate     = e.Created.Value;  changed++; }
        if (e.Modified is not null) { info.ModificationDate = e.Modified.Value; changed++; }

        foreach (var (key, value) in e.Set)
        {
            info.Elements[NormalizeKey(key)] = new PdfString(value);
            changed++;
        }
        foreach (var key in e.Remove)
        {
            info.Elements.Remove(NormalizeKey(key));
            changed++;
        }
        return changed;
    }

    /// <summary>Clears all writable standard metadata (Producer is read-only in PdfSharp).</summary>
    public static void ClearAll(PdfDocument doc)
    {
        var i = doc.Info;
        i.Title = string.Empty;
        i.Author = string.Empty;
        i.Subject = string.Empty;
        i.Keywords = string.Empty;
        i.Creator = string.Empty;
        i.CreationDate = DateTime.MinValue;
        i.ModificationDate = DateTime.MinValue;
    }

    private static string NormalizeKey(string key) =>
        key.StartsWith('/') ? key : "/" + key;
}
