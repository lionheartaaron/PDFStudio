using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace PdfStudio.Gui.Mvvm;

/// <summary>Minimal <see cref="INotifyPropertyChanged"/> base for view models.</summary>
public abstract class ObservableObject : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    /// <summary>
    /// Assigns <paramref name="field"/> and raises change notifications when the value
    /// actually changes. Optionally raises change for <paramref name="also"/> dependent
    /// properties (e.g. computed labels).
    /// </summary>
    protected bool SetProperty<T>(
        ref T field, T value, [CallerMemberName] string? name = null, params string[] also)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        OnPropertyChanged(name);
        foreach (var dep in also) OnPropertyChanged(dep);
        return true;
    }
}
