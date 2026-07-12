namespace PDFStudioTests.TestSupport;

/// <summary>A fresh, uniquely-named directory under the OS temp folder, deleted on dispose.</summary>
internal sealed class TempDirectory : IDisposable
{
    public string Path { get; }

    public TempDirectory()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"pdfstudio_tests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path);
    }

    /// <summary>Builds a path for <paramref name="fileName"/> inside this directory (does not create the file).</summary>
    public string File(string fileName) => System.IO.Path.Combine(Path, fileName);

    public void Dispose()
    {
        try { Directory.Delete(Path, recursive: true); }
        catch { /* best-effort cleanup */ }
    }
}
