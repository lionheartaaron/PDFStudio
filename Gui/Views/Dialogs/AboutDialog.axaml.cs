using System.Reflection;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;

namespace PdfStudio.Gui.Views.Dialogs;

/// <summary>
/// The Help menu's "About PDFStudio" entry: what the project is for and how it was built,
/// condensed from README.md, plus links back to the README, the repo and the author.
/// </summary>
public partial class AboutDialog : Window
{
    public AboutDialog()
    {
        AvaloniaXamlLoader.Load(this);
        // <Version> in PDFStudio.csproj flows into this at build time (AssemblyInformationalVersionAttribute),
        // so the dialog never drifts from the project file.
        string version = Assembly.GetExecutingAssembly()
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "dev";
        this.FindControl<TextBlock>("VersionText")!.Text = $"v{version}";
    }

    private void OnClose(object? sender, RoutedEventArgs e) => Close();

    public static Task ShowAsync(Window owner) => new AboutDialog().ShowDialog(owner);
}
