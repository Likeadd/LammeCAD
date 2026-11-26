using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Shapes;
using VoltCAD.Application.Localization;
using VoltCAD.Application.Navigation;
using VoltCAD.UI.ViewModels;

namespace VoltCAD.UI.Panels;

/// <summary>
/// Haut de fenêtre (spec 18 § 4) : première rangée (marque, projet, accès rapides, recherche, paramètres, bouton « Menus »), seconde rangée
/// (neuf domaines puis commandes du domaine actif, débordement dans « Plus ») et bandeau de calcul. Reçoit le ViewModel par <c>DataContext</c>.
/// </summary>
public partial class TopBarPanel : UserControl
{
    private MainViewModel? _vm;
    private readonly Menu _more = new() { IsMainMenu = false, VerticalAlignment = VerticalAlignment.Center };
    private readonly MenuItem _moreRoot = new();
    private bool _moreQueued;

    public TopBarPanel()
    {
        InitializeComponent();
        _moreRoot.Header = Text.Get("shell.more");
        AutomationProperties.SetName(_moreRoot, Text.Get("shell.more"));
        _more.Items.Add(_moreRoot);
        DomainRow.OverflowChanged += QueueMore;
        DataContextChanged += (_, e) => Bind(e.NewValue as MainViewModel);
        Loaded += (_, _) => Bind(DataContext as MainViewModel);
        Unloaded += (_, _) => Bind(null);
    }

    /// <summary>Boutons de domaine, dans l'ordre du catalogue.</summary>
    internal IReadOnlyList<ToggleButton> DomainButtons { get; private set; } = Array.Empty<ToggleButton>();

    /// <summary>Boutons des commandes du domaine actif (visibles ou débordés).</summary>
    internal IReadOnlyList<Button> CommandButtons { get; private set; } = Array.Empty<Button>();

    /// <summary>Entrée « Plus » de la seconde rangée.</summary>
    internal MenuItem More => _moreRoot;

    /// <summary>Ouvre le bouton « Menus » (Alt, F10).</summary>
    internal void OpenMenus()
    {
        if (MainMenu.Items.Count == 0 || MainMenu.Items[0] is not MenuItem root) return;
        root.Focus();
        root.IsSubmenuOpen = true;
        Dispatcher.BeginInvoke(() => root.Items.OfType<MenuItem>().FirstOrDefault()?.Focus(), System.Windows.Threading.DispatcherPriority.Input);
    }

    private void Bind(MainViewModel? vm)
    {
        if (ReferenceEquals(_vm, vm)) return;
        if (_vm != null)
        {
            _vm.MenusChanged -= Rebuild;
            _vm.PropertyChanged -= OnVmChanged;
        }
        _vm = vm;
        if (_vm == null) return;
        _vm.MenusChanged += Rebuild;
        _vm.PropertyChanged += OnVmChanged;
        Rebuild();
    }

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.ActiveDomain)) BuildDomainRow();
    }

    private void Rebuild()
    {
        if (_vm == null) return;
        var shortcut = _vm.Registry.ShortcutOf("tools.search");
        SearchText.Text = Text.Get("shell.search.field") + (shortcut == null ? "" : $"  {shortcut}");
        SearchButton.Command = _vm.Cmd["tools.search"];
        AutomationProperties.SetName(SearchButton, Text.Get("search.name"));
        SettingsMenu.Items.Clear();
        SettingsMenu.Items.Add(MenuBuilder.BuildSettingsMenu(_vm));
        BuildDomainRow();
    }

    private void BuildDomainRow()
    {
        if (_vm == null) return;
        var vm = _vm;
        var focused = (Keyboard.FocusedElement as ToggleButton)?.Tag as string;
        DomainRow.Children.Clear();
        var icons = MenuBuilder.LoadIcons();

        var domains = new List<ToggleButton>();
        ToggleButton? active = null;
        foreach (var domain in NavigationCatalog.Domains)
        {
            var title = Text.Get(domain.TitleKey);
            bool current = domain.Id == vm.ActiveDomain;
            var button = new ToggleButton
            {
                Content = new TextBlock { Text = title }, Tag = domain.Id, IsChecked = current, Padding = new Thickness(6, 2, 6, 2), Margin = new Thickness(0, 1, 1, 1),
                MinHeight = 26, VerticalAlignment = VerticalAlignment.Center, FontWeight = current ? FontWeights.SemiBold : FontWeights.Normal,
            };
            button.SetResourceReference(StyleProperty, ToolBar.ToggleButtonStyleKey);
            AutomationProperties.SetName(button, title);
            button.Click += (s, _) =>
            {
                var b = (ToggleButton)s;
                b.IsChecked = true;                       // un domaine reste toujours choisi
                vm.ActiveDomain = (string)b.Tag;
            };
            domains.Add(button);
            DomainRow.Children.Add(button);
            if (current) active = button;
        }
        DomainButtons = domains;

        var separator = new Rectangle { Width = 1, Margin = new Thickness(5, 4, 5, 4), VerticalAlignment = VerticalAlignment.Stretch };
        separator.SetResourceReference(Shape.FillProperty, "Volt.Border");
        DomainRow.Children.Add(separator);

        var commands = vm.DomainCommandIds(NavigationCatalog.Find(vm.ActiveDomain)!).Select(id => MenuBuilder.BuildCommandButton(vm, icons, id)).ToList();
        foreach (var b in commands) DomainRow.Children.Add(b);
        CommandButtons = commands;

        DomainRow.Pinned = active;
        DomainRow.Overflow = _more;
        DomainRow.Children.Add(_more);
        DomainRow.InvalidateMeasure();
        QueueMore();
        if (focused != null) domains.FirstOrDefault(b => (string)b.Tag == focused)?.Focus();
    }

    private void QueueMore()
    {
        if (_moreQueued) return;
        _moreQueued = true;
        Dispatcher.BeginInvoke(BuildMore, System.Windows.Threading.DispatcherPriority.Loaded);   // hors de la passe de mise en page
    }

    /// <summary>Contenu de « Plus » : domaines hors place (avec leurs commandes) puis commandes hors place du domaine actif, groupées par menu.</summary>
    private void BuildMore()
    {
        _moreQueued = false;
        if (_vm == null) return;
        var icons = MenuBuilder.LoadIcons();
        _moreRoot.Items.Clear();
        foreach (var button in DomainButtons.Where(b => DomainRow.Hidden.Contains(b)))
        {
            var domain = NavigationCatalog.Find((string)button.Tag)!;
            var item = new MenuItem { Header = Text.Get(domain.TitleKey) };
            AutomationProperties.SetName(item, Text.Get(domain.TitleKey));
            AddCommands(item, _vm.DomainCommandIds(domain), icons);
            _moreRoot.Items.Add(item);
        }
        var hidden = CommandButtons.Where(b => DomainRow.Hidden.Contains(b)).Select(b => (string)b.Tag).ToList();
        if (hidden.Count > 0 && _moreRoot.Items.Count > 0) _moreRoot.Items.Add(new Separator());
        AddCommands(_moreRoot, hidden, icons);
    }

    private void AddCommands(MenuItem parent, IReadOnlyList<string> ids, ResourceDictionary icons)
    {
        string? menu = null;
        foreach (var id in ids)
        {
            var current = _vm!.Registry.Find(id)!.Menu;
            if (menu != null && menu != current) parent.Items.Add(new Separator());
            menu = current;
            parent.Items.Add(MenuBuilder.MakeItem(_vm, id, icons));
        }
    }
}

/// <summary>
/// Rangée horizontale sans troncature : les éléments qui ne tiennent pas sont masqués (<see cref="Visibility.Hidden"/>, sans effet sur la mesure)
/// et <see cref="Overflow"/> apparaît à droite ; <see cref="Pinned"/> reste toujours visible.
/// </summary>
public sealed class OverflowRow : Panel
{
    private readonly HashSet<UIElement> _hidden = new();

    internal UIElement? Overflow { get; set; }
    internal UIElement? Pinned { get; set; }
    internal IReadOnlyCollection<UIElement> Hidden => _hidden;
    internal event Action? OverflowChanged;

    protected override Size MeasureOverride(Size availableSize)
    {
        double height = 0, total = 0;
        foreach (UIElement child in InternalChildren)
        {
            child.Measure(new Size(double.PositiveInfinity, availableSize.Height));
            height = Math.Max(height, child.DesiredSize.Height);
            if (!ReferenceEquals(child, Overflow)) total += child.DesiredSize.Width;
        }
        var width = availableSize.Width;
        var hidden = new HashSet<UIElement>();
        if (!double.IsInfinity(width) && total > width)
        {
            double budget = width - (Overflow?.DesiredSize.Width ?? 0) - (Pinned?.DesiredSize.Width ?? 0);
            bool full = false;
            foreach (UIElement child in InternalChildren)
            {
                if (ReferenceEquals(child, Overflow) || ReferenceEquals(child, Pinned)) continue;
                if (!full && child.DesiredSize.Width <= budget) budget -= child.DesiredSize.Width;
                else { full = true; hidden.Add(child); }
            }
        }
        else if (Overflow != null) hidden.Add(Overflow);

        foreach (UIElement child in InternalChildren) child.Visibility = hidden.Contains(child) ? Visibility.Hidden : Visibility.Visible;
        if (!_hidden.SetEquals(hidden))
        {
            _hidden.Clear();
            _hidden.UnionWith(hidden);
            OverflowChanged?.Invoke();
        }
        return new Size(double.IsInfinity(width) ? total : Math.Min(width, total), height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double x = 0;
        foreach (UIElement child in InternalChildren)
        {
            if (_hidden.Contains(child)) { child.Arrange(new Rect(0, 0, 0, 0)); continue; }
            child.Arrange(new Rect(x, 0, child.DesiredSize.Width, finalSize.Height));
            x += child.DesiredSize.Width;
        }
        return finalSize;
    }
}
