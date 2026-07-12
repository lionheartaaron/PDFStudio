using Avalonia.Collections;
using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using PdfStudio.Conversion;
using PdfStudio.Gui.Mvvm;
using PdfStudio.Gui.Services;
using PdfStudio.Gui.Views.Dialogs;

namespace PdfStudio.Gui.ViewModels;

/// <summary>
/// The Author tab: a Markdown editor whose right-hand pane shows the *actual* rendered PDF.
/// After you stop typing, the document is re-rendered through the real convert pipeline
/// (Chromium) and the resulting PDF pages are rasterised into the preview — true WYSIWYG.
/// </summary>
public sealed class AuthorViewModel : TabViewModelBase
{
    private readonly DispatcherTimer _debounce;
    private bool _rendering;
    private bool _pending;

    public AuthorViewModel()
    {
        _debounce = new DispatcherTimer { Interval = DebounceInterval };
        _debounce.Tick += (_, _) => { _debounce.Stop(); _ = RenderAsync(); };

        RenderNowCommand = new AsyncRelayCommand(RenderAsync, () => !_rendering);
        OpenCommand = new AsyncRelayCommand(OpenAsync);
        SaveMarkdownCommand = new AsyncRelayCommand(SaveMarkdownAsync);
        SaveAsCommand = new AsyncRelayCommand(SaveAsAsync);
        ExportPdfCommand = new AsyncRelayCommand(ExportPdfAsync);
        EditHeaderFooterCommand = new AsyncRelayCommand(EditHeaderFooterAsync);
        EditMetadataCommand = new AsyncRelayCommand(EditMetadataAsync);
        EditStyleCommand = new AsyncRelayCommand(EditStyleAsync);
        ConfigureSigningCommand = new AsyncRelayCommand(ConfigureSigningAsync);
        NewCommand = new AsyncRelayCommand(NewDocumentAsync);
        LoadExampleCommand = new AsyncRelayCommand(LoadExampleAsync);

        // Start on a blank canvas. The example document is one click away
        // (Help → Load Example, the toolbar, or the first-run welcome prompt).
        _markdownText = string.Empty;
        PreviewStatus = "Blank document — start typing, or load the example from the menu.";
    }

    // ── Editor ───────────────────────────────────────────────────────────────────

    private string _markdownText;
    public string MarkdownText
    {
        get => _markdownText;
        set
        {
            if (!SetProperty(ref _markdownText, value)) return;
            IsDirty = true;
            if (App.Settings.AutoPreview) RestartDebounce();
        }
    }

    private bool _isDirty;
    public bool IsDirty { get => _isDirty; set => SetProperty(ref _isDirty, value, nameof(IsDirty), nameof(WindowTitle)); }

    private bool _wordWrap = App.Settings.AuthorWordWrap;
    /// <summary>Soft-wrap long editor lines instead of scrolling horizontally. Persisted so the
    /// choice sticks across sessions; bound by the editor, the View menu and the toolbar toggle.</summary>
    public bool WordWrap
    {
        get => _wordWrap;
        set
        {
            if (!SetProperty(ref _wordWrap, value)) return;
            App.Settings.AuthorWordWrap = value;
            App.Settings.Save();
        }
    }

    private string? _currentFile;
    public string? CurrentFile
    {
        get => _currentFile;
        set => SetProperty(ref _currentFile, value, nameof(CurrentFile), nameof(FileLabel), nameof(WindowTitle));
    }
    public string FileLabel => CurrentFile is null ? "Untitled.md" : Path.GetFileName(CurrentFile);

    /// <summary>The main-window title: the app name plus the current document and a dirty marker.</summary>
    public string WindowTitle => $"PDFStudio — {FileLabel}{(IsDirty ? " ●" : "")}";

    /// <summary>Opens the New-Document dialog (searchable template gallery + style picker) and,
    /// once the user picks, loads the composed starter document into a fresh, unsaved buffer.
    /// Clears the file path so the next Save asks where to write rather than overwriting the
    /// previously-open file. An edited buffer is guarded by a discard prompt first.</summary>
    private async Task NewDocumentAsync()
    {
        if (Owner is not { } owner) return;
        if (!await ConfirmDiscardAsync()) return;

        var result = await NewDocumentDialog.ShowAsync(owner);
        if (result is null) return;

        CurrentFile = null;
        MarkdownText = result.Markdown;   // setter marks the buffer dirty…
        IsDirty = false;                  // …but a fresh template is a clean starting point.
        SetStatus($"New document · {result.StyleName}.", StatusKind.Success);
        await RenderAsync();
    }

    /// <summary>Loads the bundled example document into a fresh, unsaved buffer and renders it.
    /// Invoked from the first-run welcome prompt, the Help menu and the toolbar.</summary>
    private async Task LoadExampleAsync()
    {
        if (!await ConfirmDiscardAsync()) return;
        CurrentFile = null;
        MarkdownText = SampleMarkdown;
        IsDirty = false;
        SetStatus("Loaded the example document.", StatusKind.Success);
        await RenderAsync();
    }

    /// <summary>Guards an action that would discard the current buffer: returns <c>true</c> when
    /// it's safe to proceed (nothing unsaved, or the user confirmed the discard prompt).</summary>
    private async Task<bool> ConfirmDiscardAsync()
    {
        if (!IsDirty) return true;
        if (Owner is not { } owner) return true; // no window to prompt on — don't block the action
        return await ConfirmDiscardDialog.ShowAsync(owner);
    }

    // ── Preview ──────────────────────────────────────────────────────────────────

    public AvaloniaList<Bitmap> PreviewPages { get; } = [];

    private string _previewStatus = "";
    public string PreviewStatus { get => _previewStatus; set => SetProperty(ref _previewStatus, value); }

    private bool _isRendering;
    public bool IsRendering { get => _isRendering; private set => SetProperty(ref _isRendering, value); }

    private double _zoom = 1.0;
    public double Zoom
    {
        get => _zoom;
        set => SetProperty(ref _zoom, Math.Clamp(value, 0.25, 3.0), nameof(Zoom), nameof(PageWidth));
    }
    /// <summary>On-screen width of a rendered page, driven by <see cref="Zoom"/>.</summary>
    public double PageWidth => 720 * _zoom;

    public RelayCommand ZoomInCommand => new(() => Zoom += 0.15);
    public RelayCommand ZoomOutCommand => new(() => Zoom -= 0.15);

    // ── Commands ─────────────────────────────────────────────────────────────────

    public AsyncRelayCommand RenderNowCommand { get; }
    public AsyncRelayCommand OpenCommand { get; }
    public AsyncRelayCommand SaveMarkdownCommand { get; }
    public AsyncRelayCommand SaveAsCommand { get; }
    public AsyncRelayCommand ExportPdfCommand { get; }
    public AsyncRelayCommand EditHeaderFooterCommand { get; }
    public AsyncRelayCommand EditMetadataCommand { get; }
    public AsyncRelayCommand EditStyleCommand { get; }
    public AsyncRelayCommand ConfigureSigningCommand { get; }
    public AsyncRelayCommand NewCommand { get; }
    public AsyncRelayCommand LoadExampleCommand { get; }

    // ── Digital signature ────────────────────────────────────────────────────────
    // Configured up front, applied at export: a signature covers the finished bytes, so it can
    // only be the last thing that happens to the document.

    private SignDialog.Result? _signing;

    /// <summary>True when the next export will be digitally signed.</summary>
    public bool WillSign => _signing is not null;

    /// <summary>How the signing state reads in the toolbar and the export dialog.</summary>
    public string SigningLabel => _signing is null
        ? "Not signed"
        : $"Will be signed by {_signing.SignerName}";

    /// <summary>True when the document has a <c>[[sign: …]]</c> block for the signature to land in.</summary>
    public bool HasSignatureBlock => FieldMarkers.HasSignature(MarkdownText);

    /// <summary>
    /// Sets up (or clears) the digital signature applied on export. Signing and password
    /// protection are mutually exclusive — encrypting would rewrite the bytes the signature
    /// covers — so turning one on turns the other off.
    /// </summary>
    private async Task ConfigureSigningAsync()
    {
        if (Owner is not { } owner) return;

        var result = await SignDialog.ShowAsync(
            owner,
            HasSignatureBlock,
            _signing?.SignatureImage,
            SigningIdentityStore.SuggestName(ReadFrontmatter().Author));

        if (result is null) return;

        _signing = result;
        OnPropertyChanged(nameof(WillSign));
        OnPropertyChanged(nameof(SigningLabel));

        SetStatus(
            result.SelfSigned
                ? $"Will be signed by {result.SignerName} on export (self-signed — readers see \"not trusted\")."
                : $"Will be signed by {result.SignerName} on export.",
            StatusKind.Success);
    }

    private static TimeSpan DebounceInterval =>
        TimeSpan.FromSeconds(Math.Clamp(App.Settings.PreviewDebounceSeconds, 0.5, 30));

    private void RestartDebounce()
    {
        _debounce.Stop();
        _debounce.Interval = DebounceInterval;
        _debounce.Start();
    }

    private async Task RenderAsync()
    {
        // Cancel any timer left armed by the MarkdownText assignment that usually precedes a
        // direct RenderAsync() call (Open/New/Load Example, the frontmatter dialogs — each sets
        // MarkdownText, which arms a fresh debounce window, then renders immediately). Without
        // this, that leftover timer fires on its own schedule a few seconds later and re-renders
        // the still-unchanged document — which reads as "focusing the editor triggers a render",
        // since focusing it to start typing is usually the next thing a user does after loading
        // a document. Whatever is about to render below always reflects the latest MarkdownText,
        // so a still-pending "render later" plan is redundant, not lost.
        _debounce.Stop();

        if (_rendering) { _pending = true; return; }
        _rendering = true;
        IsRendering = true;
        RenderNowCommand.RaiseCanExecuteChanged();
        try
        {
            _pending = false;
            var markdown = MarkdownText;
            if (string.IsNullOrWhiteSpace(markdown))
            {
                PreviewPages.Clear();
                PreviewStatus = "Nothing to preview yet.";
            }
            else
            {
                PreviewStatus = "Rendering…";
                var progress = new Progress<int>(p => PreviewStatus = $"Downloading Chromium… {p}%");

                var (pages, form) = await Task.Run(async () =>
                {
                    var (pdf, injected) = await MarkdownPdfPipeline.RenderBytesAsync(markdown, FileLabel, progress);

                    // Draw widget annotations: the preview is the real PDF, so the form fields in it
                    // are real too, and PDFium leaves them out unless asked.
                    return (PdfRasterizer.RenderBytes(pdf, annotations: true), injected);
                });

                // One batched reset instead of a Clear + N individual Add notifications —
                // AvaloniaList coalesces AddRange into a single CollectionChanged.
                PreviewPages.Clear();
                PreviewPages.AddRange(pages);
                PreviewStatus = Describe(pages.Count, form);
            }
        }
        catch (Exception ex)
        {
            PreviewStatus = $"Preview failed: {ex.Message}";
        }
        finally
        {
            _rendering = false;
            IsRendering = false;
            RenderNowCommand.RaiseCanExecuteChanged();

            // An edit that arrived while this render was in flight gets its own debounce
            // window rather than firing the next render immediately: the pending flag may be
            // stale (set by an earlier pause) while the user has kept typing since, so firing
            // straight away could re-render mid-edit content instead of letting it settle.
            if (_pending) { _pending = false; RestartDebounce(); }
        }
    }

    /// <summary>The preview's one-line summary: pages, the form fields it contains, and any field
    /// whose box the renderer never placed (said out loud rather than quietly dropped).</summary>
    private static string Describe(int pages, FormInjection form)
    {
        string text = $"{pages} page{(pages == 1 ? "" : "s")}";

        if (form.Fields > 0)
            text += $" · {form.Fields} field{(form.Fields == 1 ? "" : "s")}";

        if (form.Missing.Count > 0)
            text += $" · could not place {string.Join(", ", form.Missing)}";

        return text + $" · updated {DateTime.Now:HH:mm:ss}";
    }

    private async Task OpenAsync()
    {
        if (!await ConfirmDiscardAsync()) return;
        var path = await FilePicker.OpenFileAsync("Open Markdown", FilePicker.Markdown);
        if (path is null) return;
        await RunAsync(async () =>
        {
            var text = await File.ReadAllTextAsync(path);
            CurrentFile = path;
            MarkdownText = text;
            IsDirty = false;
            SetStatus($"Opened {Path.GetFileName(path)}", StatusKind.Success);
            await RenderAsync();
        });
    }

    private async Task SaveMarkdownAsync()
    {
        var path = CurrentFile
            ?? await FilePicker.SaveFileAsync("Save Markdown", FileLabel, FilePicker.Markdown, "md");
        if (path is null) return;
        await WriteMarkdownAsync(path);
    }

    /// <summary>Always prompts for a destination, even when the document is already backed by a file.</summary>
    private async Task SaveAsAsync()
    {
        var path = await FilePicker.SaveFileAsync("Save Markdown As", FileLabel, FilePicker.Markdown, "md");
        if (path is null) return;
        await WriteMarkdownAsync(path);
    }

    private Task WriteMarkdownAsync(string path) => RunAsync(async () =>
    {
        await File.WriteAllTextAsync(path, MarkdownText);
        CurrentFile = path;
        IsDirty = false;
        SetStatus($"Saved {Path.GetFileName(path)}", StatusKind.Success);
    });

    // ── Document configuration (frontmatter-backed modals) ────────────────────────

    /// <summary>The window that owns modal dialogs — the app's single main window.</summary>
    private static Window? Owner => FilePicker.Owner as Window;

    /// <summary>Parses the current document's YAML frontmatter (defaults when absent).</summary>
    private DocumentFrontmatter ReadFrontmatter() => FrontmatterService.Parse(MarkdownText).Frontmatter;

    /// <summary>Writes <paramref name="fm"/> back into the document's frontmatter block. Setting
    /// <see cref="MarkdownText"/> flows through to the editor and (re)schedules a preview.</summary>
    private void WriteFrontmatter(DocumentFrontmatter fm) =>
        MarkdownText = FrontmatterService.Write(MarkdownText, fm);

    /// <summary>Configure the running header and footer (stored in frontmatter).</summary>
    private async Task EditHeaderFooterAsync()
    {
        if (Owner is not { } owner) return;
        var updated = await HeaderFooterDialog.ShowAsync(owner, ReadFrontmatter());
        if (updated is null) return;
        WriteFrontmatter(updated);
        SetStatus("Header & footer updated.", StatusKind.Success);
        await RenderAsync();
    }

    /// <summary>Edit the document metadata (stored in frontmatter, written into the exported PDF).</summary>
    private async Task EditMetadataAsync()
    {
        if (Owner is not { } owner) return;
        var updated = await MetadataDialog.ShowAsync(owner, ReadFrontmatter());
        if (updated is null) return;
        WriteFrontmatter(updated);
        SetStatus("Metadata updated.", StatusKind.Success);
        await RenderAsync();
    }

    /// <summary>Choose the document's visual style (stored in frontmatter, read at render time).</summary>
    private async Task EditStyleAsync()
    {
        if (Owner is not { } owner) return;
        var fm = ReadFrontmatter();
        var result = await StylePickerDialog.ShowAsync(owner, fm.Style);
        if (result is null) return;

        // Default Blue is the implicit default — clear the field so an unchanged document keeps
        // a clean, block-free frontmatter (mirrors how header/footer/page defaults are dropped).
        fm.Style = string.Equals(result.StyleName, DocumentStyle.DefaultBlue.Name, StringComparison.OrdinalIgnoreCase)
            ? null
            : result.StyleName;
        WriteFrontmatter(fm);
        SetStatus($"Style: {result.StyleName}", StatusKind.Success);
        await RenderAsync();
    }

    private async Task ExportPdfAsync()
    {
        if (Owner is not { } owner) return;

        var result = await ExportPdfDialog.ShowAsync(
            owner, ReadFrontmatter(), App.Settings.AuthorOpenAfterExport,
            _signing, HasSignatureBlock, SigningIdentityStore.SuggestName(ReadFrontmatter().Author));
        if (result is null) return;

        // The dialog is the last word on signing — it can set it up or clear it.
        _signing = result.Signing;
        OnPropertyChanged(nameof(WillSign));
        OnPropertyChanged(nameof(SigningLabel));

        App.Settings.AuthorOpenAfterExport = result.OpenAfterExport;
        App.Settings.Save();

        // Fold the dialog's metadata/page edits into a copy of the document, but don't commit
        // it to the editor until the export actually succeeds — so cancelling the save dialog
        // (or a failed render) leaves the document untouched.
        var exportMarkdown = FrontmatterService.Write(MarkdownText, result.Frontmatter);

        var suggested = (string.IsNullOrWhiteSpace(result.Frontmatter.Title)
            ? Path.GetFileNameWithoutExtension(FileLabel)
            : result.Frontmatter.Title!.Trim()) + ".pdf";
        var path = await FilePicker.SaveFileAsync("Export PDF", suggested, FilePicker.Pdf, "pdf");
        if (path is null) return;

        await RunAsync(async () =>
        {
            var progress = new Progress<string>(m => SetStatus(m));
            var signing = ToExportSigning(result.Signing);

            // Off the UI thread: Chromium orchestration aside, the metadata/encryption tail is
            // synchronous PdfSharp work with no await in it, and would otherwise block the UI
            // thread — freezing the window right where the status line last read, looking
            // exactly like a hang. Mirrors ComposerViewModel's Task.Run around ComposeAsync.
            var export = await Task.Run(() => PdfBuildService.ExportMarkdownAsync(
                exportMarkdown, path, result.Security, signing, progress));

            MarkdownText = exportMarkdown;   // commit the metadata/page edits now the export has landed
            SetStatus(Summarise(export, path), StatusKind.Success);
            if (result.OpenAfterExport) OpenFile(path);
        }, "Exporting…");
    }

    private static ExportSigning? ToExportSigning(SignDialog.Result? s) => s is null ? null : new()
    {
        CertificatePath = s.CertificatePath,
        CertificatePassword = s.CertificatePassword,
        Thumbprint = s.Thumbprint,
        Reason = s.Reason,
        Location = s.Location,
        Contact = s.Contact,
        Visible = s.Visible,
        SignatureImage = s.SignatureImage,
        TimestampUrl = s.TimestampUrl,
    };

    /// <summary>What the export actually produced — including anything that didn't go to plan.</summary>
    private static string Summarise(PdfBuildService.ExportResult e, string path)
    {
        string text = $"Exported {e.Pages} page{(e.Pages == 1 ? "" : "s")} → {Path.GetFileName(path)}";

        if (e.Fields > 0)
            text += $" · {e.Fields} fillable field{(e.Fields == 1 ? "" : "s")}";

        if (e.SignedBy is not null)
            text += $" · signed by {e.SignedBy}";

        if (e.MissingFields.Count > 0)
            text += $" · could not place {string.Join(", ", e.MissingFields)}";

        return text;
    }

    /// <summary>Opens a file in the OS default handler (best-effort).</summary>
    private static void OpenFile(string path)
    {
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        catch { /* opening the viewer is best-effort */ }
    }

    /// <summary>
    /// The document the editor opens with (and resets to on "New"). Loaded once from the
    /// <c>sample.md</c> file embedded at build time; falls back to a minimal built-in
    /// document if the resource is ever missing.
    /// </summary>
    private static readonly string SampleMarkdown = LoadSampleMarkdown();

    private static string LoadSampleMarkdown()
    {
        // Matches the LogicalName set on the <EmbeddedResource> in PDFStudio.csproj.
        using var stream = typeof(AuthorViewModel).Assembly.GetManifestResourceStream("sample.md");
        if (stream is null) return FallbackMarkdown;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private const string FallbackMarkdown =
        """
        # Welcome to PDFStudio

        Type Markdown on the **left** — the right pane shows the *real* PDF, re-rendered a
        few seconds after you stop typing.

        ## Features

        - GitHub-flavored Markdown
        - Syntax-highlighted code
        - Mermaid diagrams

        ```python
        def greet(name: str) -> str:
            return f"Hello, {name}!"
        ```

        > Blockquotes, tables, task lists and emoji 🎉 all work.

        | Feature | Supported |
        |---------|:---------:|
        | Tables  | ✔ |
        | Code    | ✔ |
        | Diagrams| ✔ |
        """;
}
