using LammeCAD.Application.Appearance;
using LammeCAD.Application.Localization;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using AvalonDock.Layout;
using AvalonDock.Layout.Serialization;
using LammeCAD.UI.ViewModels;
using LammeCAD.UI.Workspaces;

namespace LammeCAD.UI;

/// <summary>Modèle de contenu AvalonDock : le canevas pour les folios ; les panneaux ancrés (contrôles WPF directs) restent affichés tels quels.</summary>
public sealed class DockTemplateSelector : DataTemplateSelector
{
    public DataTemplate? FolioTemplate { get; set; }

    public override DataTemplate? SelectTemplate(object? item, DependencyObject container) => item is FolioViewModel ? FolioTemplate : null;
}

public partial class MainWindow : Window
{
    static MainWindow()
    {
        EventManager.RegisterClassHandler(typeof(AvalonDock.Controls.LayoutDocumentPaneControl), FrameworkElement.LoadedEvent, new RoutedEventHandler((s, _) => SetTabs((FrameworkElement)s, PaneTabsBottom((FrameworkElement)s), PaneTabsHidden((FrameworkElement)s))));
        // les contrôles de panneaux dérivent de TabControl : le style implicite à jetons ne s'applique pas aux types dérivés, leur bordure par défaut (#ACACAC) est donc liée au jeton
        foreach (var type in new[] { typeof(AvalonDock.Controls.LayoutAnchorablePaneControl), typeof(AvalonDock.Controls.LayoutDocumentPaneControl) })
            EventManager.RegisterClassHandler(type, FrameworkElement.LoadedEvent, new RoutedEventHandler((s, _) => ((Control)s).SetResourceReference(Control.BorderBrushProperty, "Volt.Border")));
    }

    /// <summary>
    /// Onglets de folios : le gabarit du thème AvalonDock place la bande d'onglets en première ligne d'une grille à deux lignes ; on échange les deux lignes
    /// une fois le gabarit appliqué (aucun gabarit de remplacement, le thème reste maître du reste). Sous le canevas en habillage classique, discrets en haut
    /// en habillage épuré (spec 19).
    /// </summary>
    internal static void TabsToBottom(FrameworkElement pane) => SetTabs(pane, true);

    internal static void SetTabs(FrameworkElement pane, bool bottom, bool hidden = false)
    {
        var wanted = hidden ? "tabs-custom" : bottom ? "tabs-bottom" : "tabs-top";
        if (pane.Tag is string current && current == wanted) return;
        if (pane is not Control c || c.Template?.FindName("HeaderPanel", c) is not FrameworkElement header) return;
        DependencyObject? child = header;
        while (child != null && VisualTreeHelper.GetParent(child) is { } parent && parent is not Grid { RowDefinitions.Count: 2 }) child = parent;
        if (child == null || VisualTreeHelper.GetParent(child) is not Grid grid || grid.RowDefinitions.Count != 2) return;
        grid.RowDefinitions[0].Height = bottom ? new GridLength(1, GridUnitType.Star) : GridLength.Auto;
        grid.RowDefinitions[1].Height = bottom ? GridLength.Auto : new GridLength(1, GridUnitType.Star);
        foreach (UIElement e in grid.Children) Grid.SetRow(e, ReferenceEquals(e, child) == bottom ? 1 : 0);
        if (child is UIElement headerHost) headerHost.Visibility = hidden ? Visibility.Collapsed : Visibility.Visible;   // épuré : bande remplacée par FolioTabsBar
        // épuré : zone CAO sans cadre
        if (hidden) ((Control)pane).BorderThickness = new Thickness(0); else ((Control)pane).ClearValue(Control.BorderThicknessProperty);
        pane.Tag = wanted;
    }

    /// <summary>Habillage courant de la fenêtre qui contient le volet (classique si le volet n'est dans aucune fenêtre principale).</summary>
    private static bool PaneTabsBottom(FrameworkElement pane) => Window.GetWindow(pane) is not MainWindow { _vm.Chrome.IsEpure: true };

    private static bool PaneTabsHidden(FrameworkElement pane) => Window.GetWindow(pane) is MainWindow { _vm.Chrome.IsEpure: true };

    /// <summary>Chevron de débordement d'une barre d'outils : visible seulement si des boutons débordent.</summary>
    internal static void HideEmptyOverflow(ToolBar bar)
    {
        if (bar.Template?.FindName("OverflowGrid", bar) is FrameworkElement grid)
            grid.SetBinding(VisibilityProperty, new Binding(nameof(ToolBar.HasOverflowItems)) { Source = bar, Converter = new BooleanToVisibilityConverter() });
    }

    private readonly MainViewModel _vm;
    private readonly string? _startupFile;

    // contrôles des panneaux lus par les tests (chemin d'accès stable malgré le découpage en panneaux, spec 18 § 2)
    internal Menu MainMenu => TopBar.MainMenu;
    internal ToolBar MainToolBar => TopBar.MainToolBar;
    internal Border CalcBanner => TopBar.CalcBanner;
    internal StatusBar MainStatusBar => Status.MainStatusBar;
    internal TextBlock StatusPath => Status.StatusPath;
    internal TabControl ExplorerTabs => Explorer.ExplorerTabs;
    internal ListBox FolioList => Explorer.FolioList;
    internal TextBox ExplorerFilterBox => Explorer.ExplorerFilterBox;
    internal TreeView ComponentTree => Explorer.ComponentTree;
    internal TreeView StripTree => Explorer.StripTree;
    internal TreeView CableTree => Explorer.CableTree;
    internal TreeView PlcTree => Explorer.PlcTree;
    internal ListView HistoryList => History.HistoryList;
    internal ListView LayersList => Layers.LayersList;
    internal TabControl ResultsTabs => Diagnostics.ResultsTabs;
    internal ListView IssuesList => Diagnostics.IssuesList;
    internal ListView TagIssuesList => Diagnostics.TagIssuesList;
    internal ListView ElectricalIssuesList => Diagnostics.ElectricalIssuesList;
    internal ListView ConnectionList => Diagnostics.ConnectionList;
    internal ListView FindingsList => Diagnostics.FindingsList;
    internal ListBox ResultsList => Diagnostics.ResultsList;
    internal TabControl PropsTabs => Inspector.PropsTabs;
    internal ItemsControl PropsList => Inspector.PropsList;
    internal TextBox LibSearch => Library.LibSearch;
    internal TreeView LibTree => Library.LibTree;
    internal SymbolPreviewCanvas Preview => PreviewHost.Preview;
    internal TextBlock PreviewEmpty => PreviewHost.PreviewEmpty;

    public MainWindow(MainViewModel vm, string? startupFile)
    {
        _vm = vm;
        _startupFile = startupFile;
        ChromeResources.Apply(vm.Tokens);   // jetons et gabarits d'application avant la construction (StaticResource BasedOn du XAML)
        InitializeComponent();
        InitFrame();
        DataContext = vm;
        vm.Owner = this;
        // les panneaux ancrés ne sont pas dans l'arbre logique de la fenêtre : le ViewModel leur est transmis par DataContext
        foreach (var panel in new FrameworkElement[] { Explorer, Library, Inspector, History, Layers, PreviewHost, Diagnostics }) panel.DataContext = vm;
        if (CollectionViewSource.GetDefaultView(vm.Folios) is ListCollectionView view)
        {
            view.SortDescriptions.Add(new SortDescription(nameof(FolioViewModel.Number), ListSortDirection.Ascending));
            view.IsLiveSorting = true;
            view.LiveSortingProperties.Add(nameof(FolioViewModel.Number));
        }

        TopBar.MainToolBar.Loaded += (s, _) => HideEmptyOverflow((ToolBar)s);
        vm.MenusChanged += BuildMenus;
        vm.ThemeChanged += ApplyTheme;
        vm.ExitRequested += Close;
        vm.FullScreenRequested += ToggleFullScreen;
        vm.ArrangeRequested += ArrangeFolios;
        // les panneaux sont retrouvés par ContentId : après le chargement d'une disposition, les éléments nommés du XAML ne sont plus dans l'arbre
        vm.LayersPanelToggleRequested += () => TogglePanel("layers");
        vm.TogglePanel = TogglePanel;
        vm.ShowPanel = ShowPanel;
        vm.PresetApplied += ShowPresetViews;
        vm.ResultsTabRequested += ShowResults;
        vm.ShowLibraryRequested += () => { ShowLibrary(); };
        // une demande dépassée est ignorée : sinon deux changements rapprochés (Ctrl+PageDown répété) s'échangent sans fin folio actif et onglet actif
        vm.ActivateRequested += f => Dispatcher.BeginInvoke(() => { if (ReferenceEquals(vm.ActiveFolio, f)) Dock.ActiveContent = f; });
        vm.Chrome.PropertyChanged += OnChromeChanged;
        vm.GettingStarted.PropertyChanged += OnGettingStartedChanged;
        DockFrame.SizeChanged += (_, _) => ClipDockFrame();
        BuildMenus();
        ApplyTheme();
        ApplyChrome();
        // Démarrage différé : la fenêtre s'affiche d'abord, la bibliothèque se charge en arrière-plan.
        Loaded += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => vm.Startup(_startupFile));
        _collapse = new DockCollapse(Dock);
        // espaces de travail : la disposition par défaut est capturée AVANT toute restauration de la dernière disposition
        RememberPanels();
        vm.CaptureLayout = CaptureLayout;
        vm.ApplyLayout = ApplyLayout;
        Loaded += (_, _) =>
        {
            if (AdaptToScreen && ScreenFit.WorkArea(this) is { } area) CompactForScreen(area.Height);
            vm.DefaultLayout ??= CaptureLayout();
            vm.StartLayout();
        };
    }

    /// <summary>Disposition adaptée à la hauteur de l'écran au premier affichage (posé par l'application ; les tests gardent la disposition fixe).</summary>
    internal static bool AdaptToScreen { get; set; }

    /// <summary>Hauteur d'écran (unités d'interface, échelle comprise) sous laquelle les panneaux empilés deviennent des onglets.</summary>
    internal const double CompactHeight = 700;

    /// <summary>
    /// Petit écran (ou grande échelle d'interface) : les panneaux empilés d'une même colonne passent en onglets d'un seul volet
    /// (Propriétés + Bibliothèque + Aperçu, Explorateur + Historique + Calques), sinon chacun n'aurait que quelques lignes de haut.
    /// Appliqué avant la capture de la disposition par défaut ; une disposition enregistrée par l'utilisateur reste prioritaire.
    /// </summary>
    internal bool CompactForScreen(double screenHeight)
    {
        double scale = _vm.Tokens.Scale > 0 ? _vm.Tokens.Scale : 1;
        if (screenHeight / scale >= CompactHeight) return false;
        MergePanels("properties", "library", "preview");
        MergePanels("explorer", "history", "layers");
        return true;
    }

    private void MergePanels(string target, params string[] others)
    {
        if (Panel(target) is not { Parent: LayoutAnchorablePane pane } first) return;
        foreach (var id in others)
            if (Panel(id) is { Parent: LayoutAnchorablePane from } a && !ReferenceEquals(from, pane))
            {
                from.RemoveChild(a);
                pane.Children.Add(a);
            }
        first.IsSelected = true;
    }

    // ---------- espaces de travail (spec 15 § 6.3) ----------

    /// <summary>Contenu des panneaux ancrés par <c>ContentId</c>, mémorisé à la construction : un espace qui omet un panneau ne le fait pas disparaître définitivement.</summary>
    private readonly Dictionary<string, object> _panelContents = new();

    /// <summary>Titres des panneaux dans la langue courante (ceux d'une disposition enregistrée peuvent venir d'une autre langue ou être absents).</summary>
    private readonly Dictionary<string, string> _panelTitles = new();

    private void RememberPanels()
    {
        foreach (var a in Dock.Layout.Descendents().OfType<LayoutAnchorable>())
        {
            if (string.IsNullOrEmpty(a.ContentId) || a.Content == null) continue;
            _panelContents[a.ContentId] = a.Content;
            _panelTitles.TryAdd(a.ContentId, a.Title);
        }
    }

    // ---------- panneaux (spec 18 § 9) ----------

    /// <summary>Masquage rapide des panneaux seuls dans leur volet (P26) : le volet est replié au lieu d'être retiré de la disposition.</summary>
    private readonly DockCollapse _collapse;

    internal DockCollapse Collapse => _collapse;

    private LayoutAnchorable? Panel(string id) => Dock.Layout.Descendents().OfType<LayoutAnchorable>().FirstOrDefault(a => a.ContentId == id);

    /// <summary>Panneau montré : présent, ni masqué, ni replié par l'application, ni replié sur un bord.</summary>
    internal bool IsPanelShown(string id) => Panel(id) is { IsHidden: false, IsAutoHidden: false } panel && !_collapse.IsCollapsed(panel);

    internal void TogglePanel(string id)
    {
        if (!IsPanelShown(id)) { ShowPanel(id); return; }
        var panel = Panel(id)!;
        // onglet à l'arrière-plan d'un volet partagé : l'utilisateur veut le voir, pas le masquer
        if (panel is { IsSelected: false, Parent: LayoutAnchorablePane { ChildrenCount: > 1 } }) { panel.IsSelected = panel.IsActive = true; return; }
        bool active = panel.IsActive;
        // seul dans son volet : repli (sans reconstruction des grilles) ; sinon masquage AvalonDock (le volet reste visible, sans reconstruction non plus)
        if (!_collapse.TryCollapse(panel)) { panel.Hide(); return; }
        if (active && _vm.ActiveFolio is { } folio && _vm.OpenFolios.Contains(folio)) Dock.ActiveContent = folio;   // le focus ne reste pas dans un volet replié
    }

    /// <summary>Montre un panneau : masqué, replié sur un bord ou absent de la disposition chargée.</summary>
    internal void ShowPanel(string id)
    {
        RememberPanels();
        if (!_panelContents.TryGetValue(id, out var content)) return;
        var panel = Panel(id);
        if (panel != null && _collapse.IsCollapsed(panel)) _collapse.Expand(panel);
        else if (panel is { IsAutoHidden: true }) panel.ToggleAutoHide();
        else if (panel is { IsHidden: true })
        {
            panel.Show();
            if (panel.IsHidden) { Dock.Layout.Hidden.Remove(panel); Insert(panel); }   // aucun emplacement mémorisé
        }
        else if (panel == null) Insert(panel = new LayoutAnchorable { ContentId = id, Title = _panelTitles.GetValueOrDefault(id, id), Content = content, CanClose = false, CanHide = true });
        panel.IsSelected = true;

        void Insert(LayoutAnchorable a) => a.AddToLayout(Dock, id switch
        {
            "results" => AnchorableShowStrategy.Bottom,
            "explorer" or "history" or "layers" => AnchorableShowStrategy.Left,
            _ => AnchorableShowStrategy.Right,
        });
    }

    // ---------- habillage épuré (spec 19) ----------

    /// <summary>Habillage de la fenêtre aligné sur <see cref="ChromeViewModel"/> : rail et panneau volant en épuré, barre d'état et rangées classiques sinon.</summary>
    private static readonly System.Windows.Media.SolidColorBrush NoBorder = Frozen();
    private static System.Windows.Media.SolidColorBrush Frozen() { var b = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Colors.Transparent); b.Freeze(); return b; }

    private void OnChromeChanged(object? sender, PropertyChangedEventArgs e)
    {
        // seules les propriétés qui changent l'habillage de la fenêtre déclenchent un parcours des volets (pas le dock, la carte ni l'espace mémorisé)
        if (e.PropertyName is nameof(ChromeViewModel.IsEpure) or nameof(ChromeViewModel.IsFlyoutOpen) or nameof(ChromeViewModel.ShowStatusBar) or nameof(ChromeViewModel.ShowToolBar) or nameof(ChromeViewModel.Mode)) ApplyChrome();
    }

    internal void ApplyChrome()
    {
        var chrome = _vm.Chrome;
        bool epure = chrome.IsEpure;
        Rail.Visibility = epure ? Visibility.Visible : Visibility.Collapsed;
        Flyout.Visibility = chrome.IsFlyoutOpen ? Visibility.Visible : Visibility.Collapsed;
        Status.Visibility = epure && !chrome.ShowStatusBar ? Visibility.Collapsed : Visibility.Visible;   // épuré : informations en surimpression, barre à la demande
        MainToolBar.Visibility = chrome.ShowToolBar ? Visibility.Visible : Visibility.Collapsed;   // menus et recherche restent
        DockFrame.Margin = epure ? new Thickness(0, 0, 8, 8) : new Thickness(0);
        FolioTabs.Visibility = epure ? Visibility.Visible : Visibility.Collapsed;
        // épuré : aucun filet autour de la zone CAO (le gabarit AvalonDock dessine PanelBorderBrush)
        if (epure) DockFrame.Resources[AvalonDock.Themes.VS2013.Themes.ResourceKeys.PanelBorderBrush] = NoBorder; else DockFrame.Resources.Remove(AvalonDock.Themes.VS2013.Themes.ResourceKeys.PanelBorderBrush);
        ClipDockFrame();
        foreach (var pane in Descendants(Dock).OfType<AvalonDock.Controls.LayoutDocumentPaneControl>()) SetTabs(pane, !epure, epure);
    }

    /// <summary>Coins arrondis de 12 px de la zone de dessin en habillage épuré.</summary>
    private void ClipDockFrame() =>
        DockFrame.Clip = _vm.Chrome.IsEpure && DockFrame.ActualWidth > 0 ? new RectangleGeometry(new Rect(0, 0, DockFrame.ActualWidth, DockFrame.ActualHeight), 12, 12) : null;

    private static IEnumerable<DependencyObject> Descendants(DependencyObject d)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
        {
            var c = VisualTreeHelper.GetChild(d, i);
            yield return c;
            foreach (var x in Descendants(c)) yield return x;
        }
    }

    /// <summary>Bibliothèque demandée (raccourci, glisser) : espace « Symboles » du panneau volant en épuré, panneau ancré sinon.</summary>
    private void ShowLibrary()
    {
        if (_vm.Chrome.IsEpure && !IsPanelShown("library"))
        {
            _vm.Chrome.Open("symbols");
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () => Flyout.LibraryPanelInstance?.LibSearch.Focus());
            return;
        }
        ShowPanel("library");
        if (Panel("library") is { } library) library.IsActive = true;
        Library.LibSearch.Focus();
    }

    /// <summary>Onglet du diagnostic demandé : espace « Contrôle » du panneau volant en épuré, panneau ancré sinon.</summary>
    private void ShowResults(int tab)
    {
        if (_vm.Chrome.IsEpure && !IsPanelShown("results"))
        {
            _vm.Chrome.Open("check");
            if (Flyout.DiagnosticsPanelInstance is { } d) d.ResultsTabs.SelectedIndex = tab;
            return;
        }
        ShowPanel("results");
        Diagnostics.ResultsTabs.SelectedIndex = tab;
    }

    private void ShowPresetViews(LayoutPreset preset)
    {
        if (preset.ExplorerView is { } view) Explorer.ExplorerTabs.SelectedIndex = (int)view;
        if (preset.DiagnosticsTab is { } tab) Diagnostics.ResultsTabs.SelectedIndex = tab;
    }

    /// <summary>Disposition courante sérialisée par AvalonDock.</summary>
    internal string CaptureLayout()
    {
        _collapse.Materialize();   // un panneau replié est enregistré masqué, comme après un masquage AvalonDock
        using var sw = new StringWriter();
        new XmlLayoutSerializer(Dock).Serialize(sw);
        return sw.ToString();
    }

    /// <summary>
    /// Applique une disposition : seuls les panneaux connus (<c>ContentId</c> des panneaux ancrés) sont restaurés, les inconnus sont ignorés ;
    /// les documents (folios) ne sont jamais créés ni fermés par un espace (ils sont rattachés depuis la liste des folios).
    /// Échec : la disposition précédente est rétablie, un message est rendu.
    /// </summary>
    internal string? ApplyLayout(string xml)
    {
        RememberPanels();
        var known = _panelContents;
        var previous = CaptureLayout();
        try { Deserialize(xml, known); }
        catch (Exception ex)
        {
            try { Deserialize(previous, known); }
            catch (Exception) { /* disposition précédente non rétablie : rien de plus à tenter */ }
            ReattachFolios();
            return ex.Message;
        }
        ReattachFolios();
        // première ouverture d'un panneau masqué par la disposition : contenu créé à l'inactivité plutôt qu'au clic (≈ 125 ms → < 50 ms)
        Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, _collapse.PreloadHidden);
        return null;
    }

    private void Deserialize(string xml, Dictionary<string, object> known)
    {
        var serializer = new XmlLayoutSerializer(Dock);
        var served = new HashSet<string>();   // un contrôle ne peut être affiché que par un seul panneau
        serializer.LayoutSerializationCallback += (_, e) =>
        {
            if (e.Model is LayoutAnchorable a && !string.IsNullOrEmpty(a.ContentId) && known.TryGetValue(a.ContentId, out var content) && served.Add(a.ContentId))
            {
                e.Content = content;
                a.Title = _panelTitles.GetValueOrDefault(a.ContentId, a.Title);
                a.CanClose = false;
                a.CanHide = true;   // une disposition antérieure les marquait non masquables
            }
            else e.Cancel = true;   // document, panneau inconnu ou en double : jamais restauré
        };
        using var sr = new StringReader(xml);
        serializer.Deserialize(sr);
    }

    /// <summary>
    /// Mosaïque : chaque folio ouvert dans son propre panneau, côte à côte (groupe horizontal) ; sinon tous regroupés dans un seul panneau d'onglets.
    /// Les documents sont déplacés, jamais recréés : leur contenu (folio) et l'onglet actif sont conservés.
    /// </summary>
    private void ArrangeFolios(bool tile)
    {
        // zone principale seulement : les documents en fenêtre flottante restent où l'utilisateur les a mis
        var docs = Dock.Layout.RootPanel.Descendents().OfType<LayoutDocument>().ToList();
        if (docs.Count < 2) return;
        var first = docs[0].Parent as LayoutDocumentPane;
        if (first?.Parent is not LayoutDocumentPaneGroup group) return;
        var keep = _vm.ActiveFolio;   // déplacer un document change l'onglet actif d'AvalonDock, donc le folio actif : rétabli à la fin
        group.Orientation = Orientation.Horizontal;
        // le premier panneau reste en place (jamais de groupe vide) ; les documents sont déplacés, pas recréés
        foreach (var d in docs.Skip(1))
        {
            d.Parent?.RemoveChild(d);
            if (tile) group.Children.Add(new LayoutDocumentPane(d));
            else first.Children.Add(d);
        }
        foreach (var pane in Dock.Layout.Descendents().OfType<LayoutDocumentPane>().Where(x => x != first && x.ChildrenCount == 0).ToList())
            pane.Parent?.RemoveChild(pane);
        foreach (var g in Dock.Layout.RootPanel.Descendents().OfType<LayoutDocumentPaneGroup>().Where(x => x != group && x.ChildrenCount == 0).ToList())
            g.Parent?.RemoveChild(g);
        if (keep == null) return;
        void Restore()
        {
            if (!IsLoaded || !_vm.OpenFolios.Contains(keep)) return;   // fenêtre fermée ou folio fermé entre-temps : rien à rétablir
            _vm.ActiveFolio = keep;
            Dock.ActiveContent = keep;
        }
        Restore();
        // AvalonDock active aussi les documents déplacés par des appels différés : on repasse après eux
        Dispatcher.BeginInvoke(Restore, System.Windows.Threading.DispatcherPriority.ContextIdle);
    }

    /// <summary>Garantit un document par onglet ouvert après un changement de disposition (un onglet fermé n'est pas rouvert).</summary>
    private void ReattachFolios()
    {
        var layout = Dock.Layout;
        var present = layout.Descendents().OfType<LayoutDocument>().Select(d => d.Content).ToHashSet();
        var missing = _vm.OpenFolios.Where(f => !present.Contains(f)).ToList();
        if (missing.Count == 0) return;
        var pane = layout.Descendents().OfType<LayoutDocumentPane>().FirstOrDefault();
        if (pane == null)
        {
            pane = new LayoutDocumentPane();
            layout.RootPanel.Children.Add(pane);
        }
        foreach (var f in missing) pane.Children.Add(new LayoutDocument { Content = f });
        if (_vm.ActiveFolio != null) Dock.ActiveContent = _vm.ActiveFolio;
    }

    // ---------- menus et barre d'outils alimentés par le registre ----------

    private void BuildMenus()
    {
        MainMenu.Items.Clear();
        foreach (var m in MenuBuilder.BuildMenus(_vm)) MainMenu.Items.Add(m);
        MainToolBar.Items.Clear();
        foreach (var t in MenuBuilder.BuildFileToolbar(_vm)) MainToolBar.Items.Add(t);
    }

    // ---------- thème ----------

    private SystemThemeWatcher? _themeWatcher;

    /// <summary>Écoute des changements Windows : présente seulement quand le thème choisi est « système » (tests).</summary>
    internal SystemThemeWatcher? ThemeWatcher => _themeWatcher;

    /// <summary>
    /// Bascule à chaud (ADR-0020, spec 17 § 7) : les jetons <c>Volt.*</c> sont remplacés dans les ressources d'APPLICATION ; tout élément (menus, barres,
    /// panneaux, popups, fenêtres non modales) les lit par <c>DynamicResource</c> : aucun pinceau n'est posé sur un élément. Reste le thème AvalonDock
    /// (clair ou sombre, remplacé par un thème à jetons en L6-e) et l'écoute de Windows en mode « système ».
    /// </summary>
    private void ApplyTheme()
    {
        ChromeResources.Apply(_vm.Tokens);
        ApplyFrame();
        UpdateThemeWatcher();
#if DEBUG
        var tokens = _vm.Tokens;
        Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
        {
            foreach (var stale in ThemeAudit.FindStaleBrushes(this, tokens)) _vm.Log("[audit apparence] " + stale);
        });
#endif
    }

    private void UpdateThemeWatcher()
    {
        bool needed = _vm.ThemeSetting == ThemeMode.System;
        if (needed && _themeWatcher == null) _themeWatcher = new SystemThemeWatcher(Dispatcher, _vm.RefreshSystemTheme);
        else if (!needed && _themeWatcher != null) { _themeWatcher.Dispose(); _themeWatcher = null; }
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        _themeWatcher?.Dispose();
        _themeWatcher = null;
        ReleaseFrame();
        _vm.ThemeChanged -= ApplyTheme;
        _vm.MenusChanged -= BuildMenus;
        _vm.PresetApplied -= ShowPresetViews;
        _vm.Chrome.PropertyChanged -= OnChromeChanged;
        _vm.GettingStarted.PropertyChanged -= OnGettingStartedChanged;
        _vm.TogglePanel = null;
        _vm.ShowPanel = null;
    }

    // ---------- événements ----------

    private void Dock_ActiveContentChanged(object? sender, EventArgs e)
    {
        // un document en cours de fermeture peut encore être annoncé actif : seul un onglet ouvert est activé
        if (Dock.ActiveContent is FolioViewModel f && _vm.OpenFolios.Contains(f)) _vm.ActiveFolio = f;
    }

    private void Dock_DocumentClosed(object? sender, AvalonDock.DocumentClosedEventArgs e)
    {
        if (e.Document.Content is FolioViewModel f) _vm.CloseFolioTab(f);
    }

    private void Window_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files
            && files.FirstOrDefault(f => f.EndsWith(WindowsIntegration.Extension, StringComparison.OrdinalIgnoreCase)) is { } path)
            _vm.Open(path);
    }

    private static bool IsWithin(DependencyObject? d, DependencyObject root)
    {
        for (; d != null; d = d is Visual || d is System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (ReferenceEquals(d, root)) return true;
        return false;
    }

    /// <summary>Relâchement d'une touche : fin de l'accrochage « maintenu » de la touche rapide (G).</summary>
    private void Window_PreviewKeyUp(object sender, KeyEventArgs e)
    {
        if (Gestures.From(e) is { } g) _vm.QuickSnapReleased(g);
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        var g = Gestures.From(e);
        if (g == null) return;
        // Échap dans le panneau volant : il se ferme (priorité sur l'outil et la sélection du folio, que HandleToolKey consommerait)
        // Échap dans un champ de recherche non vide du panneau volant : le texte est effacé ; un second Échap ferme le panneau
        if (e.Key == Key.Escape && Keyboard.Modifiers == ModifierKeys.None && _vm.Chrome.IsFlyoutOpen && IsWithin(e.OriginalSource as DependencyObject, Flyout)
            && e.OriginalSource is TextBox { Text.Length: > 0, IsReadOnly: false } search)
        {
            search.Text = "";
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Escape && Keyboard.Modifiers == ModifierKeys.None && _vm.Chrome.IsFlyoutOpen && IsWithin(e.OriginalSource as DependencyObject, Flyout))
        {
            _vm.Chrome.Close();
            Descendants(Dock).OfType<Panels.FolioHost>().FirstOrDefault()?.FocusCanvas();
            e.Handled = true;
            return;
        }
        if (g is "Enter" or "Return" && (Diagnostics.IsRowSource(e.OriginalSource) || Flyout.DiagnosticsPanelInstance?.IsRowSource(e.OriginalSource) == true)) return;   // Entrée sur une ligne du diagnostic : navigation, pas touche d'outil
        var focus = ClassifyFocus(Keyboard.FocusedElement ?? e.OriginalSource as IInputElement);
        // Entrée / Espace sur un bouton, un menu ou un onglet : activation du contrôle, pas une commande de dessin
        if (g is "Enter" or "Space" && (Keyboard.FocusedElement ?? e.OriginalSource) is System.Windows.Controls.Primitives.ButtonBase or MenuItem or TabItem) return;
        if (_vm.HandleKey(g, focus)) e.Handled = true;
    }

    /// <summary>Famille du contrôle qui a le focus clavier, pour l'acheminement des raccourcis (voir <see cref="KeyFocus"/>).</summary>
    internal static KeyFocus ClassifyFocus(IInputElement? focused) => focused switch
    {
        System.Windows.Controls.Primitives.TextBoxBase or PasswordBox => KeyFocus.TextInput,
        FolioCanvas => KeyFocus.Canvas,
        System.Windows.Controls.Primitives.Selector or TreeView or TreeViewItem or DataGrid or DataGridCell or ListBoxItem or ComboBoxItem => KeyFocus.ItemList,
        _ => KeyFocus.Other,
    };

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (!_vm.ConfirmDiscard()) { e.Cancel = true; return; }
        _vm.SaveLastLayout();
        _vm.Shutdown();
    }
}
