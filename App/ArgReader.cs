namespace PdfStudio.App;

/// <summary>
/// Minimal command-line reader shared by all subcommands. Splits an argument
/// vector into option values (<c>--key value</c>), boolean flags (<c>--flag</c>),
/// and leftover positionals — matching the project's hand-rolled parsing style
/// but without the copy-pasted loops.
///
/// Contract: call <see cref="Get"/> / <see cref="Has"/> for every known option
/// <em>before</em> reading <see cref="Positionals"/>, so consumed tokens are
/// excluded from the positional list.
/// </summary>
internal sealed class ArgReader
{
    private readonly string[] _args;
    private readonly bool[] _consumed;

    public ArgReader(string[] args)
    {
        _args = args;
        _consumed = new bool[args.Length];
    }

    /// <summary>True when the arguments request help.</summary>
    public bool WantsHelp => _args.Any(a => a is "-h" or "--help" or "/?");

    /// <summary>
    /// Returns the value token following the first matching option name,
    /// consuming both tokens. Returns <c>null</c> when the option is absent,
    /// or an empty string when present with no following value.
    /// </summary>
    public string? Get(params string[] names)
    {
        for (int i = 0; i < _args.Length; i++)
        {
            if (_consumed[i] || !Matches(_args[i], names)) continue;

            _consumed[i] = true;
            if (i + 1 < _args.Length && !_consumed[i + 1])
            {
                _consumed[i + 1] = true;
                return _args[i + 1];
            }
            return string.Empty;
        }
        return null;
    }

    /// <summary>Parses an option value as an integer, or returns <paramref name="fallback"/>.</summary>
    public int GetInt(int fallback, params string[] names) =>
        int.TryParse(Get(names), out var n) ? n : fallback;

    /// <summary>Parses an option value as a double, or returns <paramref name="fallback"/>.</summary>
    public double GetDouble(double fallback, params string[] names) =>
        double.TryParse(Get(names), System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : fallback;

    /// <summary>True if any matching flag token is present; consumes all occurrences.</summary>
    public bool Has(params string[] names)
    {
        bool found = false;
        for (int i = 0; i < _args.Length; i++)
        {
            if (_consumed[i] || !Matches(_args[i], names)) continue;
            _consumed[i] = true;
            found = true;
        }
        return found;
    }

    /// <summary>Leftover tokens that were not consumed as options or flags, in order.</summary>
    public List<string> Positionals()
    {
        var list = new List<string>();
        for (int i = 0; i < _args.Length; i++)
            if (!_consumed[i]) list.Add(_args[i]);
        return list;
    }

    private static bool Matches(string token, string[] names) =>
        names.Any(n => string.Equals(token, n, StringComparison.OrdinalIgnoreCase));
}
