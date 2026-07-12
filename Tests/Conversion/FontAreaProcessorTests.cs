using PdfStudio.Conversion;

namespace PDFStudioTests.Conversion;

public class FontAreaProcessorTests
{
    [Fact]
    public void Apply_MarkerWithoutSize_WrapsWithoutForcingFontSize()
    {
        string html = $"<h1>Title</h1>\n{FontMarkers.Start("Lora", "google", "serif")}\n<p>Body</p>\n{FontMarkers.End}\n<p>After</p>";

        var result = FontAreaProcessor.Apply(html);

        Assert.Contains("class=\"font-area\"", result.Html);
        Assert.DoesNotContain("font-size", result.Html);
        Assert.DoesNotContain("<!--pdfstudio:font", result.Html);
    }

    [Fact]
    public void Apply_MarkerWithSize_EmitsScopedOverrideForEveryDescendant()
    {
        string html = $"<h1>Title</h1>\n{FontMarkers.Start("Lora", "google", "serif", 14)}\n<p>Body</p>\n{FontMarkers.End}\n<p>After</p>";

        var result = FontAreaProcessor.Apply(html);

        // A real descendant selector (not just an inherited value), so it also reaches headings
        // and the em-sized code/table rules — "override everything between the tags".
        Assert.Contains("<style>#pdfstudio-font-area-1, #pdfstudio-font-area-1 * { font-size: 14pt !important; }</style>", result.Html);
        Assert.Contains("id=\"pdfstudio-font-area-1\"", result.Html);
    }

    [Fact]
    public void Apply_MultipleSizedAreas_GetDistinctIds()
    {
        string html =
            $"{FontMarkers.Start("Lora", "google", "serif", 14)}<p>A</p>{FontMarkers.End}" +
            $"{FontMarkers.Start("Nunito", "google", "sans", 10.5)}<p>B</p>{FontMarkers.End}";

        var result = FontAreaProcessor.Apply(html);

        Assert.Contains("pdfstudio-font-area-1", result.Html);
        Assert.Contains("pdfstudio-font-area-2", result.Html);
        Assert.Contains("14pt", result.Html);
        Assert.Contains("10.5pt", result.Html);
    }

    [Fact]
    public void Marker_RoundTripsSizeThroughRegex()
    {
        string marker = FontMarkers.Start("Lora", "google", "serif", 11.5);

        var m = FontMarkers.Marker.Match(marker);

        Assert.True(m.Success);
        Assert.Equal("Lora", m.Groups["name"].Value);
        Assert.Equal("serif", m.Groups["cat"].Value);
        Assert.True(m.Groups["size"].Success);
        Assert.Equal("11.5", m.Groups["size"].Value);
    }

    [Fact]
    public void Marker_WithoutSize_LeavesSizeGroupUnset()
    {
        string marker = FontMarkers.Start("Lora", "google", "serif");

        var m = FontMarkers.Marker.Match(marker);

        Assert.True(m.Success);
        Assert.False(m.Groups["size"].Success);
    }
}
