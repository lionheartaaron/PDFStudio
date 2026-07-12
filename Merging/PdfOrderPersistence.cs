using System.Text.Json;

namespace PdfStudio.Merging;

/// <summary>
/// Persists and loads a chosen PDF merge order for a folder.
/// </summary>
public static class PdfOrderPersistence
{
    private record OrderCache(string[] FileNames, DateTime SavedAt);

    private const string CacheFileName = ".pdfstudio-order.json";

    /// <summary>
    /// Saves the ordered file list to a JSON cache file in the source folder.
    /// </summary>
    public static void SaveOrder(string sourceFolder, IEnumerable<string> orderedFiles)
    {
        try
        {
            var fileNames = orderedFiles.Select(Path.GetFileName).ToArray();
            var cache = new OrderCache(fileNames!, DateTime.UtcNow);

            var cachePath = Path.Combine(sourceFolder, CacheFileName);
            var json = JsonSerializer.Serialize(cache, new JsonSerializerOptions
            {
                WriteIndented = true
            });

            File.WriteAllText(cachePath, json);
        }
        catch
        {
            // Silently fail - caching is not critical.
        }
    }

    /// <summary>
    /// Attempts to load a previously saved order and reorder the current files accordingly.
    /// </summary>
    /// <param name="sourceFolder">The source folder containing PDFs.</param>
    /// <param name="currentFiles">Current PDF files in the folder.</param>
    /// <returns>Reordered files if the cache is valid; otherwise null.</returns>
    public static string[]? TryLoadOrder(string sourceFolder, string[] currentFiles)
    {
        try
        {
            var cachePath = Path.Combine(sourceFolder, CacheFileName);

            if (!File.Exists(cachePath))
                return null;

            var json = File.ReadAllText(cachePath);
            var cache = JsonSerializer.Deserialize<OrderCache>(json);

            if (cache is null)
                return null;

            // Compare current vs cached file names.
            var currentFileNames = currentFiles.Select(Path.GetFileName).ToHashSet();
            var cachedFileNames = cache.FileNames.ToHashSet();

            // If files have changed (added, removed, or renamed) the cache is stale.
            if (!currentFileNames.SetEquals(cachedFileNames))
                return null;

            // Reorder current files based on the cached order.
            var fileDict = currentFiles.ToDictionary(f => Path.GetFileName(f)!);
            var orderedFiles = cache.FileNames
                .Where(fileDict.ContainsKey)
                .Select(name => fileDict[name])
                .ToArray();

            return orderedFiles.Length == currentFiles.Length ? orderedFiles : null;
        }
        catch
        {
            return null;
        }
    }
}
