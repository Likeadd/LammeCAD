using System.Windows;
using System.Windows.Controls;
using AvalonDock;
using AvalonDock.Layout;

namespace LammeCAD.UI;

/// <summary>
/// Masquage rapide d'un panneau seul dans son volet (P26, spec 18 § 9 : afficher/masquer sous 100 ms). Avec AvalonDock 4.72, <see cref="LayoutAnchorable.Hide"/>
/// vide le volet et le réaffichage le rend de nouveau visible : les grilles parentes sont alors reconstruites jusqu'à la racine (tout l'arbre visuel,
/// documents compris, est détaché puis rattaché : ≈ 200 ms). Ici le modèle n'est pas touché : le panneau reste dans son volet et le volet est replié
/// à l'écran (ligne ou colonne de grille à zéro, contrôle replié, séparateurs voisins masqués selon la règle même d'AvalonDock pour un volet invisible).
/// L'état « replié » appartient à l'application ; il est converti en masquage AvalonDock réel avant toute sérialisation (<see cref="Materialize"/>),
/// donc une disposition enregistrée est identique à celle d'un masquage réel. Les grilles reconstruites par AvalonDock (redimensionnement, changement
/// de disposition) sont repliées de nouveau dans la même passe de mise en page (<see cref="UIElement.LayoutUpdated"/>), avant le rendu.
/// </summary>
internal sealed class DockCollapse
{
    private readonly DockingManager _dock;
    private readonly HashSet<LayoutAnchorable> _collapsed = new();
    private Dictionary<DefinitionBase, (GridLength Size, double Min)> _saved = new();
    private HashSet<UIElement> _hidden = new();

    public DockCollapse(DockingManager dock)
    {
        _dock = dock;
        dock.LayoutUpdated += (_, _) => { if (_collapsed.Count > 0 || _saved.Count > 0 || _hidden.Count > 0) Apply(); };
    }

    /// <summary>Panneau replié par l'application (et toujours repliable : sinon il est retiré de l'état au prochain <see cref="Apply"/>).</summary>
    public bool IsCollapsed(LayoutAnchorable a) => _collapsed.Contains(a) && Eligible(a);

    /// <summary>Panneaux actuellement repliés.</summary>
    public IReadOnlyCollection<LayoutAnchorable> Collapsed => _collapsed;

    /// <summary>Replie un panneau ancré seul dans son volet ; faux si ce n'est pas le cas (onglet partagé, flottant, replié sur un bord, masqué).</summary>
    public bool TryCollapse(LayoutAnchorable a)
    {
        if (!Eligible(a)) return false;
        _collapsed.Add(a);
        Apply();
        return true;
    }

    public void Expand(LayoutAnchorable a)
    {
        if (_collapsed.Remove(a)) Apply();
    }

    /// <summary>Convertit les replis en masquages AvalonDock réels (avant une sérialisation ou un changement de disposition).</summary>
    public void Materialize()
    {
        if (_collapsed.Count == 0) return;
        var panels = _collapsed.Where(Eligible).ToList();
        _collapsed.Clear();
        Apply();
        foreach (var a in panels) a.Hide();
    }

    /// <summary>
    /// Précharge les panneaux masqués par une disposition chargée : le premier <see cref="LayoutAnchorable.Show"/> d'un panneau masqué crée et mesure
    /// son contenu (≈ 125 ms avec la reconstruction des grilles). Ici le panneau est montré puis replié dans la même passe, avant tout rendu ; son
    /// ouverture ultérieure suit le chemin du repli (<see cref="Expand"/>). Un panneau qui ne revient pas seul dans son volet est remasqué
    /// aussitôt (un volet partagé n'est pas reconstruit à l'ouverture, donc rien à précharger).
    /// </summary>
    public void PreloadHidden()
    {
        foreach (var a in _dock.Layout.Hidden.ToList())
        {
            a.Show();   // sans ancien volet mémorisé, le panneau reste masqué
            if (a.IsHidden) continue;
            if (!TryCollapse(a)) a.Hide();   // volet partagé, flottant ou sur un bord : état d'origine rétabli
        }
    }

    private bool Eligible(LayoutAnchorable a) =>
        ReferenceEquals(a.Root, _dock.Layout) && !a.IsHidden && !a.IsAutoHidden && !a.IsFloating && a.Parent is LayoutAnchorablePane { ChildrenCount: 1 };

    /// <summary>
    /// Retire de l'état les panneaux qui ne sont plus repliables. Un panneau rejoint dans son volet par un autre contenu reste masqué pour l'utilisateur :
    /// il est masqué réellement (le volet reste visible, sans reconstruction des grilles). Disposition remplacée, panneau flottant ou sur un bord : retiré.
    /// </summary>
    private void Validate()
    {
        if (_collapsed.Count == 0) return;
        foreach (var a in _collapsed.Where(a => !Eligible(a)).ToList())
        {
            _collapsed.Remove(a);
            if (ReferenceEquals(a.Root, _dock.Layout) && !a.IsHidden && !a.IsAutoHidden && !a.IsFloating && a.Parent is LayoutAnchorablePane { ChildrenCount: > 1 }) a.Hide();
        }
    }

    /// <summary>Aligne l'écran sur l'état replié : seules les valeurs qui diffèrent sont écrites (sans effet, donc sans nouvelle passe de mise en page).</summary>
    internal void Apply()
    {
        Validate();
        var saved = new Dictionary<DefinitionBase, (GridLength, double)>();
        var hidden = new HashSet<UIElement>();
        if (_dock.LayoutRootPanel is { } root) Visit(root, saved, hidden);
        foreach (var (def, value) in _saved)
            if (!saved.ContainsKey(def)) Set(def, value.Size, value.Min);
        foreach (var e in _hidden)
            if (!hidden.Contains(e)) e.ClearValue(UIElement.VisibilityProperty);
        foreach (var e in hidden)
            if (e.Visibility != Visibility.Collapsed) e.Visibility = Visibility.Collapsed;
        _saved = saved;
        _hidden = hidden;
    }

    /// <summary>Parcourt une grille d'AvalonDock ; rend vrai si l'un de ses enfants reste visible à l'écran.</summary>
    private bool Visit(Grid grid, Dictionary<DefinitionBase, (GridLength, double)> saved, HashSet<UIElement> hidden)
    {
        bool horizontal = ((ILayoutControl)grid).Model is ILayoutOrientableGroup { Orientation: Orientation.Horizontal };
        var items = grid.Children.OfType<UIElement>().Select(e => (Element: e, Index: horizontal ? Grid.GetColumn(e) : Grid.GetRow(e))).OrderBy(x => x.Index).ToList();
        int n = items.Count;
        var isChild = new bool[n];
        var model = new bool[n];   // visible pour AvalonDock
        var shown = new bool[n];   // visible à l'écran
        for (int i = 0; i < n; i++)
        {
            if (items[i].Element is not ILayoutControl lc) continue;
            isChild[i] = true;
            model[i] = IsVisible(lc.Model);
            shown[i] = model[i] && (items[i].Element is Grid nested and ILayoutControl ? Visit(nested, saved, hidden)
                : !(lc.Model is LayoutAnchorablePane { ChildrenCount: 1 } pane && pane.Children[0] is LayoutAnchorable a && _collapsed.Contains(a)));
        }
        for (int i = 0; i < n; i++)
        {
            bool collapse;
            if (isChild[i]) collapse = model[i] && !shown[i];
            else
            {
                // séparateur : AvalonDock l'affiche si l'enfant précédent est visible et qu'un enfant visible suit
                int prev = Array.FindLastIndex(isChild, i, c => c);
                bool avalon = prev >= 0 && model[prev] && Enumerable.Range(i + 1, n - i - 1).Any(k => isChild[k] && model[k]);
                bool wanted = prev >= 0 && shown[prev] && Enumerable.Range(i + 1, n - i - 1).Any(k => isChild[k] && shown[k]);
                collapse = avalon && !wanted;
            }
            if (!collapse) continue;
            hidden.Add(items[i].Element);
            int index = items[i].Index;
            DefinitionBase? def = horizontal ? (index < grid.ColumnDefinitions.Count ? grid.ColumnDefinitions[index] : null)
                : (index < grid.RowDefinitions.Count ? grid.RowDefinitions[index] : null);
            if (def == null) continue;
            saved[def] = _saved.TryGetValue(def, out var before) ? before : Read(def);
            Set(def, new GridLength(0), 0);
        }
        return Enumerable.Range(0, n).Any(i => isChild[i] && shown[i]);
    }

    private static bool IsVisible(ILayoutElement model) => model switch
    {
        LayoutAnchorablePane p => p.IsVisible,
        LayoutAnchorablePaneGroup g => g.IsVisible,
        LayoutDocumentPane d => d.IsVisible,
        LayoutDocumentPaneGroup dg => dg.IsVisible,
        LayoutPanel lp => lp.IsVisible,
        _ => true,
    };

    private static (GridLength, double) Read(DefinitionBase def) => def switch
    {
        ColumnDefinition c => (c.Width, c.MinWidth),
        RowDefinition r => (r.Height, r.MinHeight),
        _ => (new GridLength(0), 0),
    };

    private static void Set(DefinitionBase def, GridLength size, double min)
    {
        if (def is ColumnDefinition c)
        {
            if (c.Width != size) c.Width = size;
            if (c.MinWidth != min) c.MinWidth = min;
        }
        else if (def is RowDefinition r)
        {
            if (r.Height != size) r.Height = size;
            if (r.MinHeight != min) r.MinHeight = min;
        }
    }
}
