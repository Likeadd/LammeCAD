using CommunityToolkit.Mvvm.ComponentModel;
using LammeCAD.Application.Localization;
using LammeCAD.Application.Navigation;

namespace LammeCAD.UI.ViewModels;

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
        LoadFloating();
    }

    // ---------- éléments flottants (spec 19 § 4 à 7, personnalisation) ----------

    private bool _showDock, _showCard, _showMiniBar, _showStatusBar, _showRailLabels, _cardPinned, _showToolBar;
    private List<string>? _dock;
    private HashSet<string>? _iconIds;

    private void LoadFloating()
    {
        var p = _main.UiPrefs;
        _showDock = p.ShowDock ?? true;
        _showCard = p.ShowCard ?? true;
        _showMiniBar = p.ShowMiniBar ?? true;
        _showStatusBar = p.ShowStatusBar ?? false;
        _showToolBar = p.ShowToolBar ?? true;
        _showRailLabels = p.ShowRailLabels ?? true;
        _cardPinned = p.CardPinned ?? true;   // panneau Propriétés ancré par défaut
        _dock = p.DockTools?.ToList();
    }

    /// <summary>Dock d'outils flottant affiché (Affichage › Interface).</summary>
    public bool ShowDock { get => _showDock; set => Flag(ref _showDock, value, v => _main.UiPrefs.ShowDock = v); }

    /// <summary>Carte de propriétés flottante autorisée.</summary>
    public bool ShowCard { get => _showCard; set => Flag(ref _showCard, value, v => _main.UiPrefs.ShowCard = v); }

    /// <summary>Mini-barre contextuelle flottante autorisée.</summary>
    public bool ShowMiniBar { get => _showMiniBar; set => Flag(ref _showMiniBar, value, v => _main.UiPrefs.ShowMiniBar = v); }

    /// <summary>Barre d'état classique affichée en bas de la fenêtre (en épuré ses informations sont en surimpression bas-gauche).</summary>
    public bool ShowStatusBar { get => _showStatusBar; set => Flag(ref _showStatusBar, value, v => _main.UiPrefs.ShowStatusBar = v); }

    /// <summary>Barre d'outils de fichier (boutons du haut) affichée ; masquée, les menus, la recherche et les raccourcis restent.</summary>
    public bool ShowToolBar { get => _showToolBar; set => Flag(ref _showToolBar, value, v => _main.UiPrefs.ShowToolBar = v); }

    /// <summary>Libellés courts sous les icônes du rail.</summary>
    public bool ShowRailLabels { get => _showRailLabels; set => Flag(ref _showRailLabels, value, v => _main.UiPrefs.ShowRailLabels = v); }

    /// <summary>Carte de propriétés épinglée : elle reste ouverte sans sélection.</summary>
    public bool CardPinned { get => _cardPinned; set => Flag(ref _cardPinned, value, v => _main.UiPrefs.CardPinned = v); }

    private void Flag(ref bool field, bool value, Action<bool> store, [System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        if (field == value) return;
        field = value;
        store(value);
        OnPropertyChanged(name);
        _main.SaveUiPrefs();
    }

    // ---------- dock d'outils ----------

    /// <summary>Remplace le test « la commande a une icône » (les icônes sont des ressources d'application : sans fenêtre, un test fournit le sien).</summary>
    public Func<string, bool>? IconPredicate { get; set; }

    private bool HasIcon(string id)
    {
        if (IconPredicate != null) return IconPredicate(id);
        _iconIds ??= IconIdsOf(MenuBuilder.LoadIcons());
        return _iconIds.Contains(id);
    }

    /// <summary>Identifiants de commande dont une icône existe (dictionnaire principal et dictionnaires de domaine fusionnés ; les surfaces <c>.fill</c> ne comptent pas).</summary>
    private static HashSet<string> IconIdsOf(System.Windows.ResourceDictionary icons)
    {
        var keys = new List<string>();
        void Collect(System.Windows.ResourceDictionary d)
        {
            keys.AddRange(d.Keys.OfType<string>());
            foreach (var m in d.MergedDictionaries) Collect(m);
        }
        Collect(icons);
        return keys.Where(k => k.StartsWith("Icon.", StringComparison.Ordinal) && !k.EndsWith(".fill", StringComparison.Ordinal))
            .Select(k => k["Icon.".Length..]).ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>Commandes du dock dans leur ordre : enregistrées (ou par défaut), limitées à celles qui existent encore dans le registre.</summary>
    public IReadOnlyList<string> DockTools => DockCatalog.Sanitize(_dock, id => _main.Registry.Find(id) != null);

    /// <summary>Commandes qu'on peut ajouter au dock : toute commande du registre qui a une icône, dans l'ordre des menus.</summary>
    public IReadOnlyList<string> DockCandidates() => _main.MenuOrder.Where(id => _main.Registry.Find(id) != null && HasIcon(id)).ToList();

    /// <summary>Ajoute une commande en fin de dock ; faux si elle n'existe pas, n'a pas d'icône, y est déjà ou si le dock est plein.</summary>
    public bool AddDockTool(string id)
    {
        var tools = DockTools.ToList();
        if (_main.Registry.Find(id) == null || !HasIcon(id) || tools.Contains(id) || tools.Count >= DockCatalog.MaxTools) return false;
        tools.Add(id);
        StoreDock(tools);
        return true;
    }

    public bool RemoveDockTool(string id)
    {
        var tools = DockTools.ToList();
        if (!tools.Remove(id)) return false;
        StoreDock(tools);
        return true;
    }

    /// <summary>Déplace une commande de <paramref name="delta"/> places (borné aux extrémités) ; faux si elle est absente ou ne bouge pas.</summary>
    public bool MoveDockTool(string id, int delta)
    {
        var tools = DockTools.ToList();
        int from = tools.IndexOf(id);
        if (from < 0) return false;
        int to = Math.Clamp(from + delta, 0, tools.Count - 1);
        if (to == from) return false;
        tools.RemoveAt(from);
        tools.Insert(to, id);
        StoreDock(tools);
        return true;
    }

    /// <summary>Rétablit les outils par défaut.</summary>
    public void ResetDockTools()
    {
        _dock = null;
        _main.UiPrefs.DockTools = null;
        OnPropertyChanged(nameof(DockTools));
        _main.SaveUiPrefs();
    }

    private void StoreDock(List<string> tools)
    {
        _dock = tools;
        _main.UiPrefs.DockTools = tools.ToList();
        OnPropertyChanged(nameof(DockTools));
        _main.SaveUiPrefs();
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

    private readonly object _saveLock = new();
    private bool _savePending;

    /// <summary>Écriture de <c>ui.json</c> regroupée (250 ms) : une rafale de clics sur le rail n'écrit qu'une fois, hors du fil de l'interface.</summary>
    private void ScheduleSave()
    {
        lock (_saveLock)
        {
            if (_savePending) return;
            _savePending = true;
        }
        Task.Delay(250).ContinueWith(_ => Flush());
    }

    /// <summary>Écrit tout de suite une écriture différée (fermeture de la fenêtre, tests).</summary>
    public void Flush()
    {
        lock (_saveLock)
        {
            if (!_savePending) return;
            _savePending = false;
            _main.SaveUiPrefs();
        }
    }

    /// <summary>Espaces du rail ; l'affichage simple n'en garde que quelques-uns.</summary>
    public IReadOnlyList<RailSpace> Spaces => _main.SimpleView ? RailCatalog.Spaces.Where(s => SimpleCommands.Spaces.Contains(s.Id)).ToList() : RailCatalog.Spaces;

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
        ScheduleSave();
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
