using PdfSharp.Pdf;

namespace PdfStudio.Pdf;

/// <summary>
/// Best-effort size optimization. PdfSharp can flate-compress content streams and
/// drop unused/duplicate objects on save, but it does NOT downsample or re-encode
/// embedded images — so gains on image-heavy PDFs are usually small. Callers should
/// present the result honestly.
/// </summary>
public static class PdfOptimizeService
{
    public static (long Before, long After) Optimize(string inputPath, PdfDocument doc, string outputPath)
    {
        long before = new FileInfo(inputPath).Length;

        doc.Options.NoCompression = false;
        doc.Options.CompressContentStreams = true;
        doc.Options.FlateEncodeMode = PdfFlateEncodeMode.BestCompression;

        doc.Save(outputPath);

        long after = new FileInfo(outputPath).Length;
        return (before, after);
    }
}
