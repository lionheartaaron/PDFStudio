using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;

namespace PdfStudio.Gui.Views.Dialogs;

/// <summary>
/// A minimal "discard unsaved changes?" confirmation, shown before an action (New, Open, Load
/// Example) would overwrite an edited buffer. Returns <c>true</c> only when the user explicitly
/// chooses Discard; closing the window any other way is treated as Cancel.
/// </summary>
public partial class ConfirmDiscardDialog : Window
{
    public ConfirmDiscardDialog() => AvaloniaXamlLoader.Load(this);

    private void OnCancel(object? sender, RoutedEventArgs e) => Close(false);
    private void OnDiscard(object? sender, RoutedEventArgs e) => Close(true);

    /// <summary>Shows the prompt modally. Resolves to <c>true</c> if the user chose to discard.</summary>
    public static Task<bool> ShowAsync(Window owner) =>
        new ConfirmDiscardDialog().ShowDialog<bool>(owner);
}
