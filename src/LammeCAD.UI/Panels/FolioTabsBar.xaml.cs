using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using LammeCAD.Application.Localization;
using LammeCAD.UI.ViewModels;

namespace LammeCAD.UI.Panels;

/// <summary>Onglets de folios de l'habillage épuré : un par onglet ouvert (<see cref="MainViewModel.OpenFolios"/>), l'actif en pastille ; clic = activer, clic milieu ou × = fermer l'onglet (jamais le folio).</summary>
public partial class FolioTabsBar : UserControl
{
    private MainViewModel? _vm;
    private bool _queued;
    private readonly HashSet<FolioViewModel> _watched = new();

    public FolioTabsBar()
    {
        InitializeComponent();
        DataContextChanged += (_, e) => Bind(e.NewValue as MainViewModel);
        Loaded += (_, _) => Bind(DataContext as MainViewModel);
        Unloaded += (_, _) => Bind(null);
    }

    /// <summary>Boutons d'onglet, dans l'ordre des onglets ouverts.</summary>
    internal IReadOnlyList<ToggleButton> TabButtons => Strip.Children.OfType<Grid>().Select(g => g.Children.OfType<ToggleButton>().First()).ToList();

    private void Bind(MainViewModel? vm)
    {
        if (ReferenceEquals(_vm, vm)) return;
        if (_vm != null)
        {
            _vm.OpenFolios.CollectionChanged -= OnTabs;
            _vm.PropertyChanged -= OnVm;
            foreach (var f in _watched) f.PropertyChanged -= OnFolio;
            _watched.Clear();
        }
        _vm = vm;
        if (_vm == null) return;
        _vm.OpenFolios.CollectionChanged += OnTabs;
        _vm.PropertyChanged += OnVm;
        Rebuild();
    }

    private void OnTabs(object? s, NotifyCollectionChangedEventArgs e) => Queue();
    private void OnFolio(object? s, PropertyChangedEventArgs e) { if (e.PropertyName is nameof(FolioViewModel.Title) or nameof(FolioViewModel.CanCloseTab)) Queue(); }
    private void OnVm(object? s, PropertyChangedEventArgs e) { if (e.PropertyName == nameof(MainViewModel.ActiveFolio)) Queue(); }

    private void Queue()
    {
        if (_queued) return;
        _queued = true;
        Dispatcher.BeginInvoke(() => { _queued = false; Rebuild(); }, System.Windows.Threading.DispatcherPriority.Background);
    }

    private void Rebuild()
    {
        if (_vm == null) return;
        var vm = _vm;
        foreach (var f in _watched) f.PropertyChanged -= OnFolio;
        _watched.Clear();
        Strip.Children.Clear();
        foreach (var folio in vm.OpenFolios.ToList())
        {
            folio.PropertyChanged += OnFolio;
            _watched.Add(folio);
            bool active = ReferenceEquals(vm.ActiveFolio, folio);
            bool closable = active && vm.OpenFolios.Count > 1;
            var tab = new ToggleButton { Content = folio.Title, IsChecked = active, Padding = new Thickness(12, 4, closable ? 30 : 12, 4), Margin = new Thickness(0, 0, 4, 0), Focusable = false };
            tab.Style = (Style)Resources["FolioTab"];
            AutomationProperties.SetName(tab, folio.Title);
            var captured = folio;
            tab.Click += (_, _) => { vm.ActiveFolio = captured; tab.IsChecked = true; };   // re-clic sur l'onglet actif : sans effet
            tab.MouseDown += (_, e) => { if (e.ChangedButton == MouseButton.Middle) { vm.CloseFolioTab(captured); e.Handled = true; } };
            var grid = new Grid();
            grid.Children.Add(tab);
            if (closable)
            {
                var close = new Button { Width = 18, Height = 18, Margin = new Thickness(0, 0, 10, 4), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Focusable = false };
                close.SetResourceReference(StyleProperty, ToolBar.ButtonStyleKey);
                var glyph = new System.Windows.Shapes.Path { Width = 8, Height = 8, StrokeThickness = 1.2, Stretch = System.Windows.Media.Stretch.Uniform };
                glyph.SetResourceReference(System.Windows.Shapes.Path.DataProperty, "Icon.window.close");
                glyph.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "Volt.Text");
                close.Content = glyph;
                close.ToolTip = Text.Get("chrome.tabs.close");
                AutomationProperties.SetName(close, Text.Get("chrome.tabs.close"));
                close.Click += (_, _) => vm.CloseFolioTab(captured);
                grid.Children.Add(close);
            }
            Strip.Children.Add(grid);
        }
    }
}
