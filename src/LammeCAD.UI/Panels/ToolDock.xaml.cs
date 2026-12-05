using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using LammeCAD.Application.Localization;
using LammeCAD.Application.Navigation;
using LammeCAD.UI.ViewModels;

namespace LammeCAD.UI.Panels;

/// <summary>
/// Dock d'outils flottant (spec 19 § 4) : un bouton par commande de <see cref="ChromeViewModel.DockTools"/> (icône, raccourci du registre en petit, infobulle
/// « Nom (raccourci) »), l'outil actif du folio surligné ; « + » ajoute ou retire des commandes à icône du registre, « Réinitialiser » rétablit les outils par défaut.
/// Reçoit le <see cref="FolioViewModel"/> par <c>DataContext</c> ; le focus du canevas n'est jamais pris.
/// </summary>
public partial class ToolDock : UserControl
{
    private FolioViewModel? _folio;
    private readonly List<ToggleButton> _buttons = new();

    public ToolDock()
    {
        InitializeComponent();
        AddIcon.Data = MenuBuilder.IconGeometry("dock.add");
        AddButton.Click += (_, _) => OpenAddMenu();
        DataContextChanged += (_, e) => Bind(e.NewValue as FolioViewModel);
        Loaded += (_, _) => Bind(DataContext as FolioViewModel);
        Unloaded += (_, _) => Bind(null);
    }

    /// <summary>Boutons d'outil, dans l'ordre du dock.</summary>
    internal IReadOnlyList<ToggleButton> ToolButtons => _buttons;

    /// <summary>Bouton « + ».</summary>
    internal Button Add => AddButton;

    private void Bind(FolioViewModel? folio)
    {
        if (ReferenceEquals(_folio, folio)) return;
        if (_folio != null)
        {
            _folio.ToolChanged -= SyncActive;
            _folio.Owner.Chrome.PropertyChanged -= OnChromeChanged;
            _folio.Owner.MenusChanged -= Rebuild;
            _folio.Owner.Registry.Executed -= OnExecuted;
        }
        _folio = folio;
        if (_folio == null) return;
        _folio.ToolChanged += SyncActive;
        _folio.Owner.Chrome.PropertyChanged += OnChromeChanged;
        _folio.Owner.MenusChanged += Rebuild;
        _folio.Owner.Registry.Executed += OnExecuted;
        Rebuild();
    }

    private void OnChromeChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ChromeViewModel.DockTools) or nameof(ChromeViewModel.IsEpure) or nameof(ChromeViewModel.ShowDock)) Rebuild();
    }

    private void OnExecuted(string id) => SyncActive();

    private void Rebuild()
    {
        if (_folio == null) return;
        var vm = _folio.Owner;
        // dock caché (habillage classique ou option désactivée) : rien n'est construit, le coût d'ouverture d'un onglet reste celui de P17
        if (!(vm.Chrome.IsEpure && vm.Chrome.ShowDock)) return;
        var icons = MenuBuilder.LoadIcons();
        foreach (var b in _buttons) Row.Children.Remove(b);
        _buttons.Clear();
        int index = 0;
        foreach (var id in vm.Chrome.DockTools)
        {
            var title = vm.Registry.Title(id);
            var sc = LammeCAD.Application.Commands.ShortcutRules.Display(vm.Registry.ShortcutOf(id));
            var plain = MenuBuilder.PlainName(title).Replace("…", "");
            var button = new ToggleButton
            {
                Command = vm.Cmd[id], Tag = DockLabel(id, plain), Focusable = false, ToolTip = sc == null ? plain : $"{plain} ({sc})",
                Content = icons[MenuBuilder.IconKey(id)] is Geometry g ? MenuBuilder.IconSized(MenuBuilder.IconVisual(icons, id, g, typeof(ButtonBase)), 20, 1.8) : new TextBlock { Text = plain, FontSize = 9 },
                ContextMenu = ToolMenu(vm, id),
            };
            button.Style = (Style)Resources["DockButton"];
            button.Click += (_, _) => Dispatcher.BeginInvoke(SyncActive);   // commande refusée ou en échec : l'état « actif » est relu
            ToolTipService.SetShowOnDisabled(button, true);
            AutomationProperties.SetName(button, plain);
            if (sc != null) AutomationProperties.SetAcceleratorKey(button, sc);
            _buttons.Add(button);
            Row.Children.Insert(index++, button);
        }
        SyncActive();
    }

    /// <summary>Nom court sous l'icône (« Fil », « Symbole »…) : le raccourci reste dans l'infobulle et le nom d'automatisation.</summary>
    internal static string DockLabel(string id, string plain)
    {
        var key = "dock.label." + id;
        if (Text.Has(key, Text.Current)) return Text.Get(key);
        var first = plain.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? plain;
        return first.Length > 9 ? first[..8] + "." : first;
    }

    /// <summary>Surligne l'outil actif ; un bouton de commande qui ne pose pas d'outil ne reste jamais « enfoncé ».</summary>
    private void SyncActive()
    {
        if (_folio == null) return;
        var active = DockCatalog.CommandOfTool(_folio.Tool.Id);
        for (int i = 0; i < _buttons.Count; i++)
            _buttons[i].IsChecked = i < _folio.Owner.Chrome.DockTools.Count && _folio.Owner.Chrome.DockTools[i] == active;
    }

    private ContextMenu ToolMenu(MainViewModel vm, string id)
    {
        var menu = new ContextMenu();
        var left = new MenuItem { Header = Text.Get("chrome.dock.moveleft") };
        left.Click += (_, _) => vm.Chrome.MoveDockTool(id, -1);
        var right = new MenuItem { Header = Text.Get("chrome.dock.moveright") };
        right.Click += (_, _) => vm.Chrome.MoveDockTool(id, 1);
        var remove = new MenuItem { Header = Text.Get("chrome.dock.remove") };
        remove.Click += (_, _) => vm.Chrome.RemoveDockTool(id);
        menu.Items.Add(left);
        menu.Items.Add(right);
        menu.Items.Add(new Separator());
        menu.Items.Add(remove);
        return menu;
    }

    /// <summary>Menu « + » : toute commande du registre qui a une icône, par menu, cochée si elle est dans le dock ; puis « Réinitialiser ».</summary>
    internal ContextMenu BuildAddMenu()
    {
        var vm = _folio!.Owner;
        var chrome = vm.Chrome;
        var reg = vm.Registry;
        var menu = new ContextMenu { PlacementTarget = AddButton, Placement = PlacementMode.Top };
        var inDock = chrome.DockTools.ToHashSet();
        foreach (var group in chrome.DockCandidates().GroupBy(id => reg.Find(id)!.Menu))
        {
            var sub = new MenuItem { Header = reg.MenuTitle(group.Key) };
            foreach (var id in group)
            {
                var item = new MenuItem { Header = reg.Title(id), IsCheckable = true, IsChecked = inDock.Contains(id), StaysOpenOnClick = false };
                AutomationProperties.SetName(item, MenuBuilder.PlainName(reg.Title(id)).Replace("…", ""));
                var captured = id;
                item.Click += (_, _) => { if (item.IsChecked) chrome.AddDockTool(captured); else chrome.RemoveDockTool(captured); };
                sub.Items.Add(item);
            }
            menu.Items.Add(sub);
        }
        menu.Items.Add(new Separator());
        var reset = new MenuItem { Header = Text.Get("chrome.dock.reset") };
        reset.Click += (_, _) => chrome.ResetDockTools();
        menu.Items.Add(reset);
        return menu;
    }

    private void OpenAddMenu()
    {
        if (_folio == null) return;
        var menu = BuildAddMenu();
        AddButton.ContextMenu = menu;
        menu.IsOpen = true;
    }
}
