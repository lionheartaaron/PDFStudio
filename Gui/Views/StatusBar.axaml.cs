using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace PdfStudio.Gui.Views;

/// <summary>
/// The shared status line shown at the bottom of every tab. It carries no state of its own —
/// it inherits the owning tab's <see cref="ViewModels.TabViewModelBase"/> as its DataContext.
/// </summary>
public partial class StatusBar : UserControl
{
    public StatusBar() => AvaloniaXamlLoader.Load(this);
}
