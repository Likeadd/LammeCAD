using VoltCAD.Application.Appearance;
using VoltCAD.Application.Localization;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using AvalonDock.Layout;
using AvalonDock.Layout.Serialization;
using VoltCAD.UI.ViewModels;

namespace VoltCAD.UI;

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
        EventManager.RegisterClassHandler(typeof(AvalonDock.Controls.LayoutDocumentPaneControl), FrameworkElement.LoadedEvent, new RoutedEventHandler((s, _) => TabsToBottom((FrameworkElement)s)));
        // les contrôles de panneaux dérivent de TabControl : le style implicite à jetons ne s'applique pas aux types dérivés, leur bordure par défaut (#ACACAC) est donc liée au jeton
        foreach (var type in new[] { typeof(AvalonDock.Controls.LayoutAnchorablePaneControl), typeof(AvalonDock.Controls.LayoutDocumentPaneControl) })
            EventManager.RegisterClassHandler(type, FrameworkElement.LoadedEvent, new RoutedEventHandler((s, _) => ((Control)s).SetResourceReference(Control.BorderBrushProperty, "Volt.Border")));
    }

    /// <summary>
    /// Onglets de folios sous le canevas : le gabarit du thème AvalonDock place la bande d'onglets en première ligne d'une grille à deux lignes ;
    /// on échange les deux lignes une fois le gabarit appliqué (aucun gabarit de remplacement, le thème reste maître du reste).
    /// </summary>
    internal static void TabsToBottom(FrameworkElement pane)
    {
        if (pane.Tag is "tabs-bottom" || pane is not Control c || c.Template?.FindName("HeaderPanel", c) is not FrameworkElement header) return;
        DependencyObject? child = header;
        while (child != null && VisualTreeHelper.GetParent(child) is { } parent && parent is not Grid { RowDefinitions.Count: 2 }) child = parent;
        if (child == null || VisualTreeHelper.GetParent(child) is not Grid grid || grid.RowDefinitions.Count != 2) return;
        grid.RowDefinitions[0].Height = new GridLength(1, GridUnitType.Star);
        grid.RowDefinitions[1].Height = GridLength.Auto;
        foreach (UIElement e in grid.Children) Grid.SetRow(e, ReferenceEquals(e, child) ? 1 : 0);
        pane.Tag = "tabs-bottom";
    }

    /// <summary>Chevron de débordement d'une barre d'outils : visible seulement si des boutons débordent.</summary>
    internal static void HideEmptyOverflow(ToolBar bar)
    {
        if (bar.Template?.FindName("OverflowGrid", bar) is FrameworkElement grid)
            grid.SetBinding(VisibilityProperty, new Binding(nameof(ToolBar.HasOverflowItems)) { Source = bar, Converter = new BooleanToVisibilityConverter() });
    }

    private readonly MainViewModel _vm;
    private readonly string? _startupFile;

    public MainWindow(MainViewModel vm, string? startupFile)
    {
        _vm = vm;
        _startupFile = startupFile;
        ChromeResources.Apply(vm.Tokens);   // jetons et gabarits d'application avant la construction (StaticResource BasedOn du XAML)
        InitializeComponent();
        InitFrame();
        DataContext = vm;
        vm.Owner = this;
        foreach (var root in new FrameworkElement[] { ExplorerTabs, LibraryRoot, PropsTabs, HistoryRoot, LayersRoot, PreviewRoot, ResultsTabs }) root.DataContext = vm;
        CheckRoot.DataContext = vm.CheckPanel;
        if (CollectionViewSource.GetDefaultView(vm.CheckPanel.Rows) is { } checkView)
        {
            // regroupement par gravité puis module (les constats arrivent déjà triés dans cet ordre)
            checkView.GroupDescriptions.Add(new PropertyGroupDescription(nameof(FindingRow.SeverityText)));
            checkView.GroupDescriptions.Add(new PropertyGroupDescription(nameof(FindingRow.Module)));
        }
        vm.Results.CollectionChanged += (_, _) =>
        {
            if (ResultsList.Items.Count > 0) ResultsList.ScrollIntoView(ResultsList.Items[^1]);
        };
        if (CollectionViewSource.GetDefaultView(vm.Folios) is ListCollectionView view)
        {
            view.SortDescriptions.Add(new SortDescription(nameof(FolioViewModel.Number), ListSortDirection.Ascending));
            view.IsLiveSorting = true;
            view.LiveSortingProperties.Add(nameof(FolioViewModel.Number));
        }

        Preview.Bind(vm);
        vm.Library.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(LibraryViewModel.SelectedKey)) PreviewEmpty.Visibility = Preview.HasSymbol ? Visibility.Collapsed : Visibility.Visible; };
        foreach (var tb in new[] { MainToolBar, DrawToolBar }) tb.Loaded += (s, _) => HideEmptyOverflow((ToolBar)s);
        vm.MenusChanged += BuildMenus;
        vm.ThemeChanged += ApplyTheme;
        vm.ExitRequested += Close;
        vm.LayersPanelToggleRequested += () => LayersPane.IsVisible = !LayersPane.IsVisible;
        vm.ResultsTabRequested += i => ResultsTabs.SelectedIndex = i;
        vm.ShowLibraryRequested += () => { LibraryPane.IsActive = true; LibSearch.Focus(); };
        vm.ActivateRequested += f => Dispatcher.BeginInvoke(() => Dock.ActiveContent = f);
        PreviewEmpty.Visibility = Preview.HasSymbol ? Visibility.Collapsed : Visibility.Visible;
        BuildMenus();
        ApplyTheme();
        // Démarrage différé : la fenêtre s'affiche d'abord, la bibliothèque se charge en arrière-plan.
        Loaded += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => vm.Startup(_startupFile));
        // espaces de travail : la disposition par défaut est capturée AVANT toute restauration de la dernière disposition
        RememberPanels();
        vm.CaptureLayout = CaptureLayout;
        vm.ApplyLayout = ApplyLayout;
        Loaded += (_, _) =>
        {
            vm.DefaultLayout ??= CaptureLayout();
            vm.RestoreLastLayout();
        };
    }

    // ---------- espaces de travail (spec 15 § 6.3) ----------

    /// <summary>Contenu des panneaux ancrés par <c>ContentId</c>, mémorisé à la construction : un espace qui omet un panneau ne le fait pas disparaître définitivement.</summary>
    private readonly Dictionary<string, object> _panelContents = new();

    private void RememberPanels()
    {
        foreach (var a in Dock.Layout.Descendents().OfType<LayoutAnchorable>())
            if (!string.IsNullOrEmpty(a.ContentId) && a.Content != null) _panelContents[a.ContentId] = a.Content;
    }

    /// <summary>Disposition courante sérialisée par AvalonDock.</summary>
    internal string CaptureLayout()
    {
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
            return ex.Message;
        }
        ReattachFolios();
        return null;
    }

    private void Deserialize(string xml, Dictionary<string, object> known)
    {
        var serializer = new XmlLayoutSerializer(Dock);
        serializer.LayoutSerializationCallback += (_, e) =>
        {
            if (e.Model is LayoutAnchorable a && !string.IsNullOrEmpty(a.ContentId) && known.TryGetValue(a.ContentId, out var content)) e.Content = content;
            else e.Cancel = true;   // document ou panneau inconnu : jamais restauré
        };
        using var sr = new StringReader(xml);
        serializer.Deserialize(sr);
    }

    /// <summary>Garantit un onglet par folio après un changement de disposition.</summary>
    private void ReattachFolios()
    {
        var layout = Dock.Layout;
        var present = layout.Descendents().OfType<LayoutDocument>().Select(d => d.Content).ToHashSet();
        var missing = _vm.Folios.Where(f => !present.Contains(f)).ToList();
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
        DrawToolBar.Items.Clear();
        foreach (var t in MenuBuilder.BuildDrawToolbar(_vm)) DrawToolBar.Items.Add(t);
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
    }

    // ---------- événements ----------

    private void Dock_ActiveContentChanged(object? sender, EventArgs e)
    {
        if (Dock.ActiveContent is FolioViewModel f) _vm.ActiveFolio = f;
    }

    private void IssuesList_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (IssuesList.SelectedItem is IssueRow row && !_vm.NavigateTo(row)) _vm.Log(Text.Get("mainwindowxaml.005"));
    }

    private void FindingsList_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (FindingsList.SelectedItem is FindingRow row && !_vm.NavigateToFinding(row)) _vm.Log(Text.Get("mainwindowxaml.004"));
    }

    private void TagIssuesList_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (TagIssuesList.SelectedItem is TagIssueRow row && !_vm.NavigateTo(row)) _vm.Log(Text.Get("mainwindowxaml.003"));
    }

    private void ElectricalIssuesList_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (ElectricalIssuesList.SelectedItem is ElectricalIssueRow row && !_vm.NavigateTo(row)) _vm.Log(Text.Get("mainwindowxaml.002"));
    }

    private void LogicalTree_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (((TreeView)sender).SelectedItem is ComponentNode node && !_vm.Trees.Navigate(node)) _vm.Log(Text.Get("mainwindowxaml.001"));
    }

    private void LogicalTree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (e.NewValue is ComponentNode node) _vm.SelectLogical(node.Id);
    }

    private void ComponentTree_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (ComponentTree.SelectedItem is ComponentNode node) _vm.Components.Navigate(node);
    }

    private void LibTree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e) =>
        _vm.Library.SelectedKey = (e.NewValue as SymbolNode)?.Key;

    private void LayersList_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (LayersList.SelectedItem is LayerRow row) _vm.Registry.Execute("layer.current", new LayerCurrentArgs(row.Name));
    }

    private void HistoryList_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (HistoryList.SelectedItem is HistoryRow row) _vm.History.UndoTo(row.Number);
    }

    private void LibTree_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (LibTree.SelectedItem is SymbolNode n) _vm.Registry.Execute("symbol.insert", n.Key);
    }

    private void Window_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files
            && files.FirstOrDefault(f => f.EndsWith(WindowsIntegration.Extension, StringComparison.OrdinalIgnoreCase)) is { } path)
            _vm.Open(path);
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        var g = Gestures.From(e);
        if (g == null) return;
        bool typing = Keyboard.FocusedElement is TextBox;
        bool ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        if (typing && !(ctrl && g.Split('+')[^1] is not ("A" or "C" or "V" or "X" or "Y" or "Z"))) return;
        var id = _vm.Registry.CommandFor(g);
        if (id != null && g != "Alt+F4")
        {
            if (_vm.Registry.Execute(id)) e.Handled = true;
            return;
        }
        if (Keyboard.Modifiers == ModifierKeys.None && _vm.HandleToolKey(g)) e.Handled = true;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (!_vm.ConfirmDiscard()) { e.Cancel = true; return; }
        _vm.SaveLastLayout();
        _vm.Shutdown();
    }
}
