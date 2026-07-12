using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using PdfSharp.Pdf.IO;
using PdfStudio.Conversion;

namespace PDFStudioTests.Conversion;

public class MarkdownPdfPipelineTests
{
    [Fact]
    public async Task RenderBytesAsync_InjectsFieldsAndMergesSuppressedFirstPage_EntirelyInMemory()
    {
        if (!PdfExporter.IsBrowserInstalled())
        {
            Assert.Skip("Chromium is not installed locally and this test suite does not download " +
                        "it (large, one-time, network-dependent) — run `pdfstudio convert` once to fetch it.");
        }

        // headerFooterOnFirstPage: false exercises PdfExporter's merge-first-page byte path
        // (SuppressOnFirstPage) alongside the default header/footer, which is always shown —
        // and the field marker exercises PdfFormInjector.InjectBytes's non-trivial path. Both
        // are new, disk-free code added for the Author preview and aren't covered elsewhere.
        // (PdfRasterizer.RenderBytes — the other consumer of these bytes — needs a live Avalonia
        // platform to create bitmaps, so it isn't exercised by this headless test process.)
        var markdown = """
            ---
            headerFooterOnFirstPage: false
            ---
            # Author Preview Smoke Test

            [[text: full_name]]

            Second paragraph so the document has real body content.
            """;

        var (pdf, form) = await MarkdownPdfPipeline.RenderBytesAsync(markdown, "smoke-test");

        Assert.True(pdf.Length > 0);
        Assert.Equal(1, form.Fields);
        Assert.Empty(form.Missing);

        using var doc = PdfReader.Open(new MemoryStream(pdf), PdfDocumentOpenMode.Import);
        Assert.True(doc.PageCount >= 1);
    }

    [Fact]
    public async Task RenderBytesAsync_WaitsForCdnFontsAndMermaid_WithoutHanging()
    {
        if (!PdfExporter.IsBrowserInstalled())
        {
            Assert.Skip("Chromium is not installed locally and this test suite does not download " +
                        "it (large, one-time, network-dependent) — run `pdfstudio convert` once to fetch it.");
        }

        // Exercises the two things that load *after* the page's `load` event and must be waited
        // for explicitly now that navigation no longer uses Networkidle0 (see PdfExporter):
        // a font-area switches to Merriweather, a CDN (non-bundled) Google Font, and a mermaid
        // fence needs its ESM module to run. If the combined WaitForFunctionAsync predicate were
        // wrong, this would either hang until its 20s timeout or (worse) silently succeed having
        // captured the page too early.
        var markdown = """
            # CDN Font + Diagram Smoke Test

            <!--pdfstudio:font name="Merriweather" src="google" cat="serif"-->
            This paragraph is set in a CDN-hosted serif font, not a bundled one.
            <!--pdfstudio:font end-->

            ```mermaid
            graph TD
              A[Start] --> B[End]
            ```
            """;

        var (pdf, _) = await MarkdownPdfPipeline.RenderBytesAsync(markdown, "smoke-test");

        Assert.True(pdf.Length > 0);
        using var doc = PdfReader.Open(new MemoryStream(pdf), PdfDocumentOpenMode.Import);
        Assert.True(doc.PageCount >= 1);
    }

    [Fact]
    public void MermaidModule_MirrorsActorsSoLifelinesTerminateInABoxRatherThanRunningOpenEnded()
    {
        // Regression guard for a real rendering bug: mirrorActors was previously set to false,
        // which stops mermaid drawing the closing actor boxes at the bottom of a sequence
        // diagram — lifelines just ran to the edge of the page instead of terminating cleanly,
        // instead of the top+bottom boxed look mermaid renders by default. Cheap config check;
        // no browser needed.
        var html = HtmlTemplate.Build("<pre class=\"mermaid\">sequenceDiagram\nA->>B: hi</pre>", "t", DocumentStyle.DefaultBlue);
        Assert.Contains("mirrorActors: true", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RenderBytesAsync_GrowsSequenceDiagramViewBoxToFitMeasuredContent()
    {
        if (!PdfExporter.IsBrowserInstalled())
        {
            Assert.Skip("Chromium is not installed locally and this test suite does not download " +
                        "it (large, one-time, network-dependent) — run `pdfstudio convert` once to fetch it.");
        }

        // Regression coverage for HtmlTemplate.fitViewBoxToContent(): even with mirrorActors
        // restored (see the test above), mermaid can still report a viewBox a little short of
        // what it actually draws — box groupings + alt/loop fragments + a long trailing note is
        // enough to reproduce a few pixels of shortfall. This captures the in-page trace
        // (forwarded to Debug.WriteLine by PdfExporter) to confirm the fix measured the real
        // content and grew the viewBox to fully contain it, rather than just not crashing.
        var markdown = """
            ```mermaid
            sequenceDiagram
                box Purple Team A
                participant A as Alice
                participant B as Bob
                end
                box Blue Team B
                participant C as Carol
                participant D as Dave
                end
                A->>B: request
                activate B
                alt success
                    B->>C: forward
                    activate C
                    C->>D: forward
                    activate D
                    loop retry
                        D-->>C: ack
                    end
                    deactivate D
                else failure
                    B-->>A: error
                end
                deactivate C
                Note over A,D: Long trailing note across every participant, spanning several lines of text to stress height measurement.
            ```
            """;

        var log = new StringBuilder();
        var listener = new TextWriterTraceListener(new StringWriter(log));
        Trace.Listeners.Add(listener);
        try
        {
            var (pdf, _) = await MarkdownPdfPipeline.RenderBytesAsync(markdown, "sequence-clip-repro");
            Assert.True(pdf.Length > 0);
        }
        finally
        {
            Trace.Listeners.Remove(listener);
        }

        var match = Regex.Match(log.ToString(),
            @"grew viewBox height (\d+)→(\d+)px \(measured content bottom at (\d+)px\)");
        Assert.True(match.Success,
            "Expected this diagram to trigger fitViewBoxToContent's growth path — " +
            $"if mermaid stopped under-measuring this shape, pick a repro that still does. Log:\n{log}");

        var (before, after, contentBottom) =
            (int.Parse(match.Groups[1].Value), int.Parse(match.Groups[2].Value), int.Parse(match.Groups[3].Value));

        Assert.True(after > before, "viewBox should have grown from its original (too-short) height.");
        Assert.True(after >= contentBottom, "grown viewBox must fully contain the measured content, or it still clips.");
    }
}
