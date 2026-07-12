using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace PdfStudio.Gui.Services;

/// <summary>
/// Thin wrapper over Avalonia's <see cref="IStorageProvider"/> that returns plain local
/// file-system paths (what the reused PDF services expect). The owning <see cref="TopLevel"/>
/// is registered once by the main window.
/// </summary>
public static class FilePicker
{
    public static TopLevel? Owner { get; set; }

    public static readonly FilePickerFileType Pdf = new("PDF documents")
    { Patterns = ["*.pdf"], AppleUniformTypeIdentifiers = ["com.adobe.pdf"], MimeTypes = ["application/pdf"] };

    public static readonly FilePickerFileType Markdown = new("Markdown")
    { Patterns = ["*.md", "*.markdown", "*.mdown", "*.mkd", "*.mdwn"], MimeTypes = ["text/markdown"] };

    public static readonly FilePickerFileType Images = new("Images")
    { Patterns = ["*.png", "*.jpg", "*.jpeg", "*.gif", "*.bmp", "*.webp", "*.ico"], MimeTypes = ["image/*"] };

    public static readonly FilePickerFileType Certificates = new("Certificates (PFX / PKCS#12)")
    { Patterns = ["*.pfx", "*.p12"], MimeTypes = ["application/x-pkcs12"] };

    public static readonly FilePickerFileType Sources = new("Sources (PDF, images, Markdown)")
    {
        Patterns = ["*.pdf", "*.png", "*.jpg", "*.jpeg", "*.gif", "*.bmp", "*.webp", "*.ico",
                    "*.md", "*.markdown", "*.mdown", "*.mkd", "*.mdwn"],
    };

    public static async Task<string?> OpenFileAsync(string title, params FilePickerFileType[] types)
    {
        if (Owner is null) return null;
        var files = await Owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            FileTypeFilter = types.Length > 0 ? types : null,
        });
        return files.Count > 0 ? files[0].TryGetLocalPath() : null;
    }

    public static async Task<IReadOnlyList<string>> OpenFilesAsync(string title, params FilePickerFileType[] types)
    {
        if (Owner is null) return [];
        var files = await Owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = true,
            FileTypeFilter = types.Length > 0 ? types : null,
        });
        return files.Select(f => f.TryGetLocalPath()).Where(p => p is not null).Cast<string>().ToArray();
    }

    public static async Task<string?> OpenFolderAsync(string title)
    {
        if (Owner is null) return null;
        var folders = await Owner.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
        });
        return folders.Count > 0 ? folders[0].TryGetLocalPath() : null;
    }

    public static async Task<string?> SaveFileAsync(
        string title, string suggestedName, FilePickerFileType type, string defaultExtension)
    {
        if (Owner is null) return null;
        var file = await Owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = suggestedName,
            DefaultExtension = defaultExtension,
            FileTypeChoices = [type],
            ShowOverwritePrompt = true,
        });
        return file?.TryGetLocalPath();
    }
}
