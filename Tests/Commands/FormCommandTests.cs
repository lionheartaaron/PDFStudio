using PdfSharp.Pdf.IO;
using PdfStudio.Commands;
using PdfStudio.Pdf.Forms;
using PDFStudioTests.TestSupport;

namespace PDFStudioTests.Commands;

public class FormCommandTests
{
    [Fact]
    public void List_ShowsEveryField()
    {
        using var dir = new TempDirectory();
        var input = PdfFixtures.CreateFormPdf(dir.File("form.pdf"));
        using var console = new ConsoleCapture();

        int code = FormCommand.RunAsync(["list", input, "-y"]);

        Assert.Equal(0, code);
        Assert.Contains("FullName", console.Output);
        Assert.Contains("Agree", console.Output);
        Assert.Contains("Plan", console.Output);
    }

    [Fact]
    public void List_NoFormFields_SaysSo()
    {
        using var dir = new TempDirectory();
        var input = PdfFixtures.CreatePlainPdf(dir.File("plain.pdf"), pageCount: 1);
        using var console = new ConsoleCapture();

        int code = FormCommand.RunAsync([input, "-y"]);

        Assert.Equal(0, code);
        Assert.Contains("no form fields", console.Output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Fill_SetsValuesViaRepeatedSetFlag()
    {
        using var dir = new TempDirectory();
        var input = PdfFixtures.CreateFormPdf(dir.File("form.pdf"));
        var output = dir.File("filled.pdf");
        using var console = new ConsoleCapture();

        int code = FormCommand.RunAsync(
            ["fill", input, "--set", "FullName=Aaron Lionheart", "--set", "Agree=Yes",
             "--set", "Plan=Premium", "-o", output, "-y"]);

        Assert.Equal(0, code);
        using var doc = PdfReader.Open(output, PdfDocumentOpenMode.Import);
        var fields = PdfFormService.List(doc).ToDictionary(f => f.Name);
        Assert.Equal("Aaron Lionheart", fields["FullName"].Value);
        Assert.Equal("Yes", fields["Agree"].Value);
        Assert.Equal("Premium", fields["Plan"].Value);
    }

    [Fact]
    public void Fill_FromJsonDataFile()
    {
        using var dir = new TempDirectory();
        var input = PdfFixtures.CreateFormPdf(dir.File("form.pdf"));
        var dataFile = dir.File("values.json");
        File.WriteAllText(dataFile, """{"FullName":"Jane Doe","Agree":true,"Plan":"Standard"}""");
        var output = dir.File("filled.pdf");
        using var console = new ConsoleCapture();

        int code = FormCommand.RunAsync(["fill", input, "--data", dataFile, "-o", output, "-y"]);

        Assert.Equal(0, code);
        using var doc = PdfReader.Open(output, PdfDocumentOpenMode.Import);
        var fields = PdfFormService.List(doc).ToDictionary(f => f.Name);
        Assert.Equal("Jane Doe", fields["FullName"].Value);
        Assert.Equal("Yes", fields["Agree"].Value);
        Assert.Equal("Standard", fields["Plan"].Value);
    }

    [Fact]
    public void Fill_AlsoFlatten_BurnsInValues()
    {
        using var dir = new TempDirectory();
        var input = PdfFixtures.CreateFormPdf(dir.File("form.pdf"));
        var output = dir.File("filled.pdf");
        using var console = new ConsoleCapture();

        int code = FormCommand.RunAsync(
            ["fill", input, "--set", "FullName=Aaron", "--flatten", "-o", output, "-y"]);

        Assert.Equal(0, code);
        using var doc = PdfReader.Open(output, PdfDocumentOpenMode.Import);
        Assert.False(PdfFormService.HasForm(doc));
    }

    [Fact]
    public void Fill_UnknownFieldName_ReturnsOne()
    {
        using var dir = new TempDirectory();
        var input = PdfFixtures.CreateFormPdf(dir.File("form.pdf"));
        using var console = new ConsoleCapture();

        int code = FormCommand.RunAsync(["fill", input, "--set", "NoSuchField=x", "-y"]);

        Assert.Equal(1, code);
        Assert.Contains("No such field", console.Output);
    }

    [Fact]
    public void Fill_NoValuesGiven_NonInteractive_ReturnsOne()
    {
        using var dir = new TempDirectory();
        var input = PdfFixtures.CreateFormPdf(dir.File("form.pdf"));
        using var console = new ConsoleCapture();

        int code = FormCommand.RunAsync(["fill", input, "-y"]);

        Assert.Equal(1, code);
    }

    [Fact]
    public void Flatten_RemovesTheForm()
    {
        using var dir = new TempDirectory();
        var input = PdfFixtures.CreateFormPdf(dir.File("form.pdf"));
        var output = dir.File("flattened.pdf");
        using var console = new ConsoleCapture();

        int code = FormCommand.RunAsync(["flatten", input, "-o", output, "-y"]);

        Assert.Equal(0, code);
        using var doc = PdfReader.Open(output, PdfDocumentOpenMode.Import);
        Assert.False(PdfFormService.HasForm(doc));
    }

    [Fact]
    public void Flatten_NoFormFields_ReturnsOne()
    {
        using var dir = new TempDirectory();
        var input = PdfFixtures.CreatePlainPdf(dir.File("plain.pdf"), pageCount: 1);
        using var console = new ConsoleCapture();

        int code = FormCommand.RunAsync(["flatten", input, "-y"]);

        Assert.Equal(1, code);
    }

    [Fact]
    public void Add_CreatesFieldsFromJsonSpec()
    {
        using var dir = new TempDirectory();
        var input = PdfFixtures.CreatePlainPdf(dir.File("plain.pdf"), pageCount: 1);
        var specFile = dir.File("fields.json");
        File.WriteAllText(specFile, """
            [ { "type": "text", "name": "Notes", "page": 1, "rect": [50, 400, 200, 40] } ]
            """);
        var output = dir.File("out.pdf");
        using var console = new ConsoleCapture();

        int code = FormCommand.RunAsync(["add", input, "--from", specFile, "-o", output, "-y"]);

        Assert.Equal(0, code);
        using var doc = PdfReader.Open(output, PdfDocumentOpenMode.Import);
        var fields = PdfFormService.List(doc);
        Assert.Contains(fields, f => f.Name == "Notes" && f.Kind == FormFieldKind.Text);
    }

    [Fact]
    public void Add_MissingFromArgument_ReturnsOne()
    {
        using var dir = new TempDirectory();
        var input = PdfFixtures.CreatePlainPdf(dir.File("plain.pdf"), pageCount: 1);
        using var console = new ConsoleCapture();

        int code = FormCommand.RunAsync(["add", input, "-y"]);

        Assert.Equal(1, code);
    }
}
