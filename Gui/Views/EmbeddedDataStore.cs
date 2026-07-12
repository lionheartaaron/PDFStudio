using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace PdfStudio.Gui.Views;

/// <summary>
/// Keeps embedded base64 <c>data:</c> URIs out of the editor's document while preserving them in
/// the real Markdown. AvaloniaEdit skips <em>all</em> visual-element generation for document lines
/// longer than 3000 characters (a hard performance guard in <c>VisualLine</c>), so a multi-kilobyte
/// image line can't be folded by a generator alone — the raw blob would render regardless. Instead
/// we swap each blob for a tiny sentinel <em>token</em> in the editor text, keeping lines short so
/// the generator runs and paints a chip over the token.
///
/// <para><see cref="Collapse"/> turns real Markdown (with data URIs) into editor text (with tokens);
/// <see cref="Expand"/> reverses it. The view keeps the two in sync: the editor holds collapsed
/// text, the view model holds the expanded, real Markdown used for saving, preview and export.</para>
/// </summary>
internal sealed class EmbeddedDataStore
{
    /// <summary>Private-use delimiters that bracket a token's numeric id in the editor text. These
    /// never occur in real Markdown and aren't typeable, so they can't collide with user content.
    /// Written as numeric code points to keep literal private-use characters out of the source.</summary>
    public const char TokenStart = (char)0xE000;
    public const char TokenEnd = (char)0xE001;

    // A base64 data URI worth hiding: 64+ base64 chars (~48 raw bytes). A single character class
    // keeps matching linear — a huge blob can't cause catastrophic backtracking.
    private static readonly Regex DataUri = new(
        @"data:[^;,\s]*;base64,[A-Za-z0-9+/]{64,}={0,2}", RegexOptions.Compiled);

    // A sentinel token in the editor text: <TokenStart><id><TokenEnd>. Built from the char consts
    // above so the pattern carries the real delimiter characters without any source-level literals.
    private static readonly Regex TokenPattern = new(
        TokenStart + "(\\d+)" + TokenEnd, RegexOptions.Compiled);

    private readonly Dictionary<int, string> _byId = new();
    private int _nextId;

    /// <summary>The token/id regex, shared with the element generator so both agree on the format.</summary>
    public static Regex Tokens => TokenPattern;

    /// <summary>Real Markdown to editor text: each embedded data URI becomes a short token.
    /// A no-op for text without embedded data.</summary>
    public string Collapse(string? markdown) =>
        string.IsNullOrEmpty(markdown)
            ? markdown ?? string.Empty
            : DataUri.Replace(markdown, m => TokenStart + Register(m.Value).ToString() + TokenEnd);

    /// <summary>Like <see cref="Collapse"/>, but first drops all previously-registered blobs — used
    /// when the whole document is replaced (Open / New / Load Example), so the store can't grow
    /// without bound across loads.</summary>
    public string CollapseFresh(string? markdown)
    {
        _byId.Clear();
        _nextId = 0;
        return Collapse(markdown);
    }

    /// <summary>Editor text to real Markdown: each token becomes its data URI again. Unknown tokens
    /// (which shouldn't occur) collapse to nothing rather than leaking sentinel characters.</summary>
    public string Expand(string? editorText) =>
        string.IsNullOrEmpty(editorText)
            ? editorText ?? string.Empty
            : TokenPattern.Replace(editorText, m =>
                int.TryParse(m.Groups[1].Value, out var id) && _byId.TryGetValue(id, out var uri)
                    ? uri : string.Empty);

    /// <summary>The data URI behind a token id, or <c>null</c> if unknown.</summary>
    public string? Get(int id) => _byId.TryGetValue(id, out var uri) ? uri : null;

    /// <summary>Points an existing token at a replacement data URI (used when the user swaps an
    /// image). The token in the editor is unchanged; only what it expands to differs.</summary>
    public void Set(int id, string dataUri)
    {
        if (_byId.ContainsKey(id)) _byId[id] = dataUri;
    }

    private int Register(string dataUri)
    {
        int id = _nextId++;
        _byId[id] = dataUri;
        return id;
    }

    /// <summary>The MIME type and decoded payload size of a <c>data:...;base64,...</c> URI, for labelling.</summary>
    public static (string mime, long bytes) Describe(string dataUri)
    {
        int comma = dataUri.IndexOf(',');
        string header = comma >= 0 ? dataUri[..comma] : dataUri;
        string base64 = comma >= 0 ? dataUri[(comma + 1)..] : string.Empty;
        string mime = header.StartsWith("data:", StringComparison.Ordinal)
            ? header[5..].Split(';')[0]
            : string.Empty;

        int len = base64.Length;
        int padding = 0;
        if (len > 0 && base64[len - 1] == '=') padding++;
        if (len > 1 && base64[len - 2] == '=') padding++;
        long bytes = (long)len * 3 / 4 - padding;

        return (mime, bytes);
    }
}
