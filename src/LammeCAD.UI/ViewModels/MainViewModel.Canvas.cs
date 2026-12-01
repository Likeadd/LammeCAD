using System.Collections.ObjectModel;
using LammeCAD.Application;
using LammeCAD.Application.Appearance;
using LammeCAD.Application.Localization;
using LammeCAD.Rendering;

namespace LammeCAD.UI.ViewModels;

/// <summary>Canevas, onglets de folios et navigation du diagnostic (spec 18 § 7, L7-f). État de vue seulement : aucune transaction.</summary>
public sealed partial class MainViewModel
{
    public const int MaxFolioTabs = 30;

    /// <summary>Folios activés, du plus ancien au plus récent (choix de l'onglet à retirer au-delà de <see cref="MaxFolioTabs"/>).</summary>
    private readonly List<FolioViewModel> _tabRecency = new();
    private bool _objectSnap = true;

    /// <summary>Onglets de documents ouverts (hors document : jamais persistés, aucun <c>ChangeSet</c>).</summary>
    public ObservableCollection<FolioViewModel> OpenFolios { get; } = new();

    private void OpenFolioTab(FolioViewModel folio)
    {
        _tabRecency.Remove(folio);
        _tabRecency.Add(folio);
        if (OpenFolios.Contains(folio)) return;
        if (OpenFolios.Count >= MaxFolioTabs && _tabRecency.FirstOrDefault(f => f != folio && f != _active && OpenFolios.Contains(f)) is { } oldest)
            DropFolioTab(oldest);
        OpenFolios.Add(folio);
        NotifyTabs();
    }

    /// <summary>Retire l'onglet sans toucher au folio ; libère son image en cache.</summary>
    private void DropFolioTab(FolioViewModel folio)
    {
        if (!OpenFolios.Remove(folio)) return;
        folio.RasterCache.Release(folio.FolioId);
        NotifyTabs();
    }

    private void ClearFolioTabs()
    {
        while (OpenFolios.Count > 0) OpenFolios.RemoveAt(OpenFolios.Count - 1);   // un par un : AvalonDock suit les retraits, pas la réinitialisation
        _tabRecency.Clear();
    }

    private void NotifyTabs()
    {
        foreach (var f in OpenFolios) f.RaiseCanCloseTab();
    }

    /// <summary>Ferme l'onglet d'un folio (le folio n'est jamais supprimé). Faux pour le dernier onglet ou un folio non ouvert.</summary>
    public bool CloseFolioTab(FolioViewModel folio)
    {
        int i = OpenFolios.IndexOf(folio);
        if (i < 0 || OpenFolios.Count <= 1) return false;
        if (ReferenceEquals(_active, folio)) ActiveFolio = OpenFolios[i == 0 ? 1 : i - 1];
        DropFolioTab(folio);
        _tabRecency.Remove(folio);
        return true;
    }

    /// <summary>Accrochage aux objets : préférence de vue, reportée sur l'accrocheur de chaque document.</summary>
    public bool ObjectSnapEnabled
    {
        get => _objectSnap;
        set
        {
            _objectSnap = value;
            Snapper.ObjectSnapEnabled = value;
            OnPropertyChanged();
            foreach (var f in Folios) f.RaiseRedraw();
        }
    }

    /// <summary>
    /// Fond de l'espace CAO (autour du papier) : en interface sombre avec la palette sombre intégrée, le gris neutre est remplacé à l'affichage par le
    /// jeton de fond de l'interface. Palette de folio, impression, exports et couleur choisie par l'utilisateur inchangés.
    /// </summary>
    public Theme CanvasTheme(Theme folio)
    {
        var chosen = _appearance.Folio;
        if (_activeMode != ThemeMode.Dark || chosen.Source != FolioSource.FollowInterface || chosen.Overrides?.Background != null) return folio;
        return folio with { Background = FolioThemeMapper.ToSk(Tokens.Bg) };
    }

    // ---------- diagnostic ----------

    /// <summary>
    /// Navigation depuis une ligne du diagnostic (anomalie, repérage, câblage, raccordement, vérification). Faux, avec un message au journal, si
    /// l'objet n'existe plus ou n'est pas localisable.
    /// </summary>
    public bool NavigateToDiagnostic(object row)
    {
        var (found, message) = row switch
        {
            IssueRow r => (NavigateTo(r), "mainwindowxaml.005"),
            TagIssueRow r => (NavigateTo(r), "mainwindowxaml.003"),
            ElectricalIssueRow r => (NavigateTo(r), "mainwindowxaml.002"),
            ConnectionTableRow r => (NavigateToConnection(r), "diag.connection.missing"),
            FindingRow r => (NavigateToFinding(r), "mainwindowxaml.004"),
            _ => (false, "diag.connection.missing"),
        };
        if (!found) Log(Text.Get(message));
        return found;
    }

    private bool NavigateToConnection(ConnectionTableRow row) =>
        (ElectricalNavigation.DrawingTarget(Doc, row.Item) is { } drawn && NavigateTo(drawn)) || GoToEntity(row.Item);
}
