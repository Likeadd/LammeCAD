using CommunityToolkit.Mvvm.ComponentModel;
using VoltCAD.Application.Localization;
using VoltCAD.Application.Navigation;

namespace VoltCAD.UI.ViewModels;

/// <summary>Habillage de la fenêtre (spec 19) : « Épuré » (rail, panneau volant, éléments flottants) ou « Classique » (disposition P17).</summary>
public enum InterfaceMode { Epure, Classic }

/// <summary>
/// État de vue de l'interface épurée (spec 19) : habillage, rail d'espaces de travail et panneau volant. Hors document : jamais d'annulation,
/// mémorisé dans <c>ui.json</c>. Aucune logique de dessin ni de document.
/// </summary>
public sealed class ChromeViewModel : ObservableObject
{
    private readonly MainViewModel _main;
    private InterfaceMode _mode;
    private string? _openSpace;

    public ChromeViewModel(MainViewModel main)
    {
        _main = main;
        var prefs = main.UiPrefs;
        var saved = prefs.Interface is "epure" or "classic" ? prefs.Interface : null;
        var chosen = saved ?? (main.InitialInterface is "epure" or "classic" ? main.InitialInterface : null);
        IsFirstRun = chosen == null;
        _mode = chosen == "classic" ? InterfaceMode.Classic : InterfaceMode.Epure;
        _openSpace = RailCatalog.Find(prefs.RailSpace)?.Id;
    }

    /// <summary>Aucun habillage enregistré : la fenêtre applique la disposition « Épuré » au premier affichage (les dispositions enregistrées ne sont pas touchées).</summary>
    public bool IsFirstRun { get; private set; }

    public InterfaceMode Mode => _mode;
    public bool IsEpure => _mode == InterfaceMode.Epure;
    public bool IsClassic => _mode == InterfaceMode.Classic;

    /// <summary>Change d'habillage et le mémorise.</summary>
    public void SetMode(InterfaceMode mode)
    {
        IsFirstRun = false;
        if (_mode != mode)
        {
            _mode = mode;
            OnPropertyChanged(nameof(Mode));
            OnPropertyChanged(nameof(IsEpure));
            OnPropertyChanged(nameof(IsClassic));
            OnPropertyChanged(nameof(IsFlyoutOpen));
        }
        _main.UiPrefs.Interface = mode == InterfaceMode.Epure ? "epure" : "classic";
        _main.SaveUiPrefs();
    }

    // ---------- rail et panneau volant ----------

    public IReadOnlyList<RailSpace> Spaces => RailCatalog.Spaces;

    /// <summary>Espace ouvert (mémorisé d'une session à l'autre), nul = panneau volant fermé.</summary>
    public string? OpenSpaceId => _openSpace;

    public RailSpace? OpenSpace => RailCatalog.Find(_openSpace);

    /// <summary>Le panneau volant est visible : habillage épuré et un espace ouvert.</summary>
    public bool IsFlyoutOpen => IsEpure && _openSpace != null;

    /// <summary>Ouvre un espace (identifiant inconnu ignoré, faux rendu).</summary>
    public bool Open(string id)
    {
        if (RailCatalog.Find(id) == null) return false;
        Set(id);
        return true;
    }

    public void Close() => Set(null);

    /// <summary>Re-clic sur l'espace actif : ferme ; sinon ouvre.</summary>
    public void Toggle(string id)
    {
        if (RailCatalog.Find(id) == null) return;
        Set(_openSpace == id ? null : id);
    }

    private void Set(string? id)
    {
        if (_openSpace == id) return;
        _openSpace = id;
        OnPropertyChanged(nameof(OpenSpaceId));
        OnPropertyChanged(nameof(OpenSpace));
        OnPropertyChanged(nameof(IsFlyoutOpen));
        _main.UiPrefs.RailSpace = id;
        _main.SaveUiPrefs();
    }

    /// <summary>Tuiles d'un espace : seules les commandes qui existent dans le registre (aucun bouton mort).</summary>
    public IReadOnlyList<string> TilesOf(RailSpace space) => space.TileCommands.Where(id => _main.Registry.Find(id) != null).ToList();

    /// <summary>Libellé court d'une tuile (clé <c>chrome.tile.&lt;id&gt;</c>), à défaut le titre du registre sans points de suspension.</summary>
    public string TileTitle(string commandId)
    {
        var key = "chrome.tile." + commandId;
        return Text.Has(key, Text.Current) ? Text.Get(key) : MenuBuilder.PlainName(_main.Registry.Title(commandId)).Replace("…", "");
    }
}
