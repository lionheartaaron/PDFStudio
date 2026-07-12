using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;

namespace PdfStudio.Gui.Views.Dialogs;

/// <summary>
/// The end-of-session celebration: the document is done, now save it. Returns <c>true</c> when the
/// user wants to save now (the caller opens the save picker), <c>false</c> to save later, and
/// <c>null</c> if it was dismissed.
/// </summary>
public partial class SignedDialog : Window
{
    private readonly TextBlock _emoji, _headline, _detail;
    private readonly Button _saveButton;

    public SignedDialog() : this(true, 1, 0, "") { }

    /// <param name="signed">True when at least one signature was applied (vs. a form-fill only).</param>
    /// <param name="signatures">How many signatures were applied.</param>
    /// <param name="fills">How many other fields were filled in.</param>
    /// <param name="signer">The name the signatures were made under.</param>
    public SignedDialog(bool signed, int signatures, int fills, string signer)
    {
        AvaloniaXamlLoader.Load(this);

        _emoji = this.FindControl<TextBlock>("Emoji")!;
        _headline = this.FindControl<TextBlock>("Headline")!;
        _detail = this.FindControl<TextBlock>("Detail")!;
        _saveButton = this.FindControl<Button>("SaveButton")!;

        _emoji.Text = signed ? "🎉" : "✅";
        _headline.Text = signed ? "Your document is signed!" : "Your form is filled in!";
        _saveButton.Content = signed ? "Save signed PDF…" : "Save PDF…";

        _detail.Text = Summary(signed, signatures, fills, signer);
    }

    private static string Summary(bool signed, int signatures, int fills, string signer)
    {
        var parts = new List<string>();
        if (signatures > 0)
            parts.Add(signatures == 1 ? "1 signature" : $"{signatures} signatures");
        if (fills > 0)
            parts.Add(fills == 1 ? "1 field filled in" : $"{fills} fields filled in");

        string what = parts.Count == 0 ? "Done" : string.Join(" · ", parts);
        return signed && !string.IsNullOrWhiteSpace(signer)
            ? $"{what}, signed as {signer}."
            : $"{what}.";
    }

    private void OnSave(object? sender, RoutedEventArgs e) => Close(true);
    private void OnLater(object? sender, RoutedEventArgs e) => Close(false);

    /// <summary>Shows the dialog. <c>true</c> = save now, <c>false</c> = later, <c>null</c> = dismissed.</summary>
    public static Task<bool?> ShowAsync(Window owner, bool signed, int signatures, int fills, string signer) =>
        new SignedDialog(signed, signatures, fills, signer).ShowDialog<bool?>(owner);
}
