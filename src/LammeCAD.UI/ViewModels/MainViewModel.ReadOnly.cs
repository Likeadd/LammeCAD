using System.Windows;
using System.Windows.Input;
using LammeCAD.Application.Localization;

namespace LammeCAD.UI.ViewModels;

/// <summary>Projet ouvert en lecture seule : bandeau explicite ; toute modification est refusée par le document lui-même.</summary>
public sealed partial class MainViewModel
{
    private string? _readOnlyReason;

    /// <summary>Vrai si le projet ouvert est en lecture seule.</summary>
    public bool IsReadOnly => Doc.IsReadOnly;

    public Visibility ReadOnlyBannerVisibility => Doc.IsReadOnly ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Motif et conduite à tenir (« Enregistrer sous » pour une copie modifiable).</summary>
    public string ReadOnlyBannerText => Doc.IsReadOnly ? Text.Get(_readOnlyReason ?? "ro.reason.user") + " " + Text.Get("ro.banner.hint") : "";

    /// <summary>Passe le document en lecture seule (<paramref name="reasonKey"/> = motif) ou le rend modifiable (nul).</summary>
    private void SetReadOnly(string? reasonKey)
    {
        Doc.IsReadOnly = reasonKey != null;
        _readOnlyReason = reasonKey;
        OnPropertyChanged(nameof(IsReadOnly));
        OnPropertyChanged(nameof(ReadOnlyBannerVisibility));
        OnPropertyChanged(nameof(ReadOnlyBannerText));
        OnPropertyChanged(nameof(Title));
        CommandManager.InvalidateRequerySuggested();
    }
}
