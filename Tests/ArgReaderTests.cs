using PdfStudio.App;

namespace PDFStudioTests;

public class ArgReaderTests
{
    [Fact]
    public void Get_ReturnsNull_WhenOptionAbsent() =>
        Assert.Null(new ArgReader(["foo.pdf"]).Get("-o", "--output"));

    [Fact]
    public void Get_MatchesAnyAlias_CaseInsensitively()
    {
        Assert.Equal("out.pdf", new ArgReader(["--output", "out.pdf"]).Get("-o", "--output"));
        Assert.Equal("out.pdf", new ArgReader(["-O", "out.pdf"]).Get("-o", "--output"));
    }

    [Fact]
    public void Get_ReturnsEmptyString_WhenOptionIsLastToken() =>
        Assert.Equal(string.Empty, new ArgReader(["--output"]).Get("-o", "--output"));

    [Fact]
    public void Get_ConsumesBothTokens_SoASecondCallReturnsNull()
    {
        var r = new ArgReader(["--output", "out.pdf"]);
        Assert.Equal("out.pdf", r.Get("-o", "--output"));
        Assert.Null(r.Get("-o", "--output"));
    }

    [Fact]
    public void Get_ConsumesTheVeryNextToken_EvenIfItLooksLikeAFlag()
    {
        // Documents the reader's actual (naive) behavior: it does not check whether the
        // following token is itself a recognized option before consuming it as the value.
        var r = new ArgReader(["--output", "--verbose"]);
        Assert.Equal("--verbose", r.Get("-o", "--output"));
        Assert.False(r.Has("--verbose"));
    }

    [Fact]
    public void Get_SkipsAlreadyConsumedValueToken()
    {
        // "in.pdf" is consumed as the value of --input; a later Get for a different
        // option must not treat it as available again, and it's gone from Positionals too.
        var r = new ArgReader(["--input", "in.pdf"]);
        Assert.Equal("in.pdf", r.Get("--input"));
        Assert.Null(r.Get("--other"));
        Assert.Empty(r.Positionals());
    }

    [Fact]
    public void GetInt_ParsesValidInteger_OrReturnsFallback()
    {
        Assert.Equal(42, new ArgReader(["--n", "42"]).GetInt(-1, "--n"));
        Assert.Equal(-1, new ArgReader(["--n", "nope"]).GetInt(-1, "--n"));
        Assert.Equal(-1, new ArgReader([]).GetInt(-1, "--n"));
    }

    [Fact]
    public void GetDouble_ParsesInvariantCulture_OrReturnsFallback()
    {
        Assert.Equal(3.5, new ArgReader(["--opacity", "3.5"]).GetDouble(-1, "--opacity"));
        Assert.Equal(-1, new ArgReader(["--opacity", "not-a-number"]).GetDouble(-1, "--opacity"));
    }

    [Fact]
    public void GetDouble_TreatsCommaAsThousandsSeparator_NotDecimalPoint()
    {
        // double.TryParse's default NumberStyles allows thousands separators, and under
        // InvariantCulture that separator is a comma — so a European-style decimal comma is
        // silently reinterpreted rather than rejected: "3,5" parses as 35, not 3.5 and not the
        // fallback. Documented so this surprising behavior isn't mistaken for a bug later, and
        // so a user typing "--opacity 3,5" understands why they got a wildly different value.
        Assert.Equal(35, new ArgReader(["--opacity", "3,5"]).GetDouble(-1, "--opacity"));
    }

    [Fact]
    public void Has_TrueWhenPresent_FalseWhenAbsent()
    {
        Assert.True(new ArgReader(["--flatten"]).Has("--flatten"));
        Assert.False(new ArgReader([]).Has("--flatten"));
    }

    [Fact]
    public void Has_ConsumesAllOccurrences()
    {
        var r = new ArgReader(["--v", "--v", "--v"]);
        Assert.True(r.Has("--v"));
        Assert.Empty(r.Positionals());
    }

    [Fact]
    public void Positionals_ExcludesConsumedOptionAndFlagTokens()
    {
        var r = new ArgReader(["in.pdf", "--pages", "1-3", "-y", "out.pdf"]);
        r.Get("--pages");
        r.Has("-y");

        Assert.Equal(["in.pdf", "out.pdf"], r.Positionals());
    }

    [Fact]
    public void Positionals_PreservesOriginalOrder() =>
        Assert.Equal(["a", "b", "c"], new ArgReader(["a", "b", "c"]).Positionals());

    [Theory]
    [InlineData("-h")]
    [InlineData("--help")]
    [InlineData("/?")]
    public void WantsHelp_RecognizesHelpTokens(string token) =>
        Assert.True(new ArgReader(["cmd", token]).WantsHelp);

    [Fact]
    public void WantsHelp_FalseWithoutHelpToken() =>
        Assert.False(new ArgReader(["cmd", "--verbose"]).WantsHelp);

    [Fact]
    public void WantsHelp_IsCaseSensitive()
    {
        // Unlike option/flag matching (which is case-insensitive via Matches()), WantsHelp
        // compares tokens with exact case, so "--HELP" is not recognized. Documented here so a
        // future refactor toward consistent case-insensitivity is a deliberate choice, not an
        // accidental behavior change.
        Assert.False(new ArgReader(["--HELP"]).WantsHelp);
    }
}
