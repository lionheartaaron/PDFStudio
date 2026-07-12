using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfStudio.Gui.Mvvm;
using PdfStudio.Gui.Services;
using PdfStudio.Gui.Views.Dialogs;
using PdfStudio.Pdf;
using PdfStudio.Pdf.Forms;
using PdfStudio.Pdf.Signing;

namespace PdfStudio.Gui.ViewModels;

/// <summary>What the user is placing when they drag a box on the page.</summary>
public enum PlacementTool { Select, Signature, TextField, CheckBox, ComboBox, SignatureField }

/// <summary>
/// One field the guided walk stops on. Every empty input in the document becomes a step; the user
/// fills it or skips it (a field may belong to someone else). The <see cref="Prefill"/> is what the
/// step's editor starts with — today's date for a date line, the signer's name for a name line.
/// </summary>
public sealed record WalkField(
    string Name,
    FormFieldKind Kind,
    int PageIndex,
    XRect Rect,
    IReadOnlyList<string> Options,
    string Prefill,
    bool PrefillChecked,
    bool Multiline = false);

/// <summary>
/// A signature that is already on the document, drawn as a marker over its field in the preview.
/// Our preview engine (PDFium) does not render signature-field appearances the way Acrobat does, so
/// we draw a clear "signed by" badge ourselves — otherwise a just-signed block would look empty.
/// <see cref="Image"/>, read back out of the signature's own appearance stream (see
/// <c>PdfSignatureInspector.Read</c>), is composited into the badge so the actual captured
/// signature (drawn, typed, or an uploaded picture) is visible rather than just a checkmark —
/// this works for any already-signed document, not only one signed earlier in this session.
/// </summary>
public sealed record SignedMark(int PageIndex, XRect Rect, string Signer, bool Intact, byte[]? Image = null);

/// <summary>What a step already filled in during the current guided walk looks like on the page —
/// drawn over every step already stepped past, not only the one currently highlighted, so the
/// preview builds up as you go instead of forgetting each field the moment you move on.</summary>
public sealed record WalkPreview(XRect Rect, FormFieldKind Kind, string Text, bool IsSignature, bool Multiline = false);

/// <summary>
/// One thing the user has drawn onto the page and not yet applied — either the visible
/// signature block, or a form field awaiting <c>Apply fields</c>.
/// </summary>
public sealed class Placement(PlacementTool tool, int pageIndex, XRect rect, string label)
{
    public PlacementTool Tool { get; } = tool;
    public int PageIndex { get; } = pageIndex;

    /// <summary>In PDF points, origin bottom-left.</summary>
    public XRect Rect { get; set; } = rect;

    public string Label { get; set; } = label;

    /// <summary>Set for form-field placements; null for the signature block.</summary>
    public NewField? Field { get; set; }

    public string Summary =>
        $"page {PageIndex + 1} · {Rect.Width:F0}×{Rect.Height:F0} pt";
}

/// <summary>
/// The Sign &amp; Fill tab: open a PDF, draw a signature block or form fields directly on the
/// page, fill an existing form, flatten it, and apply a real digital signature.
/// </summary>
public sealed class SignViewModel : TabViewModelBase
{
    /// <summary>Preview rasterisation scale. Bitmap pixels = PDF points × this.</summary>
    private const double RenderScale = 2.0;

    private readonly List<(double W, double H)> _pageSizes = [];
    private readonly List<(double X0, double Y0)> _pageOrigins = [];
    private readonly List<int> _pageRotations = [];

    public SignViewModel()
    {
        OpenCommand = new AsyncRelayCommand(OpenAsync);
        PrevPageCommand = new RelayCommand(() => CurrentPage--, () => CurrentPage > 0);
        NextPageCommand = new RelayCommand(() => CurrentPage++, () => CurrentPage < PageCount - 1);
        ZoomInCommand = new RelayCommand(() => Zoom += 0.15);
        ZoomOutCommand = new RelayCommand(() => Zoom -= 0.15);

        CaptureSignatureCommand = new AsyncRelayCommand(CaptureSignatureAsync, HasDocument);
        StartSigningCommand = new AsyncRelayCommand(StartSigningAsync, () => NeedsSigning);
        FillStepCommand = new AsyncRelayCommand(FillStepAsync, () => SessionActive);
        SkipStepCommand = new AsyncRelayCommand(SkipStepAsync, () => SessionActive);
        InsertTodayCommand = new RelayCommand(() => StepValue = TodayFormatted(), () => SessionActive);
        CancelSessionCommand = new RelayCommand(CancelSession, () => SessionActive);
        SaveSignedCommand = new AsyncRelayCommand(SaveSignedAsync, () => HasUnsavedSigned);
        SignCommand = new AsyncRelayCommand(SignAsync, HasDocument);
        ApplyFieldsCommand = new AsyncRelayCommand(ApplyFieldsAsync, () => HasDocument() && Placements.Any(p => p.Field is not null));
        FillFormCommand = new AsyncRelayCommand(FillFormAsync, () => HasDocument() && HasForm);
        FlattenCommand = new AsyncRelayCommand(FlattenAsync, () => HasDocument() && HasForm);
        RemovePlacementCommand = new RelayCommand(RemoveSelectedPlacement, () => SelectedPlacement is not null);

        Placements.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasPlacements));
            ApplyFieldsCommand.RaiseCanExecuteChanged();
        };

        // The signature you draw/type/upload is set up once and reused — like the signing
        // certificate itself (SigningIdentityStore), not something to recapture every launch.
        if (SignatureStore.Load() is { Length: > 0 } saved)
        {
            _signatureImage = saved;
            using var ms = new MemoryStream(saved);
            _signaturePreview = new Bitmap(ms);
        }
    }

    // ---------------------------------------------------------------- document

    private string _pdfPath = "";
    public string PdfPath
    {
        get => _pdfPath;
        set => SetProperty(ref _pdfPath, value, nameof(PdfPath), nameof(FileLabel), nameof(HasDoc));
    }

    public string FileLabel => string.IsNullOrEmpty(PdfPath) ? "No document open" : Path.GetFileName(PdfPath);
    public bool HasDoc => !string.IsNullOrEmpty(PdfPath);
    private bool HasDocument() => HasDoc;

    private string _password = "";
    public string Password { get => _password; set => SetProperty(ref _password, value); }

    private int _pageCount;
    public int PageCount
    {
        get => _pageCount;
        set => SetProperty(ref _pageCount, value, nameof(PageCount), nameof(PageLabel));
    }

    public ObservableCollection<Bitmap> Pages { get; } = [];

    private int _currentPage;
    public int CurrentPage
    {
        get => _currentPage;
        set
        {
            int clamped = Math.Clamp(value, 0, Math.Max(0, PageCount - 1));
            if (SetProperty(ref _currentPage, clamped, nameof(CurrentPage),
                    nameof(CurrentPageImage), nameof(PageLabel), nameof(PageWidth),
                    nameof(CurrentPageRotation), nameof(CurrentPageWidthPoints), nameof(CurrentPageHeightPoints),
                    nameof(CurrentPageDisplayWidthPoints), nameof(CurrentPageDisplayHeightPoints),
                    nameof(CurrentPageOriginX), nameof(CurrentPageOriginY)))
            {
                PrevPageCommand.RaiseCanExecuteChanged();
                NextPageCommand.RaiseCanExecuteChanged();
                OnPropertyChanged(nameof(PagePlacements));
                OnPropertyChanged(nameof(SignedMarksOnPage));
                OnPropertyChanged(nameof(CompletedStepPreviewsOnPage));
            }
        }
    }

    public Bitmap? CurrentPageImage =>
        _currentPage >= 0 && _currentPage < Pages.Count ? Pages[_currentPage] : null;

    public string PageLabel => PageCount == 0 ? "" : $"Page {CurrentPage + 1} of {PageCount}";

    private double _zoom = 1.0;
    public double Zoom
    {
        get => _zoom;
        set => SetProperty(ref _zoom, Math.Clamp(value, 0.4, 2.5), nameof(Zoom), nameof(PageWidth));
    }

    /// <summary>On-screen width of the page image, in device-independent pixels — the *displayed*
    /// width, i.e. already accounting for <see cref="CurrentPageRotation"/> (PDFium renders a
    /// 90°/270°-rotated page sideways, so the on-screen box is as wide as the page is tall).</summary>
    public double PageWidth => CurrentPageDisplayWidthPoints * _zoom;

    /// <summary>The current page's width in raw PDF user space (unrotated — the space every
    /// widget's /Rect and every placement's rect is defined in).</summary>
    public double CurrentPageWidthPoints =>
        _currentPage >= 0 && _currentPage < _pageSizes.Count ? _pageSizes[_currentPage].W : 595;

    public double CurrentPageHeightPoints =>
        _currentPage >= 0 && _currentPage < _pageSizes.Count ? _pageSizes[_currentPage].H : 842;

    /// <summary>The lower-left corner, in raw PDF user space, that widget/placement rects need
    /// shifted by before scaling to the screen — the effective box's own origin (see
    /// <see cref="EffectivePageBox"/>). Zero for the overwhelming majority of PDFs (a zero-origin
    /// MediaBox with no separate CropBox), but some producers emit a non-zero origin or an inset
    /// CropBox, which silently shifted every field a few points off the rendered page if left
    /// unaccounted for — most noticeably as a horizontal drift, since a non-zero Y0 is rarer than
    /// a non-zero X0 in practice.</summary>
    public double CurrentPageOriginX =>
        _currentPage >= 0 && _currentPage < _pageOrigins.Count ? _pageOrigins[_currentPage].X0 : 0;

    public double CurrentPageOriginY =>
        _currentPage >= 0 && _currentPage < _pageOrigins.Count ? _pageOrigins[_currentPage].Y0 : 0;

    /// <summary>The page's /Rotate, normalised to one of 0/90/180/270.</summary>
    public int CurrentPageRotation =>
        _currentPage >= 0 && _currentPage < _pageRotations.Count ? _pageRotations[_currentPage] : 0;

    /// <summary>Page width as actually rendered on screen — swapped with the height for a
    /// 90°/270°-rotated page, since that's what PDFium's rasterised bitmap looks like.</summary>
    public double CurrentPageDisplayWidthPoints =>
        CurrentPageRotation is 90 or 270 ? CurrentPageHeightPoints : CurrentPageWidthPoints;

    public double CurrentPageDisplayHeightPoints =>
        CurrentPageRotation is 90 or 270 ? CurrentPageWidthPoints : CurrentPageHeightPoints;

    // ---------------------------------------------------------------- form + signature state

    private bool _hasForm;
    public bool HasForm
    {
        get => _hasForm;
        private set => SetProperty(ref _hasForm, value, nameof(HasForm), nameof(FormLabel));
    }

    private int _formFieldCount;
    public string FormLabel => !HasForm ? "No form fields" : $"{_formFieldCount} form field(s)";

    private string _signatureStatus = "";
    public string SignatureStatus
    {
        get => _signatureStatus;
        private set => SetProperty(ref _signatureStatus, value, nameof(SignatureStatus), nameof(IsSigned));
    }
    public bool IsSigned => !string.IsNullOrEmpty(SignatureStatus);

    private bool _signatureIntact;
    public bool SignatureIntact
    {
        get => _signatureIntact;
        private set => SetProperty(ref _signatureIntact, value, nameof(SignatureIntact), nameof(SignatureBroken));
    }
    public bool SignatureBroken => IsSigned && !SignatureIntact;

    /// <summary>The captured handwritten/typed signature (PNG), shown inside the signed block.</summary>
    private byte[]? _signatureImage;
    public bool HasSignatureImage => _signatureImage is { Length: > 0 };

    private Bitmap? _signaturePreview;
    public Bitmap? SignaturePreview
    {
        get => _signaturePreview;
        private set => SetProperty(ref _signaturePreview, value, nameof(SignaturePreview), nameof(HasSignatureImage));
    }

    /// <summary>Adopts a newly captured signature image — updates the in-memory preview and
    /// remembers it on disk (<see cref="SignatureStore"/>), so it's still there next time the app
    /// opens rather than needing to be recaptured every session.</summary>
    private void SetSignatureImage(byte[] png)
    {
        _signatureImage = png;
        using var ms = new MemoryStream(png);
        SignaturePreview = new Bitmap(ms);
        SignatureStore.Save(png);
    }

    // ---------------------------------------------------------------- guided signing session

    // Everything empty in the document, in reading order; the walk stops on each.
    private readonly List<WalkField> _walk = [];
    private readonly Dictionary<string, string> _fills = new(StringComparer.Ordinal);
    private readonly List<string> _toSign = [];

    private SignDialog.Result? _choice;   // identity + reason + timestamp, gathered once at the start
    private bool _openedSigned;           // the document already carried a signature when opened
    private string? _signedTemp;          // the finished-but-unsaved result on disk
    private int _stepIndex;

    private int _pendingSignatures;
    public int PendingSignatures => _pendingSignatures;

    private bool _applying;   // true only while the finished session is being written to disk

    /// <summary>The document has signature fields waiting and no session is in flight — show the
    /// call to action.</summary>
    public bool NeedsSigning =>
        _pendingSignatures > 0 && !SessionActive && !HasUnsavedSigned && !_applying;

    public string SignBannerTitle => _pendingSignatures == 1
        ? "This document needs your signature"
        : $"This document needs {_pendingSignatures} signatures";

    private bool _sessionActive;
    public bool SessionActive
    {
        get => _sessionActive;
        private set => SetProperty(ref _sessionActive, value);
    }

    public string StepTitle => SessionActive && _walk.Count > 0
        ? $"Step {_stepIndex + 1} of {_walk.Count}" : "";

    public double SessionProgress => _walk.Count == 0 ? 0 : (double)_stepIndex / _walk.Count;

    private WalkField? Step => SessionActive && _stepIndex >= 0 && _stepIndex < _walk.Count
        ? _walk[_stepIndex] : null;

    public string StepFieldLabel => Step?.Name ?? "";

    public string StepInstruction => Step?.Kind switch
    {
        FormFieldKind.Signature => "Add your signature here, or skip it if it's for someone else.",
        FormFieldKind.CheckBox => "Tick this if it applies, or skip it.",
        FormFieldKind.ComboBox or FormFieldKind.ListBox => "Choose a value, or skip it.",
        FormFieldKind.Text => "Type a value, or skip it if it's for someone else.",
        _ => "",
    };

    public bool StepIsText => Step?.Kind == FormFieldKind.Text;
    public bool StepIsChoice => Step?.Kind is FormFieldKind.ComboBox or FormFieldKind.ListBox;
    public bool StepIsCheck => Step?.Kind == FormFieldKind.CheckBox;
    public bool StepIsSignature => Step?.Kind == FormFieldKind.Signature;

    /// <summary>Whether the "Today" shortcut should show beside the step's text editor.</summary>
    public bool StepIsDate => StepIsText && Step is { } s && IsDateFieldName(s.Name);

    /// <summary>Whether the step's text editor should be a tall, wrapping, multi-line box rather
    /// than a single-line one — mirrors the field's own /Ff multiline flag, so the editor matches
    /// what the field can actually hold instead of cramming a paragraph into one line.</summary>
    public bool StepIsMultiline => Step is { } s && s.Multiline;

    /// <summary>The "Fill" button's label, tuned to the kind of field the walk is on.</summary>
    public string StepFillLabel => Step?.Kind switch
    {
        FormFieldKind.Signature => "Sign here",
        FormFieldKind.CheckBox => "Apply",
        _ => "Fill in",
    };

    private string _stepValue = "";
    public string StepValue { get => _stepValue; set => SetProperty(ref _stepValue, value); }

    private bool _stepChecked;
    public bool StepChecked { get => _stepChecked; set => SetProperty(ref _stepChecked, value); }

    public ObservableCollection<string> StepOptions { get; } = [];

    private string? _stepSelectedOption;
    public string? StepSelectedOption
    {
        get => _stepSelectedOption;
        set => SetProperty(ref _stepSelectedOption, value);
    }

    public bool HasUnsavedSigned => _signedTemp is not null;

    // Signatures already on the document, shown as badges over their fields in the preview.
    private readonly List<SignedMark> _signedMarks = [];
    public IEnumerable<SignedMark> SignedMarksOnPage => _signedMarks.Where(m => m.PageIndex == CurrentPage);

    // The field the page overlay should highlight during the walk (null = none).
    private int _activePage = -1;
    private XRect? _activeRect;
    public int ActiveHighlightPage => _activePage;
    public XRect? ActiveHighlightRect => _activeRect;

    /// <summary>Every step already filled or chosen-to-sign earlier in the current walk, on the
    /// page currently shown — so the preview keeps showing what you've entered as you move on to
    /// later fields, not just the one the walk is on right now.</summary>
    public IEnumerable<WalkPreview> CompletedStepPreviewsOnPage
    {
        get
        {
            // Not "no active session" — a finished-but-unsaved walk should keep showing what was
            // filled in until it's actually saved (or a different file is opened), both of which
            // clear _walk via ResetSession. Gating on SessionActive instead used to wipe this the
            // instant the walk finished, before the user ever got to see or save the result.
            if (_walk.Count == 0) yield break;

            for (int i = 0; i < _stepIndex && i < _walk.Count; i++)
            {
                var s = _walk[i];
                if (s.PageIndex != CurrentPage) continue;

                switch (s.Kind)
                {
                    case FormFieldKind.Signature:
                        if (_toSign.Contains(s.Name))
                            yield return new WalkPreview(s.Rect, s.Kind, "", IsSignature: true);
                        break;

                    case FormFieldKind.CheckBox:
                        if (_fills.TryGetValue(s.Name, out var cv))
                            yield return new WalkPreview(s.Rect, s.Kind,
                                string.Equals(cv, "yes", StringComparison.OrdinalIgnoreCase) ? "✓" : "", IsSignature: false);
                        break;

                    default:
                        if (_fills.TryGetValue(s.Name, out var v) && v.Length > 0)
                            yield return new WalkPreview(s.Rect, s.Kind, v, IsSignature: false, Multiline: s.Multiline);
                        break;
                }
            }
        }
    }

    // ---------------------------------------------------------------- placement

    private PlacementTool _tool = PlacementTool.Select;
    public PlacementTool Tool
    {
        get => _tool;
        set => SetProperty(ref _tool, value, nameof(Tool), nameof(ToolHint));
    }

    public string ToolHint => Tool switch
    {
        PlacementTool.Signature => "Drag a box where the signature should appear.",
        PlacementTool.TextField => "Drag a box to add a text field.",
        PlacementTool.CheckBox => "Drag a box to add a checkbox.",
        PlacementTool.ComboBox => "Drag a box to add a dropdown.",
        PlacementTool.SignatureField => "Drag a box to add an empty signature field.",
        _ => "Pick a tool, then drag a box on the page.",
    };

    public ObservableCollection<Placement> Placements { get; } = [];
    public bool HasPlacements => Placements.Count > 0;

    /// <summary>Placements on the page currently shown — what the overlay draws.</summary>
    public IEnumerable<Placement> PagePlacements => Placements.Where(p => p.PageIndex == CurrentPage);

    private Placement? _selectedPlacement;
    public Placement? SelectedPlacement
    {
        get => _selectedPlacement;
        set
        {
            if (SetProperty(ref _selectedPlacement, value))
                RemovePlacementCommand.RaiseCanExecuteChanged();
        }
    }

    // ---------------------------------------------------------------- commands

    public AsyncRelayCommand OpenCommand { get; }
    public RelayCommand PrevPageCommand { get; }
    public RelayCommand NextPageCommand { get; }
    public RelayCommand ZoomInCommand { get; }
    public RelayCommand ZoomOutCommand { get; }
    public AsyncRelayCommand CaptureSignatureCommand { get; }
    public AsyncRelayCommand StartSigningCommand { get; }
    public AsyncRelayCommand FillStepCommand { get; }
    public AsyncRelayCommand SkipStepCommand { get; }
    public RelayCommand InsertTodayCommand { get; }
    public RelayCommand CancelSessionCommand { get; }
    public AsyncRelayCommand SaveSignedCommand { get; }
    public AsyncRelayCommand SignCommand { get; }
    public AsyncRelayCommand ApplyFieldsCommand { get; }
    public AsyncRelayCommand FillFormCommand { get; }
    public AsyncRelayCommand FlattenCommand { get; }
    public RelayCommand RemovePlacementCommand { get; }

    private static Window? Owner => FilePicker.Owner as Window;

    // ---------------------------------------------------------------- open / reload

    private async Task OpenAsync()
    {
        var path = await FilePicker.OpenFileAsync("Open PDF", FilePicker.Pdf);
        if (path is null) return;
        await LoadAsync(path);
    }

    /// <summary>Loads a PDF into the tab from outside — the shared entry point used by the
    /// picker, drag-and-drop onto the window, and a file passed on the command line.</summary>
    public async Task LoadAsync(string path)
    {
        PdfPath = path;
        Placements.Clear();
        CurrentPage = 0;
        ResetSession();
        _signedTemp = null;
        await ReloadAsync();
    }

    private async Task ReloadAsync()
    {
        await RunAsync(async () =>
        {
            var (pages, sizes, boxOrigins, rotations, fieldCount, pendingSig, sigStatus, intact, openedSigned, signedMarks) = await Task.Run(() =>
            {
                // Widgets must be drawn or a form previews as a blank page.
                IReadOnlyList<Bitmap> imgs = [];
                try { imgs = PdfRasterizer.RenderFile(PdfPath, RenderScale, annotations: true); }
                catch { /* encrypted or unrenderable — the actions can still report why */ }

                var dims = new List<(double, double)>();
                var origins = new List<(double, double)>();
                var rots = new List<int>();
                int fields = 0, pending = 0;
                var sigRects = new Dictionary<string, (int Page, XRect Rect)>(StringComparer.Ordinal);
                using (var doc = OpenImport())
                {
                    if (doc is not null)
                    {
                        for (int i = 0; i < doc.PageCount; i++)
                        {
                            var box = EffectivePageBox(doc.Pages[i]);
                            dims.Add((box.W, box.H));
                            origins.Add((box.X0, box.Y0));
                            // PDFium renders a 90°/270°-rotated page sideways; the overlay's
                            // coordinate transform needs to know that to line boxes up with it.
                            int rotate = ((doc.Pages[i].Elements.GetInteger("/Rotate") % 360) + 360) % 360;
                            rots.Add(rotate - rotate % 90);
                        }

                        var list = PdfFormService.List(doc);
                        fields = list.Count;
                        pending = list.Count(f => f.Kind == FormFieldKind.Signature && f.Value is null);

                        foreach (var f in list)
                            if (f.Kind == FormFieldKind.Signature && f.Rect is { } r)
                                sigRects[f.Name] = (f.PageIndex, r);
                    }
                }

                string status = "";
                bool ok = false, signed = false;
                var marks = new List<SignedMark>();
                try
                {
                    var sigs = PdfSignatureInspector.Read(PdfPath);
                    if (sigs.Count > 0)
                    {
                        signed = true;
                        var s = sigs[0];
                        ok = s.Intact;
                        status = s.Intact
                            ? $"Signed by {s.SignerName}" +
                              (s.SignedAt is { } t ? $" on {t:yyyy-MM-dd}" : "") +
                              " — not modified since signing." +
                              (s.SelfSigned ? " (Self-signed: not trusted unless you trust the certificate.)" : "")
                            : $"Signed by {s.SignerName}, but the document was MODIFIED after signing.";

                        foreach (var sig in sigs)
                            if (sigRects.TryGetValue(sig.FieldName, out var pr))
                                marks.Add(new SignedMark(pr.Page, pr.Rect, sig.SignerName, sig.Intact, sig.AppearanceImage));
                    }
                }
                catch { /* a broken signature is reported by `verify`, not fatal here */ }

                return (imgs, dims, origins, rots, fields, pending, status, ok, signed, marks);
            });

            Pages.Clear();
            foreach (var p in pages) Pages.Add(p);

            _pageSizes.Clear();
            _pageSizes.AddRange(sizes);
            _pageOrigins.Clear();
            _pageOrigins.AddRange(boxOrigins);
            _pageRotations.Clear();
            _pageRotations.AddRange(rotations);

            PageCount = Pages.Count;
            CurrentPage = 0;

            _formFieldCount = fieldCount;
            HasForm = fieldCount > 0;
            _pendingSignatures = pendingSig;
            _openedSigned = openedSigned;
            SignatureStatus = sigStatus;
            SignatureIntact = intact;

            _signedMarks.Clear();
            _signedMarks.AddRange(signedMarks);

            OnPropertyChanged(nameof(CurrentPageImage));
            OnPropertyChanged(nameof(PageWidth));
            OnPropertyChanged(nameof(PagePlacements));
            OnPropertyChanged(nameof(SignedMarksOnPage));
            RaiseSessionState();
            RefreshCommands();

            SetStatus(
                PageCount > 0
                    ? $"Opened {FileLabel} — {PageCount} page(s), {FormLabel.ToLowerInvariant()}."
                    : "Opened, but the pages could not be rendered.",
                PageCount > 0 ? StatusKind.Success : StatusKind.Error);
        });
    }

    private PdfDocument? OpenImport() =>
        PdfDocumentAccess.TryOpenForImport(PdfPath, NullIfEmpty(Password), interactive: false);

    /// <summary>
    /// The page box PDFium actually rasterises into pixel (0,0)..(W,H): its /CropBox when the
    /// page declares one, clipped to its /MediaBox per spec, otherwise the /MediaBox itself.
    /// Every widget's /Rect and every placement's rect live in the page's raw MediaBox user
    /// space, so this box's own origin has to be subtracted before those points line up with the
    /// rendered bitmap. Most PDFs have a zero-origin MediaBox and no separate CropBox, making
    /// this a no-op — but some producers emit a non-zero origin or an inset CropBox, which
    /// silently shifted every field a few points off the rendered page if left unaccounted for.
    /// </summary>
    private static (double X0, double Y0, double W, double H) EffectivePageBox(PdfPage page)
    {
        var media = page.MediaBox;
        double mx0 = Math.Min(media.X1, media.X2), my0 = Math.Min(media.Y1, media.Y2);
        double mx1 = Math.Max(media.X1, media.X2), my1 = Math.Max(media.Y1, media.Y2);
        if (mx1 <= mx0 || my1 <= my0) { mx0 = 0; my0 = 0; mx1 = page.Width.Point; my1 = page.Height.Point; }

        var crop = page.CropBox;
        if (crop.IsZero) return (mx0, my0, mx1 - mx0, my1 - my0);

        double cx0 = Math.Min(crop.X1, crop.X2), cy0 = Math.Min(crop.Y1, crop.Y2);
        double cx1 = Math.Max(crop.X1, crop.X2), cy1 = Math.Max(crop.Y1, crop.Y2);

        double x0 = Math.Max(mx0, cx0), y0 = Math.Max(my0, cy0);
        double x1 = Math.Min(mx1, cx1), y1 = Math.Min(my1, cy1);

        return x1 > x0 && y1 > y0 ? (x0, y0, x1 - x0, y1 - y0) : (mx0, my0, mx1 - mx0, my1 - my0);
    }

    private PdfDocument OpenEditOrThrow() =>
        PdfDocumentAccess.TryOpenForEdit(PdfPath, NullIfEmpty(Password), interactive: false)
        ?? throw new InvalidOperationException(
            "Could not open the PDF. If it is encrypted, enter the password first.");

    private static string? NullIfEmpty(string s) => string.IsNullOrEmpty(s) ? null : s;

    private void RefreshCommands()
    {
        CaptureSignatureCommand.RaiseCanExecuteChanged();
        SignCommand.RaiseCanExecuteChanged();
        ApplyFieldsCommand.RaiseCanExecuteChanged();
        FillFormCommand.RaiseCanExecuteChanged();
        FlattenCommand.RaiseCanExecuteChanged();
        PrevPageCommand.RaiseCanExecuteChanged();
        NextPageCommand.RaiseCanExecuteChanged();
        StartSigningCommand.RaiseCanExecuteChanged();
        SaveSignedCommand.RaiseCanExecuteChanged();
    }

    /// <summary>Re-announces every session-derived property and re-evaluates the session commands.</summary>
    private void RaiseSessionState()
    {
        OnPropertyChanged(nameof(NeedsSigning));
        OnPropertyChanged(nameof(SignBannerTitle));
        OnPropertyChanged(nameof(PendingSignatures));
        OnPropertyChanged(nameof(SessionActive));
        OnPropertyChanged(nameof(StepTitle));
        OnPropertyChanged(nameof(SessionProgress));
        OnPropertyChanged(nameof(StepFieldLabel));
        OnPropertyChanged(nameof(StepInstruction));
        OnPropertyChanged(nameof(StepIsText));
        OnPropertyChanged(nameof(StepIsChoice));
        OnPropertyChanged(nameof(StepIsCheck));
        OnPropertyChanged(nameof(StepIsSignature));
        OnPropertyChanged(nameof(StepIsDate));
        OnPropertyChanged(nameof(StepIsMultiline));
        OnPropertyChanged(nameof(StepFillLabel));
        OnPropertyChanged(nameof(HasUnsavedSigned));

        StartSigningCommand.RaiseCanExecuteChanged();
        FillStepCommand.RaiseCanExecuteChanged();
        SkipStepCommand.RaiseCanExecuteChanged();
        CancelSessionCommand.RaiseCanExecuteChanged();
        SaveSignedCommand.RaiseCanExecuteChanged();
        InsertTodayCommand.RaiseCanExecuteChanged();
    }

    // ---------------------------------------------------------------- placement from the view

    /// <summary>
    /// Called by the view when the user finishes dragging a box. The rectangle arrives in PDF
    /// points (origin bottom-left) — the view owns the pixel→point transform.
    /// </summary>
    public async Task AddPlacementAsync(XRect rect)
    {
        if (Tool == PlacementTool.Select) return;
        rect = EnforceMinimumSize(rect, Tool);

        if (Tool == PlacementTool.Signature)
        {
            // Only one visible signature block: PdfSharp signs by rewriting the file, so a
            // document gets exactly one signature.
            var existing = Placements.FirstOrDefault(p => p.Tool == PlacementTool.Signature);
            if (existing is not null) Placements.Remove(existing);

            Placements.Add(new Placement(PlacementTool.Signature, CurrentPage, rect, "Signature block"));
            SetStatus("Signature block placed. Choose Sign… to apply it.", StatusKind.Info);
        }
        else
        {
            if (Owner is not { } owner) return;

            var kind = Tool switch
            {
                PlacementTool.TextField => FormFieldKind.Text,
                PlacementTool.CheckBox => FormFieldKind.CheckBox,
                PlacementTool.ComboBox => FormFieldKind.ComboBox,
                _ => FormFieldKind.Signature,
            };

            var taken = Placements.Where(p => p.Field is not null).Select(p => p.Field!.Name).ToList();
            var result = await FormFieldDialog.ShowAsync(owner, kind, SuggestName(kind, taken));
            if (result is null) return;

            var field = new NewField(
                Kind: result.Kind,
                Name: result.Name,
                PageIndex: CurrentPage,
                Rect: rect,
                Value: result.DefaultValue,
                Options: result.Options,
                Required: result.Required,
                ReadOnly: result.ReadOnly,
                Multiline: result.Multiline);

            Placements.Add(new Placement(Tool, CurrentPage, rect, result.Name) { Field = field });
            SetStatus($"Field '{result.Name}' placed. Choose Apply fields to write it into the PDF.", StatusKind.Info);
        }

        Tool = PlacementTool.Select;
        OnPropertyChanged(nameof(PagePlacements));
    }

    /// <summary>
    /// A dragged box smaller than this is unusable — too short to hold a legible line of text, or
    /// too small to hold a signature. Rather than silently dropping the placement (the previous
    /// behaviour for anything under 4×4 points), grow it up to a sensible minimum.
    /// </summary>
    private static XRect EnforceMinimumSize(XRect rect, PlacementTool tool)
    {
        var (minW, minH) = tool switch
        {
            PlacementTool.Signature or PlacementTool.SignatureField => (140.0, 50.0),
            PlacementTool.CheckBox => (16.0, 16.0),
            _ => (90.0, 22.0),   // text fields / dropdowns need room for a legible line of text
        };
        return new XRect(rect.X, rect.Y, Math.Max(rect.Width, minW), Math.Max(rect.Height, minH));
    }

    private string SuggestName(FormFieldKind kind, List<string> taken)
    {
        string stem = kind switch
        {
            FormFieldKind.Text => "Text",
            FormFieldKind.CheckBox => "Check",
            FormFieldKind.ComboBox => "Choice",
            _ => "Signature",
        };
        for (int i = 1; ; i++)
        {
            var name = $"{stem}{i}";
            if (!taken.Contains(name)) return name;
        }
    }

    private void RemoveSelectedPlacement()
    {
        if (SelectedPlacement is not { } p) return;
        Placements.Remove(p);
        SelectedPlacement = null;
        OnPropertyChanged(nameof(PagePlacements));
    }

    // ---------------------------------------------------------------- actions

    private async Task CaptureSignatureAsync()
    {
        if (Owner is not { } owner) return;

        var png = await SignatureCaptureDialog.ShowAsync(owner);
        if (png is null) return;

        SetSignatureImage(png.Png);
        SetStatus("Signature captured. Place a signature block, then Sign…", StatusKind.Success);
    }

    private async Task ApplyFieldsAsync()
    {
        var fields = Placements.Where(p => p.Field is not null).Select(p => p.Field!).ToList();
        if (fields.Count == 0) return;

        var suggested = Path.GetFileNameWithoutExtension(PdfPath) + " (form).pdf";
        var outPath = await FilePicker.SaveFileAsync("Save PDF with form fields", suggested, FilePicker.Pdf, "pdf");
        if (outPath is null) return;

        await RunAsync(async () =>
        {
            await Task.Run(() =>
            {
                using var doc = OpenEditOrThrow();
                PdfFormBuilder.AddFields(doc, fields);
                doc.Save(outPath);
            });

            PdfPath = outPath;
            Placements.Clear();
            await ReloadAsync();
            SetStatus($"Added {fields.Count} field(s) → {Path.GetFileName(outPath)}", StatusKind.Success);
        }, "Adding fields…");
    }

    private async Task FillFormAsync()
    {
        if (Owner is not { } owner) return;

        List<FormField> fields;
        using (var doc = OpenImport())
        {
            if (doc is null) { SetStatus("Could not open the PDF.", StatusKind.Error); return; }
            fields = PdfFormService.List(doc).ToList();
        }

        var result = await FillFormDialog.ShowAsync(owner, fields);
        if (result is null) return;

        var suggested = Path.GetFileNameWithoutExtension(PdfPath) + " (filled).pdf";
        var outPath = await FilePicker.SaveFileAsync("Save filled PDF", suggested, FilePicker.Pdf, "pdf");
        if (outPath is null) return;

        await RunAsync(async () =>
        {
            int filled = 0, flattened = 0;
            await Task.Run(() =>
            {
                using var doc = OpenEditOrThrow();
                filled = PdfFormService.Fill(doc, result.Values, out _);
                if (result.Flatten) flattened = PdfFormService.Flatten(doc);
                doc.Save(outPath);
            });

            PdfPath = outPath;
            await ReloadAsync();
            SetStatus(
                result.Flatten
                    ? $"Filled {filled} field(s) and flattened {flattened} — no longer editable."
                    : $"Filled {filled} field(s) → {Path.GetFileName(outPath)}",
                StatusKind.Success);
        }, "Filling…");
    }

    private async Task FlattenAsync()
    {
        var suggested = Path.GetFileNameWithoutExtension(PdfPath) + " (flattened).pdf";
        var outPath = await FilePicker.SaveFileAsync("Save flattened PDF", suggested, FilePicker.Pdf, "pdf");
        if (outPath is null) return;

        await RunAsync(async () =>
        {
            int flattened = 0;
            await Task.Run(() =>
            {
                using var doc = OpenEditOrThrow();
                flattened = PdfFormService.Flatten(doc);
                doc.Save(outPath);
            });

            PdfPath = outPath;
            await ReloadAsync();
            SetStatus($"Flattened {flattened} field(s) — the form is no longer editable.", StatusKind.Success);
        }, "Flattening…");
    }

    private async Task SignAsync()
    {
        if (Owner is not { } owner) return;

        var block = Placements.FirstOrDefault(p => p.Tool == PlacementTool.Signature);

        var result = await SignDialog.ShowAsync(
            owner, block is not null, _signatureImage, SigningIdentityStore.SuggestName());
        if (result is null) return;

        // The dialog can capture a signature too — keep whatever it came back with.
        if (result.SignatureImage is { Length: > 0 } captured && !ReferenceEquals(captured, _signatureImage))
            SetSignatureImage(captured);

        var suggested = Path.GetFileNameWithoutExtension(PdfPath) + " (signed).pdf";
        var outPath = await FilePicker.SaveFileAsync("Save signed PDF", suggested, FilePicker.Pdf, "pdf");
        if (outPath is null) return;

        await RunAsync(async () =>
        {
            var opts = new SignOptions
            {
                // A digital ID on this computer is loaded from the Windows store by thumbprint;
                // otherwise it comes from the certificate file.
                Certificate = string.IsNullOrEmpty(result.Thumbprint)
                    ? null : CertificateService.LoadFromStore(result.Thumbprint!),
                CertificatePath = result.CertificatePath,
                CertificatePassword = result.CertificatePassword,
                Reason = result.Reason,
                Location = result.Location,
                Contact = result.Contact,
                TimestampUrl = result.TimestampUrl,
                Visible = result.Visible && block is not null,
                PageIndex = block?.PageIndex ?? 0,
                Rectangle = block?.Rect ?? new XRect(56, 56, 220, 64),
                SignatureImage = _signatureImage,
            };

            string signer = await PdfSignService.SignAsync(PdfPath, opts, outPath);

            PdfPath = outPath;
            Placements.Clear();
            await ReloadAsync();

            SetStatus(
                SignatureIntact
                    ? $"Signed by {signer} — signature verified over the whole document."
                    : $"Signed by {signer}, but the signature did not verify.",
                SignatureIntact ? StatusKind.Success : StatusKind.Error);
        }, "Signing…");
    }

    // ---------------------------------------------------------------- guided signing: the walk

    /// <summary>
    /// Starts the guided session: gather who you're signing as (once), build the list of empty
    /// fields, and stop on the first one. Every field after that is fill-or-skip.
    /// </summary>
    private async Task StartSigningAsync()
    {
        if (Owner is not { } owner) return;

        // One trip to the signing dialog covers identity, appearance, reason and timestamp for the
        // whole session — you don't re-answer it per field.
        var choice = await SignDialog.ShowAsync(
            owner, hasSignatureBlock: true, _signatureImage, SigningIdentityStore.SuggestName(),
            guidedFieldCount: _pendingSignatures);
        if (choice is null) return;

        _choice = choice;
        if (choice.SignatureImage is { Length: > 0 } captured && !ReferenceEquals(captured, _signatureImage))
            SetSignatureImage(captured);

        await RunAsync(async () =>
        {
            string signer = choice.SignerName;
            var built = await Task.Run<List<WalkField>>(() =>
            {
                using var doc = OpenImport();
                if (doc is null) return [];
                return BuildWalk(PdfFormService.List(doc), signer);
            });

            _walk.Clear();
            _walk.AddRange(built);
            _fills.Clear();
            _toSign.Clear();
            _stepIndex = 0;
            _signedTemp = null;

            if (_walk.Count == 0)
            {
                SetStatus("This document has nothing left to fill or sign.", StatusKind.Info);
                return;
            }

            SessionActive = true;
            LoadStep();
            RaiseSessionState();
            SetStatus("Go through each field — fill it in, or skip the ones that aren't yours.", StatusKind.Info);
        }, "Preparing…");
    }

    /// <summary>Every empty input, in reading order (top of page 1 downwards). A field already
    /// carrying a value is left alone; a signature already signed is skipped.</summary>
    private static List<WalkField> BuildWalk(IReadOnlyList<FormField> all, string signerName)
    {
        string today = TodayFormatted();
        var walk = new List<WalkField>();

        foreach (var f in all)
        {
            if (f.ReadOnly || f.Rect is not { } rect) continue;

            switch (f.Kind)
            {
                case FormFieldKind.Signature when f.Value is null:
                    walk.Add(new WalkField(f.Name, f.Kind, f.PageIndex, rect, [], "", false));
                    break;

                case FormFieldKind.Text when string.IsNullOrEmpty(f.Value):
                    walk.Add(new WalkField(f.Name, f.Kind, f.PageIndex, rect, [], PrefillFor(f.Name, today, signerName), false, f.Multiline));
                    break;

                case FormFieldKind.ComboBox or FormFieldKind.ListBox:
                    walk.Add(new WalkField(f.Name, f.Kind, f.PageIndex, rect, f.Options,
                        f.Value ?? (f.Options.Count > 0 ? f.Options[0] : ""), false));
                    break;

                case FormFieldKind.CheckBox:
                    walk.Add(new WalkField(f.Name, f.Kind, f.PageIndex, rect, [], "",
                        string.Equals(f.Value, "Yes", StringComparison.OrdinalIgnoreCase)));
                    break;
            }
        }

        // Reading order: page, then top-to-bottom (PDF Y grows upwards), then left-to-right.
        return walk
            .OrderBy(w => w.PageIndex)
            .ThenByDescending(w => w.Rect.Y)
            .ThenBy(w => w.Rect.X)
            .ToList();
    }

    /// <summary>What a text field's editor starts with: a date line offers today; a signature name
    /// line offers the signer's name; everything else starts blank.</summary>
    private static string PrefillFor(string fieldName, string today, string signerName)
    {
        if (IsDateFieldName(fieldName)) return today;
        string n = new(fieldName.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
        if (n.Contains("name") && n.Contains("sign")) return signerName;
        return "";
    }

    /// <summary>A crude but effective heuristic: does the field's internal name look like a date?</summary>
    private static bool IsDateFieldName(string fieldName)
    {
        string n = new(fieldName.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
        return n.Contains("date") || n.Contains("dob") || n.Contains("dated");
    }

    /// <summary>Today's date in the format this computer is configured to use.</summary>
    private static string TodayFormatted() => DateTime.Now.ToString("d", CultureInfo.CurrentCulture);

    /// <summary>Points the viewer at the current step's field and primes its editor.</summary>
    private void LoadStep()
    {
        if (Step is not { } s) return;

        CurrentPage = s.PageIndex;
        SetActiveHighlight(s.PageIndex, s.Rect);

        StepValue = s.Prefill;
        StepChecked = s.PrefillChecked;

        StepOptions.Clear();
        foreach (var o in s.Options) StepOptions.Add(o);
        StepSelectedOption = s.Options.Count > 0
            ? (s.Options.Contains(s.Prefill) ? s.Prefill : s.Options[0])
            : null;

        OnPropertyChanged(nameof(StepFieldLabel));
        OnPropertyChanged(nameof(StepInstruction));
        OnPropertyChanged(nameof(StepIsText));
        OnPropertyChanged(nameof(StepIsChoice));
        OnPropertyChanged(nameof(StepIsCheck));
        OnPropertyChanged(nameof(StepIsSignature));
        OnPropertyChanged(nameof(StepIsDate));
        OnPropertyChanged(nameof(StepIsMultiline));
        OnPropertyChanged(nameof(StepFillLabel));
        OnPropertyChanged(nameof(StepTitle));
        OnPropertyChanged(nameof(SessionProgress));
        OnPropertyChanged(nameof(CompletedStepPreviewsOnPage));
    }

    /// <summary>Records the current field's value (or the intent to sign it) and moves on.</summary>
    private async Task FillStepAsync()
    {
        if (Step is { } s)
        {
            switch (s.Kind)
            {
                case FormFieldKind.Signature:
                    _toSign.Add(s.Name);
                    break;

                case FormFieldKind.CheckBox:
                    _fills[s.Name] = StepChecked ? "yes" : "off";
                    break;

                case FormFieldKind.ComboBox or FormFieldKind.ListBox:
                    if (!string.IsNullOrEmpty(StepSelectedOption)) _fills[s.Name] = StepSelectedOption!;
                    break;

                default:
                    var v = (StepValue ?? "").Trim();
                    if (v.Length > 0) _fills[s.Name] = v;
                    break;
            }
        }

        await AdvanceAsync();
    }

    private async Task SkipStepAsync() => await AdvanceAsync();

    private async Task AdvanceAsync()
    {
        _stepIndex++;
        if (_stepIndex >= _walk.Count)
        {
            await FinishSessionAsync();
            return;
        }
        LoadStep();
        RaiseSessionState();
    }

    /// <summary>The user backed out — throw the session away (nothing was written).</summary>
    private void CancelSession()
    {
        ResetSession();
        RaiseSessionState();
        SetStatus("Signing cancelled — nothing was changed.", StatusKind.Info);
    }

    private void ResetSession()
    {
        SessionActive = false;
        _walk.Clear();
        _fills.Clear();
        _toSign.Clear();
        _stepIndex = 0;
        _choice = null;
        SetActiveHighlight(-1, null);
        OnPropertyChanged(nameof(CompletedStepPreviewsOnPage));
    }

    // ---------------------------------------------------------------- guided signing: apply + save

    /// <summary>
    /// Walk complete: apply everything the user chose. Fills on an as-yet-unsigned document go in
    /// with a normal save; once a signature is involved, each signature is an incremental update
    /// that preserves the ones before it, and the first one carries the fills so they're covered.
    /// </summary>
    private async Task FinishSessionAsync()
    {
        SessionActive = false;
        SetActiveHighlight(-1, null);
        RaiseSessionState();

        if (_choice is not { } choice) { ResetSession(); return; }

        int fillsCount = _fills.Count, signCount = _toSign.Count;
        if (fillsCount == 0 && signCount == 0)
        {
            SetStatus("Nothing was filled in or signed.", StatusKind.Info);
            ResetSession();
            return;
        }

        _applying = true;   // hide the call-to-action banner while we write the result
        RaiseSessionState();

        string signer = "";
        await RunAsync(async () =>
        {
            var dir = SessionTempDir();
            string working = Path.Combine(dir, "step-0.pdf");
            File.Copy(PdfPath, working, overwrite: true);

            // Fills on an unsigned document: a plain save handles every field type and there is no
            // signature to invalidate.
            bool fillsDone = false;
            if (fillsCount > 0 && !_openedSigned)
            {
                string filled = Path.Combine(dir, "filled.pdf");
                var fills = new Dictionary<string, string>(_fills, StringComparer.Ordinal);
                await Task.Run(() =>
                {
                    using var doc = OpenEditPath(working);
                    PdfFormService.Fill(doc, fills, out _, lockFilled: true);
                    doc.Save(filled);
                });
                working = filled;
                fillsDone = true;
            }

            // An already-signed document with entries but no new signature can't take them: a plain
            // save would break the existing signature, and there's no signature to carry them.
            if (fillsCount > 0 && !fillsDone && signCount == 0)
            {
                SetStatus(
                    "This document is already signed, so your entries need a signature to go with them. "
                    + "Run through again and sign at least one field.", StatusKind.Error);
                ResetSession();
                return;
            }

            for (int i = 0; i < _toSign.Count; i++)
            {
                string name = _toSign[i];
                SetStatus($"Signing {i + 1} of {_toSign.Count}…");

                // The first signature carries any fills that weren't already saved in (i.e. on an
                // already-signed document), so one incremental update records them together.
                List<(string, string)>? companions = !fillsDone && i == 0
                    ? _fills.Select(kv => (kv.Key, kv.Value)).ToList()
                    : null;

                var opts = BuildSignOptions(choice, name);
                string next = Path.Combine(dir, $"sign-{i + 1}.pdf");
                string from = working;
                signer = await Task.Run(() => PdfIncrementalSigner.SignFieldAsync(from, name, opts, next, companions));
                working = next;
            }

            _signedTemp = working;
        }, "Applying…");

        _applying = false;
        RaiseSessionState();
        if (_signedTemp is null) { ResetSession(); return; }   // the edge case above bailed out

        // Deliberately NOT calling ResetSession() here: the result is only on disk in a temp file
        // until the user saves it, and _stepIndex has just advanced past the final step, so the
        // overlay needs telling to keep (and now fully include) what was filled in — otherwise the
        // preview would flash back to the original, unfilled page right as the save prompt appears.
        // ResetSession() runs once the result is actually saved (or a different file is opened).
        OnPropertyChanged(nameof(CompletedStepPreviewsOnPage));

        // "You're done — let's save it."
        if (Owner is { } owner)
        {
            var save = await SignedDialog.ShowAsync(owner, signCount > 0, signCount, fillsCount, signer);
            if (save == true) { await SaveSignedAsync(); return; }
        }

        SetStatus(
            signCount > 0
                ? "Your document is signed. Click “Save signed PDF…” when you're ready."
                : "Your form is filled in. Click “Save…” when you're ready.",
            StatusKind.Success);
        RaiseSessionState();
    }

    /// <summary>Copies the finished document to a location the user picks, then reopens it.</summary>
    private async Task SaveSignedAsync()
    {
        if (_signedTemp is not { } temp || !File.Exists(temp)) return;

        var suggested = Path.GetFileNameWithoutExtension(PdfPath) + " (signed).pdf";
        var outPath = await FilePicker.SaveFileAsync("Save signed PDF", suggested, FilePicker.Pdf, "pdf");
        if (outPath is null) return;

        await RunAsync(async () =>
        {
            await Task.Run(() => File.Copy(temp, outPath, overwrite: true));
            _signedTemp = null;
            PdfPath = outPath;
            Placements.Clear();
            // The walk's own overlay has done its job — the reload below rasterises the real,
            // now-saved content instead, so drop the stand-in before it doubles up with it.
            ResetSession();
            await ReloadAsync();
            SetStatus($"Saved → {Path.GetFileName(outPath)}", StatusKind.Success);
        }, "Saving…");
    }

    private SignOptions BuildSignOptions(SignDialog.Result choice, string fieldName) => new()
    {
        Certificate = string.IsNullOrEmpty(choice.Thumbprint)
            ? null : CertificateService.LoadFromStore(choice.Thumbprint!),
        CertificatePath = choice.CertificatePath,
        CertificatePassword = choice.CertificatePassword,
        Reason = choice.Reason,
        Location = choice.Location,
        Contact = choice.Contact,
        TimestampUrl = choice.TimestampUrl,
        Visible = true,
        SignatureImage = _signatureImage,
        FieldName = fieldName,
    };

    private PdfDocument OpenEditPath(string path) =>
        PdfDocumentAccess.TryOpenForEdit(path, NullIfEmpty(Password), interactive: false)
        ?? throw new InvalidOperationException("Could not open the working document to fill it in.");

    private static string SessionTempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "PDFStudio", "sign-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private void SetActiveHighlight(int page, XRect? rect)
    {
        _activePage = page;
        _activeRect = rect;
        OnPropertyChanged(nameof(ActiveHighlightPage));
        OnPropertyChanged(nameof(ActiveHighlightRect));
    }
}
