using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using LammeCAD.Application.Localization;
using LammeCAD.Application.Navigation;
using LammeCAD.UI.ViewModels;

namespace LammeCAD.UI.Panels;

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
    private FolioViewModel? _watchedFolio;

    public TopBarPanel()
    {
        InitializeComponent();
        _moreRoot.Header = Text.Get("shell.more");
        AutomationProperties.SetName(_moreRoot, Text.Get("shell.more"));
        _more.Items.Add(_moreRoot);
        DomainRow.OverflowChanged += QueueMore;
        EpureSearchIcon.Data = MenuBuilder.IconGeometry("tools.search");
        EpureProject.Click += (_, _) => _vm?.Registry.Execute("folio.rename");
        EpureProject.ToolTip = Text.Get("chrome.project.rename");
        AutomationProperties.SetName(EpureProject, Text.Get("chrome.project.rename"));
        DataContextChanged += (_, e) => Bind(e.NewValue as MainViewModel);
        Loaded += (_, _) => Bind(DataContext as MainViewModel);
        Unloaded += (_, _) => Bind(null);
    }

    /// <summary>
    /// Sort annuler, rétablir, apparence et menu « ≡ » de la barre du haut, en deux rangées de deux pour le bas du rail de gauche.
    /// Les champs (<c>EpureQuick</c>, <c>EpureSettings</c>, <c>EpureMenu</c>) restent remplis par cette barre.
    /// </summary>
    internal FrameworkElement DetachEpureActions()
    {
        var host = new StackPanel { Margin = new Thickness(0, 2, 0, 4) };
        var menus = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 0) };
        var grid = (Grid)EpureQuick.Parent;
        foreach (var element in new FrameworkElement[] { EpureQuick, EpureSettings, EpureMenu })
        {
            grid.Children.Remove(element);
            element.HorizontalAlignment = HorizontalAlignment.Center;
            element.SetResourceReference(System.Windows.Documents.TextElement.FontSizeProperty, "Volt.FontSize");
        }
        _inRail = true;
        Rebuild();
        var line = new Border { Height = 1, Margin = new Thickness(12, 0, 12, 6) };
        line.SetResourceReference(Border.BackgroundProperty, "Volt.Border");
        host.Children.Add(line);
        host.Children.Add(EpureQuick);
        menus.Children.Add(EpureSettings);
        menus.Children.Add(EpureMenu);
        host.Children.Add(menus);
        foreach (var button in EpureQuick.Children.OfType<Button>()) button.Width = RailActionWidth;
        return host;
    }

    private bool _inRail;

    /// <summary>En-tête d'un menu du rail : icône puis libellé court en dessous, comme les espaces de travail.</summary>
    private void RailHeader(MenuItem item, string label)
    {
        if (!_inRail) return;
        var header = item.Header;
        item.Header = null;   // l'icône quitte l'en-tête avant d'entrer dans le panneau
        var text = new TextBlock { Text = label, FontSize = 10, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 2, 0, 0) };
        if (header is FrameworkElement icon) icon.HorizontalAlignment = HorizontalAlignment.Center;
        var panel = new StackPanel();
        if (header is UIElement element) panel.Children.Add(element); else panel.Children.Add(new TextBlock { Text = header?.ToString(), HorizontalAlignment = HorizontalAlignment.Center });
        panel.Children.Add(text);
        item.Header = panel;
    }

    /// <summary>Largeur d'un bouton d'annulation dans le rail (deux par rangée de 64 px).</summary>
    private const double RailActionWidth = 30;

    /// <summary>Boutons de domaine, dans l'ordre du catalogue.</summary>
    internal IReadOnlyList<ToggleButton> DomainButtons { get; private set; } = Array.Empty<ToggleButton>();

    /// <summary>Boutons des commandes du domaine actif (visibles ou débordés).</summary>
    internal IReadOnlyList<Button> CommandButtons { get; private set; } = Array.Empty<Button>();

    /// <summary>Entrée « Plus » de la seconde rangée.</summary>
    internal MenuItem More => _moreRoot;

    /// <summary>Ouvre le bouton « Menus » (Alt, F10).</summary>
    internal void OpenMenus()
    {
        var menu = EpureBar.Visibility == Visibility.Visible ? EpureMenu : MainMenu;
        if (menu.Items.Count == 0 || menu.Items[0] is not MenuItem root) return;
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
            _vm.Chrome.PropertyChanged -= OnChromeChanged;
            WatchFolio(null);
        }
        _vm = vm;
        if (_vm == null) return;
        _vm.MenusChanged += Rebuild;
        _vm.PropertyChanged += OnVmChanged;
        _vm.Chrome.PropertyChanged += OnChromeChanged;
        Rebuild();
    }

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.ActiveDomain)) BuildDomainRow();
        else if (e.PropertyName is nameof(MainViewModel.Title) or nameof(MainViewModel.ProjectDisplayName) or nameof(MainViewModel.ActiveFolio)) UpdateProject();
    }

    private void OnChromeChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ChromeViewModel.IsEpure)) ApplyMode();
    }

    /// <summary>Habillage épuré : une seule rangée de 44 px ; classique : les deux rangées (domaines).</summary>
    private void ApplyMode()
    {
        bool epure = _vm?.Chrome.IsEpure ?? false;
        EpureBar.Visibility = epure ? Visibility.Visible : Visibility.Collapsed;
        ClassicRow1.Visibility = ClassicRow2.Visibility = epure ? Visibility.Collapsed : Visibility.Visible;
    }

    private void WatchFolio(FolioViewModel? folio)
    {
        if (ReferenceEquals(_watchedFolio, folio)) return;
        if (_watchedFolio != null) _watchedFolio.PropertyChanged -= OnFolioChanged;
        _watchedFolio = folio;
        if (_watchedFolio != null) _watchedFolio.PropertyChanged += OnFolioChanged;
    }

    private void OnFolioChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(FolioViewModel.Title)) UpdateProject();
    }

    /// <summary>Projet / folio actif et pastille d'enregistrement (vert = enregistré, orange = modifié ; l'état est aussi dit par l'infobulle et le nom d'automatisation).</summary>
    private void UpdateProject()
    {
        if (_vm == null) return;
        WatchFolio(_vm.ActiveFolio);
        var name = _vm.ProjectDisplayName.TrimEnd('*', ' ');
        EpureProjectName.Text = name;
        EpureFolioName.Text = "  /  " + (_vm.ActiveFolio?.Title ?? Text.Get("chrome.project.none"));
        var state = Text.Get(_vm.IsModified ? "chrome.state.modified" : "chrome.state.saved");
        EpureState.SetResourceReference(Shape.FillProperty, _vm.IsModified ? "Volt.Warning" : "Volt.Success");
        EpureState.ToolTip = state;
        EpureProject.ToolTip = _vm.ProjectPathText is { Length: > 0 } path ? $"{Text.Get("chrome.project.rename")} — {path}" : Text.Get("chrome.project.rename");
        AutomationProperties.SetHelpText(EpureProject, state);
    }

    private void Rebuild()
    {
        if (_vm == null) return;
        var shortcut = LammeCAD.Application.Commands.ShortcutRules.Display(_vm.Registry.ShortcutOf("tools.search"));
        SearchText.Text = Text.Get("shell.search.field") + (shortcut == null ? "" : $"  {shortcut}");
        SearchButton.Command = _vm.Cmd["tools.search"];
        AutomationProperties.SetName(SearchButton, Text.Get("search.name"));
        SettingsMenu.Items.Clear();
        SettingsMenu.Items.Add(MenuBuilder.BuildSettingsMenu(_vm));
        BuildEpure();
        ApplyMode();
        UpdateProject();
        BuildDomainRow();
    }

    /// <summary>Contenu de la barre épurée : recherche (palette Ctrl+K), annuler / rétablir, apparence (⚙), menu « ≡ » (menus complets).</summary>
    private void BuildEpure()
    {
        var vm = _vm!;
        var icons = MenuBuilder.LoadIcons();
        var shortcut = LammeCAD.Application.Commands.ShortcutRules.Display(vm.Registry.ShortcutOf("tools.search"));
        EpureSearchText.Text = Text.Get("chrome.search.prompt");
        EpureSearchKey.Text = shortcut == null ? "" : shortcut.Replace("+", " ");
        EpureSearch.Command = vm.Cmd["tools.search"];
        AutomationProperties.SetName(EpureSearch, Text.Get("search.name"));
        EpureQuick.Children.Clear();
        foreach (var id in new[] { "edit.undo", "edit.redo" })
            if (vm.Registry.Find(id) != null)
            {
                var button = MenuBuilder.BuildCommandButton(vm, icons, id);
                button.Style = (Style)Resources["EpureIconButton"];
                button.Width = RailActionWidth;
                if (button.Content is FrameworkElement icon) MenuBuilder.IconSized(icon, 20, 1.8);
                EpureQuick.Children.Add(button);
            }
        EpureSettings.Items.Clear();
        var settings = MenuBuilder.BuildSettingsMenu(vm);
        settings.ToolTip = Text.Get("chrome.appearance");
        RailHeader(settings, Text.Get("chrome.rail.settings"));
        EpureSettings.Items.Add(settings);
        EpureMenu.Items.Clear();
        var root = MenuBuilder.BuildMenus(vm)[0];
        var title = Text.Get("chrome.menu.main");
        root.Header = icons[MenuBuilder.IconKey("shell.menu")] is Geometry g ? MenuBuilder.IconVisual(icons, "shell.menu", g, typeof(MenuItem)) : "≡";
        RailHeader(root, Text.Get("chrome.rail.menu"));
        root.ToolTip = title;
        AutomationProperties.SetName(root, title);
        EpureMenu.Items.Add(root);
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
