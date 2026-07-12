using PdfStudio.Gui.Mvvm;

namespace PdfStudio.Gui.ViewModels;

/// <summary>How the current status message should read — drives the status line's colour and glyph.</summary>
public enum StatusKind { Info, Success, Error }

/// <summary>Shared busy/status plumbing for the tab view models.</summary>
public abstract class TabViewModelBase : ObservableObject
{
    private bool _isBusy;
    private string _status = "";
    private StatusKind _statusKind;

    /// <summary>True while a long operation runs; drives progress rings and disables actions.</summary>
    public bool IsBusy { get => _isBusy; set => SetProperty(ref _isBusy, value, nameof(IsBusy), nameof(IsIdle)); }
    public bool IsIdle => !_isBusy;

    /// <summary>The message shown in the tab's status line.</summary>
    public string Status { get => _status; set => SetProperty(ref _status, value, nameof(Status), nameof(HasStatus)); }
    public bool HasStatus => !string.IsNullOrEmpty(_status);

    /// <summary>The classification of the current status message.</summary>
    public StatusKind StatusKind
    {
        get => _statusKind;
        private set => SetProperty(ref _statusKind, value,
            nameof(StatusKind), nameof(StatusIsError), nameof(StatusIsSuccess), nameof(StatusGlyph));
    }

    /// <summary>When true the status line is styled as an error.</summary>
    public bool StatusIsError => _statusKind == StatusKind.Error;
    /// <summary>When true the status line is styled as a success.</summary>
    public bool StatusIsSuccess => _statusKind == StatusKind.Success;

    /// <summary>A small leading glyph that matches the status kind.</summary>
    public string StatusGlyph => _statusKind switch
    {
        StatusKind.Success => "✓", // ✓
        StatusKind.Error => "✕",   // ✕
        _ => "›",                    // ›
    };

    /// <summary>Sets the status line with an explicit kind (Info / Success / Error).</summary>
    protected void SetStatus(string message, StatusKind kind = StatusKind.Info)
    {
        Status = message;
        StatusKind = kind;
    }

    /// <summary>Back-compat overload: <c>SetStatus(msg, error: true)</c> maps onto <see cref="StatusKind"/>.</summary>
    protected void SetStatus(string message, bool error)
        => SetStatus(message, error ? StatusKind.Error : StatusKind.Info);

    /// <summary>
    /// Runs <paramref name="action"/> with the busy flag set, routing any exception to the
    /// status line so a failed operation never crashes the UI.
    /// </summary>
    protected async Task RunAsync(Func<Task> action, string? busyMessage = null)
    {
        if (IsBusy) return;
        IsBusy = true;
        if (busyMessage is not null) SetStatus(busyMessage);
        try { await action(); }
        catch (Exception ex) { SetStatus(ex.Message, StatusKind.Error); }
        finally { IsBusy = false; }
    }
}
