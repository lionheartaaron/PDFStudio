using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;

namespace PdfStudio.Gui.Views.Dialogs;

/// <summary>
/// One-time first-run prompt. Offers to seed the editor with the bundled example
/// document or start on a blank page. Returns <c>true</c> when the user picks the example.
/// </summary>
public partial class WelcomeDialog : Window
{
    public WelcomeDialog() => AvaloniaXamlLoader.Load(this);

    private void OnLoadExample(object? sender, RoutedEventArgs e) => Close(true);
    private void OnStartBlank(object? sender, RoutedEventArgs e) => Close(false);

    /// <summary>Shows the dialog modally and resolves to <c>true</c> if the example should be loaded.</summary>
    public static async Task<bool> ShowAsync(Window owner)
    {
        var result = await new WelcomeDialog().ShowDialog<bool?>(owner);
        return result == true;
    }
}
