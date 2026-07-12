using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfStudio.Pdf;

namespace PDFStudioTests;

public class PdfInfoServiceTests
{
    private static PdfDocument BuildDoc(params (double WidthPt, double HeightPt)[] pages)
    {
        var doc = new PdfDocument();
        foreach (var (w, h) in pages)
        {
            var page = doc.AddPage();
            page.Width = XUnit.FromPoint(w);
            page.Height = XUnit.FromPoint(h);
        }
        return doc;
    }

    [Fact]
    public void A4Portrait_IsRecognizedByName()
    {
        using var doc = BuildDoc((595, 842)); // A4 in points
        var info = PdfInfoService.Read(doc, wasEncrypted: false);

        Assert.True(info.UniformSize);
        Assert.Contains("A4", info.PageSize);
        Assert.Contains("Portrait", info.PageSize);
    }

    [Fact]
    public void A4Landscape_SwapsOrientationLabel()
    {
        using var doc = BuildDoc((842, 595)); // A4 rotated
        var info = PdfInfoService.Read(doc, wasEncrypted: false);

        Assert.Contains("A4", info.PageSize);
        Assert.Contains("Landscape", info.PageSize);
    }

    [Fact]
    public void UsLetter_IsRecognizedByName()
    {
        using var doc = BuildDoc((612, 792)); // US Letter in points
        var info = PdfInfoService.Read(doc, wasEncrypted: false);

        Assert.Contains("Letter", info.PageSize);
        Assert.Contains("Portrait", info.PageSize);
    }

    [Fact]
    public void UnrecognizedSize_FallsBackToRawDimensions()
    {
        using var doc = BuildDoc((300, 900));
        var info = PdfInfoService.Read(doc, wasEncrypted: false);

        Assert.DoesNotContain("(", info.PageSize);
        Assert.Contains("mm", info.PageSize);
        Assert.Contains("Portrait", info.PageSize);
    }

    [Fact]
    public void MixedPageSizes_ReportsVariesByPage()
    {
        using var doc = BuildDoc((595, 842), (612, 792));
        var info = PdfInfoService.Read(doc, wasEncrypted: false);

        Assert.False(info.UniformSize);
        Assert.Equal("varies by page", info.PageSize);
    }

    [Fact]
    public void WasEncryptedFlag_PassesThroughVerbatim()
    {
        using var doc = BuildDoc((595, 842));

        Assert.True(PdfInfoService.Read(doc, wasEncrypted: true).Encrypted);
        Assert.False(PdfInfoService.Read(doc, wasEncrypted: false).Encrypted);
    }

    [Fact]
    public void PageCount_MatchesDocument()
    {
        using var doc = BuildDoc((595, 842), (595, 842), (595, 842));
        Assert.Equal(3, PdfInfoService.Read(doc, wasEncrypted: false).PageCount);
    }

    [Fact]
    public void Permissions_DefaultToAllAllowed_OnAnUnprotectedDocument()
    {
        using var doc = BuildDoc((595, 842));
        var info = PdfInfoService.Read(doc, wasEncrypted: false);

        Assert.NotEmpty(info.Permissions);
        Assert.All(info.Permissions, p => Assert.True(p.Allowed));
    }
}
