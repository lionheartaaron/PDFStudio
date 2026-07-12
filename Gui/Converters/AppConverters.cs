using System.IO;
using Avalonia.Data.Converters;

namespace PdfStudio.Gui.Converters;

/// <summary>Small reusable value converters referenced from XAML via <c>x:Static</c>.</summary>
public static class AppConverters
{
    /// <summary>Maps a full path to just its file name (for compact list rows).</summary>
    public static readonly FuncValueConverter<string?, string?> FileName =
        new(p => string.IsNullOrEmpty(p) ? p : Path.GetFileName(p));
}
