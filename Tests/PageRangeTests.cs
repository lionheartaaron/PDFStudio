using PdfStudio.Pdf;

namespace PDFStudioTests;

public class PageRangeTests
{
    [Fact]
    public void NullOrEmptySpec_MeansAllPages()
    {
        Assert.Equal([1, 2, 3], PageRange.Parse(null, 3));
        Assert.Equal([1, 2, 3], PageRange.Parse("", 3));
        Assert.Equal([1, 2, 3], PageRange.Parse("   ", 3));
    }

    [Theory]
    [InlineData("all")]
    [InlineData("ALL")]
    [InlineData("All")]
    public void All_IsCaseInsensitive(string spec) =>
        Assert.Equal([1, 2, 3, 4], PageRange.Parse(spec, 4));

    [Theory]
    [InlineData("even", new[] { 2, 4 })]
    [InlineData("EVEN", new[] { 2, 4 })]
    [InlineData("odd", new[] { 1, 3, 5 })]
    [InlineData("ODD", new[] { 1, 3, 5 })]
    public void EvenOdd_SelectsAlternatingPages(string spec, int[] expected) =>
        Assert.Equal(expected, PageRange.Parse(spec, 5));

    [Fact]
    public void SinglePage_ByNumber() =>
        Assert.Equal([3], PageRange.Parse("3", 5));

    [Theory]
    [InlineData("last")]
    [InlineData("LAST")]
    public void Last_MeansFinalPage(string spec) =>
        Assert.Equal([5], PageRange.Parse(spec, 5));

    [Fact]
    public void ClosedRange_IsInclusive() =>
        Assert.Equal([2, 3, 4, 5, 6], PageRange.Parse("2-6", 10));

    [Fact]
    public void OpenEndedRange_MeansThroughLastPage() =>
        Assert.Equal([8, 9, 10], PageRange.Parse("8-", 10));

    [Fact]
    public void OpenStartedRange_MeansFromFirstPage() =>
        Assert.Equal([1, 2, 3], PageRange.Parse("-3", 10));

    [Fact]
    public void RangeWithLast_IsAccepted() =>
        Assert.Equal([8, 9, 10], PageRange.Parse("8-last", 10));

    [Fact]
    public void MultipleCommaSeparatedParts_AreCombined() =>
        Assert.Equal([1, 3, 4, 8], PageRange.Parse("1,3-4,8", 10));

    [Fact]
    public void WhitespaceAroundTokens_IsTrimmed() =>
        Assert.Equal([1, 3, 4], PageRange.Parse(" 1 , 3 - 4 ", 10));

    [Fact]
    public void Parse_DedupesAndSorts() =>
        Assert.Equal([1, 3], PageRange.Parse("3,1,3", 5));

    [Fact]
    public void ParseOrdered_PreservesUserOrderAndDuplicates() =>
        Assert.Equal([3, 1, 3], PageRange.ParseOrdered("3,1,3", 5));

    [Fact]
    public void ReversedRange_Throws()
    {
        var ex = Assert.Throws<FormatException>(() => PageRange.Parse("6-2", 10));
        Assert.Contains("start page is after end page", ex.Message);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("11")]
    public void OutOfRangeToken_ThrowsFormatException(string spec) =>
        Assert.Throws<FormatException>(() => PageRange.Parse(spec, 10));

    [Fact]
    public void NonNumericToken_ThrowsWithTokenInMessage()
    {
        var ex = Assert.Throws<FormatException>(() => PageRange.Parse("abc", 5));
        Assert.Contains("'abc'", ex.Message);
    }

    [Fact]
    public void SpecWithNoRealParts_Throws()
    {
        // Comma(s) alone split into zero non-empty parts.
        var ex = Assert.Throws<FormatException>(() => PageRange.Parse(",", 5));
        Assert.Contains("No pages were selected", ex.Message);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void ZeroOrNegativePageCount_Throws(int pageCount)
    {
        var ex = Assert.Throws<FormatException>(() => PageRange.Parse("1", pageCount));
        Assert.Contains("no pages", ex.Message, StringComparison.OrdinalIgnoreCase);
    }
}
