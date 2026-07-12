using System.Text;
using PdfSharp.Pdf;
using PdfStudio.Gui.Mvvm;
using PdfStudio.Gui.Services;
using PdfStudio.Pdf;

namespace PdfStudio.Gui.ViewModels;

/// <summary>
/// The Secure tab: inspect a PDF (pages, size, encryption, permissions, metadata),
/// edit its metadata, and encrypt/decrypt it — backed by <see cref="PdfInfoService"/>,
/// <see cref="PdfMetadataService"/> and <see cref="PdfSecurityService"/>.
/// </summary>
public sealed class SecureViewModel : TabViewModelBase
{
    public SecureViewModel()
    {
        OpenCommand = new AsyncRelayCommand(OpenAsync);
        SaveMetadataCommand = new AsyncRelayCommand(SaveMetadataAsync, HasDoc);
        ProtectCommand = new AsyncRelayCommand(ProtectAsync, HasDoc);
        UnlockCommand = new AsyncRelayCommand(UnlockAsync, HasDoc);
    }

    private bool HasDoc() => File.Exists(PdfPath);

    private string _pdfPath = "";
    public string PdfPath
    {
        get => _pdfPath;
        set => SetProperty(ref _pdfPath, value, nameof(PdfPath), nameof(FileLabel), nameof(HasDocument));
    }
    public bool HasDocument => File.Exists(PdfPath);
    public string FileLabel => HasDocument ? Path.GetFileName(PdfPath) : "No document open";

    private string _openPassword = "";
    public string OpenPassword { get => _openPassword; set => SetProperty(ref _openPassword, value); }

    private string _infoText = "Open a PDF to inspect it.";
    public string InfoText { get => _infoText; set => SetProperty(ref _infoText, value); }

    // Editable metadata
    private string _title = "", _author = "", _subject = "", _keywords = "", _creator = "";
    public string Title { get => _title; set => SetProperty(ref _title, value); }
    public string Author { get => _author; set => SetProperty(ref _author, value); }
    public string Subject { get => _subject; set => SetProperty(ref _subject, value); }
    public string Keywords { get => _keywords; set => SetProperty(ref _keywords, value); }
    public string Creator { get => _creator; set => SetProperty(ref _creator, value); }

    // Encryption inputs
    private string _userPassword = "", _ownerPassword = "";
    public string UserPassword { get => _userPassword; set => SetProperty(ref _userPassword, value); }
    public string OwnerPassword { get => _ownerPassword; set => SetProperty(ref _ownerPassword, value); }
    private bool _aes256 = true;
    public bool Aes256 { get => _aes256; set => SetProperty(ref _aes256, value); }
    private bool _denyPrint, _denyCopy, _denyModify, _denyAnnotate;
    public bool DenyPrint { get => _denyPrint; set => SetProperty(ref _denyPrint, value); }
    public bool DenyCopy { get => _denyCopy; set => SetProperty(ref _denyCopy, value); }
    public bool DenyModify { get => _denyModify; set => SetProperty(ref _denyModify, value); }
    public bool DenyAnnotate { get => _denyAnnotate; set => SetProperty(ref _denyAnnotate, value); }

    public AsyncRelayCommand OpenCommand { get; }
    public AsyncRelayCommand SaveMetadataCommand { get; }
    public AsyncRelayCommand ProtectCommand { get; }
    public AsyncRelayCommand UnlockCommand { get; }

    private PdfDocument OpenEditOrThrow() =>
        PdfDocumentAccess.TryOpenForEdit(PdfPath, string.IsNullOrEmpty(OpenPassword) ? null : OpenPassword,
            interactive: false, out _) ?? throw new InvalidOperationException(
            "Could not open the PDF. If it is encrypted, enter the password first.");

    private async Task OpenAsync()
    {
        var path = await FilePicker.OpenFileAsync("Open PDF", FilePicker.Pdf);
        if (path is null) return;
        PdfPath = path;
        RefreshCommands();

        await RunAsync(async () =>
        {
            var text = await Task.Run(() =>
            {
                using var doc = PdfDocumentAccess.TryOpenForEdit(
                    PdfPath, string.IsNullOrEmpty(OpenPassword) ? null : OpenPassword,
                    interactive: false, out bool wasEncrypted);
                if (doc is null)
                    throw new InvalidOperationException(
                        "Could not open the PDF. If it is encrypted, enter the password and try again.");

                var info = PdfInfoService.Read(doc, wasEncrypted);
                var meta = info.Metadata;
                // Marshal metadata back to the UI thread via the returned tuple.
                _pendingMeta = (meta.Title ?? "", meta.Author ?? "", meta.Subject ?? "",
                                meta.Keywords ?? "", meta.Creator ?? "");
                return Describe(info);
            });
            InfoText = text;
            (Title, Author, Subject, Keywords, Creator) = _pendingMeta;
            OnPropertyChanged(nameof(Title));
            OnPropertyChanged(nameof(Author));
            OnPropertyChanged(nameof(Subject));
            OnPropertyChanged(nameof(Keywords));
            OnPropertyChanged(nameof(Creator));
            SetStatus($"Inspected {FileLabel}", StatusKind.Success);
        });
    }

    private (string, string, string, string, string) _pendingMeta;

    private static string Describe(PdfInfo info)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Pages:       {info.PageCount}");
        sb.AppendLine($"Page size:   {info.PageSize}");
        sb.AppendLine($"PDF version: {info.Version}");
        sb.AppendLine($"Encrypted:   {(info.Encrypted ? "yes" : "no")}");
        sb.AppendLine();
        sb.AppendLine("Permissions:");
        foreach (var p in info.Permissions)
            sb.AppendLine($"  {(p.Allowed ? "✓" : "✗")} {p.Name}");
        if (info.CustomKeys.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("Custom metadata:");
            foreach (var (k, v) in info.CustomKeys)
                sb.AppendLine($"  {k} = {v}");
        }
        return sb.ToString();
    }

    private async Task SaveMetadataAsync()
    {
        var name = Path.GetFileNameWithoutExtension(PdfPath) + " (metadata).pdf";
        var outPath = await FilePicker.SaveFileAsync("Save with metadata", name, FilePicker.Pdf, "pdf");
        if (outPath is null) return;

        await RunAsync(async () =>
        {
            await Task.Run(() =>
            {
                using var doc = OpenEditOrThrow();
                var edits = new MetadataEdits
                {
                    Title = Title, Author = Author, Subject = Subject,
                    Keywords = Keywords, Creator = Creator,
                };
                PdfMetadataService.Apply(doc, edits);
                doc.Save(outPath);
            });
            SetStatus($"Saved metadata → {Path.GetFileName(outPath)}", StatusKind.Success);
        }, "Saving metadata…");
    }

    private async Task ProtectAsync()
    {
        if (string.IsNullOrEmpty(UserPassword) && string.IsNullOrEmpty(OwnerPassword))
        {
            SetStatus("Enter a user and/or owner password to encrypt.", true);
            return;
        }
        var name = Path.GetFileNameWithoutExtension(PdfPath) + " (protected).pdf";
        var outPath = await FilePicker.SaveFileAsync("Save protected PDF", name, FilePicker.Pdf, "pdf");
        if (outPath is null) return;

        await RunAsync(async () =>
        {
            await Task.Run(() =>
            {
                using var doc = OpenEditOrThrow();
                var opts = new ProtectOptions
                {
                    UserPassword = string.IsNullOrEmpty(UserPassword) ? null : UserPassword,
                    OwnerPassword = string.IsNullOrEmpty(OwnerPassword) ? null : OwnerPassword,
                    Aes256 = Aes256,
                    DenyPrint = DenyPrint, DenyCopy = DenyCopy,
                    DenyModify = DenyModify, DenyAnnotate = DenyAnnotate,
                };
                PdfSecurityService.Protect(doc, opts, outPath);
            });
            SetStatus($"Encrypted → {Path.GetFileName(outPath)}", StatusKind.Success);
        }, "Encrypting…");
    }

    private async Task UnlockAsync()
    {
        var name = Path.GetFileNameWithoutExtension(PdfPath) + " (unlocked).pdf";
        var outPath = await FilePicker.SaveFileAsync("Save unlocked PDF", name, FilePicker.Pdf, "pdf");
        if (outPath is null) return;

        await RunAsync(async () =>
        {
            await Task.Run(() =>
            {
                using var doc = OpenEditOrThrow();
                PdfSecurityService.Unlock(doc, outPath);
            });
            SetStatus($"Removed encryption → {Path.GetFileName(outPath)}", StatusKind.Success);
        }, "Unlocking…");
    }

    private void RefreshCommands()
    {
        SaveMetadataCommand.RaiseCanExecuteChanged();
        ProtectCommand.RaiseCanExecuteChanged();
        UnlockCommand.RaiseCanExecuteChanged();
    }
}
