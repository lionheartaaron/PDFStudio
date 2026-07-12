using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using PdfStudio.Gui.Services;
using PdfStudio.Gui.ViewModels;
using PdfStudio.Gui.Views.Dialogs;

namespace PdfStudio.Gui.Views;

public partial class MainWindow : Window
{
    /// <summary>A PDF to open as soon as the window is up — passed on the command line.</summary>
    private readonly string? _initialPdf;

    public MainWindow() : this(null) { }

    public MainWindow(string? initialPdf)
    {
        InitializeComponent();
        _initialPdf = initialPdf;

        // Register this window as the owner for file dialogs opened from view models.
        FilePicker.Owner = this;
        Opened += OnOpened;

        // Dropping a PDF anywhere on the window opens it — the Acrobat-style "just drag it in".
        AddHandler(DragDrop.DropEvent, OnDrop);
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
    }

    private async void OnOpened(object? sender, EventArgs e)
    {
        // A file passed on the command line takes precedence over the first-run greeting: the user
        // launched us to open something, not to be welcomed.
        if (_initialPdf is not null && DataContext is MainWindowViewModel fileVm)
        {
            await fileVm.OpenPdfAsync(_initialPdf);
            return;
        }

        // On the very first launch, offer to load the example document or start blank.
        if (App.Settings.HasSeenWelcome) return;

        // Persist immediately so a crash or force-quit doesn't re-prompt next time.
        App.Settings.HasSeenWelcome = true;
        App.Settings.Save();

        var loadExample = await WelcomeDialog.ShowAsync(this);
        if (loadExample && DataContext is MainWindowViewModel vm)
            vm.Author.LoadExampleCommand.Execute(null);
    }

    private static void OnDragOver(object? sender, DragEventArgs e) =>
        e.DragEffects = e.DataTransfer.Contains(DataFormat.File)
            ? DragDropEffects.Copy
            : DragDropEffects.None;

    private async void OnDrop(object? sender, DragEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm) return;

        var file = e.DataTransfer?.TryGetFiles()?
            .Select(f => f.TryGetLocalPath())
            .FirstOrDefault(p => p is not null && p.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase));

        if (file is not null) await vm.OpenPdfAsync(file);
    }

    protected override void OnClosed(EventArgs e)
    {
        App.Settings.Save();
        base.OnClosed(e);
    }
}
