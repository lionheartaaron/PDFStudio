using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;

namespace PdfStudio.Merging;

/// <summary>
/// Service for merging PDF files with metadata removal.
/// </summary>
public class PdfMergeService
{
    /// <summary>
    /// Merges the given PDF files into a single document with metadata removed.
    /// </summary>
    /// <param name="outputPath">Path for the merged output PDF.</param>
    /// <param name="orderedFiles">Ordered list of PDF files to merge.</param>
    /// <returns>Number of PDFs merged.</returns>
    /// <exception cref="InvalidOperationException">Thrown when no PDF files are supplied or a file cannot be read.</exception>
    public int Merge(string outputPath, IReadOnlyList<string> orderedFiles)
    {
        if (orderedFiles is null || orderedFiles.Count == 0)
            throw new InvalidOperationException("No PDF files supplied to merge.");

        using var outputDocument = new PdfDocument();

        foreach (var pdfFile in orderedFiles)
        {
            try
            {
                using var inputDocument = PdfReader.Open(pdfFile, PdfDocumentOpenMode.Import);

                for (int i = 0; i < inputDocument.PageCount; i++)
                {
                    outputDocument.AddPage(inputDocument.Pages[i]);
                }
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException(
                    $"Failed to merge PDF: {Path.GetFileName(pdfFile)} ({ex.Message})", ex);
            }
        }

        RemoveMetadata(outputDocument);
        outputDocument.Save(outputPath);

        return orderedFiles.Count;
    }

    /// <summary>
    /// Gets the list of PDF files from a folder, sorted alphabetically.
    /// </summary>
    /// <param name="sourceFolder">Path to the folder containing PDF files.</param>
    /// <exception cref="DirectoryNotFoundException">Thrown when the source folder doesn't exist.</exception>
    /// <exception cref="InvalidOperationException">Thrown when no PDF files are found.</exception>
    public static string[] GetPdfFiles(string sourceFolder)
    {
        if (!Directory.Exists(sourceFolder))
        {
            throw new DirectoryNotFoundException($"Source folder not found: {sourceFolder}");
        }

        var pdfFiles = Directory.GetFiles(sourceFolder, "*.pdf", SearchOption.TopDirectoryOnly)
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (pdfFiles.Length == 0)
        {
            throw new InvalidOperationException($"No PDF files found in folder: {sourceFolder}");
        }

        return pdfFiles;
    }

    /// <summary>
    /// Removes all writable metadata from the PDF document.
    /// </summary>
    private static void RemoveMetadata(PdfDocument pdfDocument)
    {
        pdfDocument.Info.Title = string.Empty;
        pdfDocument.Info.Author = string.Empty;
        pdfDocument.Info.Subject = string.Empty;
        pdfDocument.Info.Keywords = string.Empty;
        pdfDocument.Info.Creator = string.Empty;
        // Producer is read-only in PdfSharp
        pdfDocument.Info.CreationDate = DateTime.MinValue;
        pdfDocument.Info.ModificationDate = DateTime.MinValue;
    }
}
