using VoltCAD.Application.Navigation;

namespace VoltCAD.UI.ViewModels;

/// <summary>Barre supérieure, navigation par domaine, recherche globale et barre d'état (spec 18 § 4, L7-c). État de vue seulement, hors document.</summary>
public sealed partial class MainViewModel
{
    private string _activeDomain = "schematic";
    private StatusViewModel? _statusVm;

    partial void RegisterShellCommands()
    {
        Reg("tools.search", "Rechercher…", "Outils", "F-17", "Ctrl+K", _ => Ui.ShowGlobalSearch(this));
        PropertyChanged += (_, e) => { if (e.PropertyName == nameof(Title)) OnPropertyChanged(nameof(ProjectDisplayName)); };
    }

    /// <summary>Nom du projet de la barre supérieure, suivi de « * » s'il est modifié.</summary>
    public string ProjectDisplayName =>
        (CurrentPath != null ? Path.GetFileName(CurrentPath) : Doc?.Info?.Name ?? "VoltCAD") + (Doc != null && IsModified ? " *" : "");

    /// <summary>Domaine affiché par la seconde rangée ; un identifiant inconnu est ignoré. Défaut : « Schématique » (outils de dessin visibles).</summary>
    public string ActiveDomain
    {
        get => _activeDomain;
        set { if (NavigationCatalog.Find(value) != null) SetProperty(ref _activeDomain, value); }
    }

    /// <summary>Commandes montrées pour un domaine, dans l'ordre des menus. « Schématique » commence par l'outil de sélection (menu Édition).</summary>
    public IReadOnlyList<string> DomainCommandIds(NavDomain domain)
    {
        var ids = NavigationCatalog.CommandsOf(domain, MenuOrder.Select(id => (id, Registry.Find(id)!.Menu))).ToList();
        if (domain.Id == "schematic" && Registry.Find("draw.select") != null) ids.Insert(0, "draw.select");
        return ids;
    }

    /// <summary>État de la barre d'état (créé au premier affichage).</summary>
    public StatusViewModel StatusBarState => _statusVm ??= new StatusViewModel(this);

    /// <summary>Navigation vers un constat ou une règle depuis la recherche : onglet « Vérification » du diagnostic.</summary>
    internal void ShowVerificationResults() => ResultsTabRequested?.Invoke(4);   // 4 = « Vérification », 5 = Journal
}
