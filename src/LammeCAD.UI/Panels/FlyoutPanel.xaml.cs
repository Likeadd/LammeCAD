using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using LammeCAD.Application.Localization;
using LammeCAD.Application.Navigation;
using LammeCAD.UI.ViewModels;

namespace LammeCAD.UI.Panels;

/// <summary>
/// Panneau volant du rail (spec 19 § 3) : tuiles = commandes existantes du registre (absentes si la commande n'existe pas), liste = vue existante
/// (explorateur, bibliothèque, diagnostic) créée au premier besoin. Reçoit le ViewModel par <c>DataContext</c> ; Échap le ferme.
/// </summary>
public partial class FlyoutPanel : UserControl
{
    private MainViewModel? _vm;
    private ExplorerPanel? _explorer;
    private LibraryPanel? _library;
    private DiagnosticsPanel? _diagnostics;
    private MacroPanel? _macros;

    public FlyoutPanel()
    {
        InitializeComponent();
        AutomationProperties.SetName(this, Text.Get("chrome.flyout.name"));
        AutomationProperties.SetName(CloseButton, Text.Get("chrome.flyout.close"));
        CloseButton.ToolTip = Text.Get("chrome.flyout.close");
        CloseButton.Click += (_, _) => _vm?.Chrome.Close();
        KeyDown += OnKeyDown;
        DataContextChanged += (_, e) => Bind(e.NewValue as MainViewModel);
        Loaded += (_, _) => Bind(DataContext as MainViewModel);
        Unloaded += (_, _) => Bind(null);
    }

    /// <summary>Boutons de tuile affichés pour l'espace ouvert.</summary>
    internal IReadOnlyList<Button> TileButtons => Tiles.Items.OfType<Button>().ToList();

    /// <summary>Vues du panneau (nulles tant qu'aucun espace n'en a eu besoin).</summary>
    internal ExplorerPanel? ExplorerPanelInstance => _explorer;
    internal LibraryPanel? LibraryPanelInstance => _library;
    internal DiagnosticsPanel? DiagnosticsPanelInstance => _diagnostics;
    internal MacroPanel? MacroPanelInstance => _macros;

    /// <summary>Titre affiché.</summary>
    internal string TitleText => FlyoutTitle.Text;

    private void Bind(MainViewModel? vm)
    {
        if (ReferenceEquals(_vm, vm)) return;
        if (_vm != null) { _vm.Chrome.PropertyChanged -= OnChromeChanged; _vm.MenusChanged -= Rebuild; }
        _vm = vm;
        if (_vm == null) return;
        _vm.Chrome.PropertyChanged += OnChromeChanged;
        _vm.MenusChanged += Rebuild;
        Rebuild();
    }

    private void OnChromeChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ChromeViewModel.OpenSpaceId) or nameof(ChromeViewModel.IsEpure)) Rebuild();
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape || e.Handled || Keyboard.Modifiers != ModifierKeys.None) return;
        if (e.OriginalSource is TextBox { Text.Length: > 0 }) return;   // Échap vide d'abord un champ de recherche
        _vm?.Chrome.Close();
        e.Handled = true;
    }

    private void Rebuild()
    {
        if (_vm == null) return;
        var vm = _vm;
        Tiles.Items.Clear();
        if (vm.Chrome.OpenSpace is not { } space)
        {
            FlyoutTitle.Text = "";
            ListHost.Content = null;
            return;
        }
        FlyoutTitle.Text = Text.Get(space.TitleKey);
        var icons = MenuBuilder.LoadIcons();
        foreach (var id in vm.Chrome.TilesOf(space)) Tiles.Items.Add(Tile(vm, icons, id));
        Tiles.Visibility = Tiles.Items.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        ListHost.Content = ListFor(space);
    }

    private Button Tile(MainViewModel vm, ResourceDictionary icons, string id)
    {
        var title = vm.Chrome.TileTitle(id);
        var sc = LammeCAD.Application.Commands.ShortcutRules.Display(vm.Registry.ShortcutOf(id));
        var full = vm.Registry.Title(id);
        var button = new Button
        {
            Command = vm.Cmd[id], Tag = title, Focusable = false, ToolTip = sc == null ? full : $"{full} ({sc})",
            Content = icons[MenuBuilder.IconKey(id)] is Geometry g ? MenuBuilder.IconVisual(icons, id, g, typeof(ButtonBase)) : new TextBlock { Text = title[..1] },
        };
        button.Style = (Style)Resources["TileButton"];
        ToolTipService.SetShowOnDisabled(button, true);
        AutomationProperties.SetName(button, title);
        if (sc != null) AutomationProperties.SetAcceleratorKey(button, sc);
        return button;
    }

    private UIElement? ListFor(RailSpace space) => space.List switch
    {
        RailLists.Folios => Explorer(ExplorerView.Folios),
        RailLists.Terminals => Explorer(ExplorerView.Terminals),
        RailLists.Cables => Explorer(ExplorerView.Cables),
        RailLists.Plcs => Explorer(ExplorerView.Plcs),
        RailLists.Library => _library ??= new LibraryPanel { DataContext = _vm, Airy = true },
        RailLists.Diagnostics => _diagnostics ??= new DiagnosticsPanel { DataContext = _vm },
        RailLists.Macros => _macros ??= new MacroPanel { DataContext = _vm },
        _ => null,
    };

    private ExplorerPanel Explorer(ExplorerView view)
    {
        if (_explorer == null)
        {
            _explorer = new ExplorerPanel { DataContext = _vm };
            _explorer.Loaded += (_, _) => HideViewTabs(_explorer);
        }
        // la vue est imposée par l'espace : les onglets de vue de l'explorateur sont masqués (le contenu choisi reste affiché)
        _explorer.ExplorerTabs.SelectedIndex = (int)view;
        HideViewTabs(_explorer);
        return _explorer;
    }

    private static void HideViewTabs(ExplorerPanel explorer)
    {
        foreach (var item in explorer.ExplorerTabs.Items.OfType<TabItem>()) item.Visibility = Visibility.Collapsed;
    }
}
