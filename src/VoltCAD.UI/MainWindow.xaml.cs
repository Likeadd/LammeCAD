using VoltCAD.Application.Localization;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using AvalonDock.Themes;
using VoltCAD.UI.ViewModels;

namespace VoltCAD.UI;

public partial class MainWindow : Window
{
    private static readonly string[] MenuNames = { "Fichier", "Édition", "Affichage", "Insertion", "Composants", "Borniers/Connecteurs", "Fils/Câbles", "Automates", "Implantation", "Rapports", "Catalogue d'articles", "Vérification", "Révisions", "Outils", "Fenêtre", "Aide" };
    private static readonly string[] ToolbarIds =
    {
        "file.new", "file.open", "file.save", "-", "edit.undo", "edit.redo", "-",
        "draw.select", "draw.wire", "draw.line", "draw.rect", "draw.circle", "draw.arc", "draw.polyline", "draw.text", "-",
        "view.zoom.in", "view.zoom.out", "view.zoom.fit", "view.theme.toggle",
    };

    private readonly MainViewModel _vm;
    private readonly string? _startupFile;

    public MainWindow(MainViewModel vm, string? startupFile)
    {
        _vm = vm;
        _startupFile = startupFile;
        InitializeComponent();
        DataContext = vm;
        vm.Owner = this;
        foreach (var root in new FrameworkElement[] { ExplorerTabs, LibraryRoot, PropsRoot, ResultsTabs }) root.DataContext = vm;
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

        vm.MenusChanged += BuildMenus;
        vm.ThemeChanged += ApplyTheme;
        vm.ExitRequested += Close;
        vm.ResultsTabRequested += i => ResultsTabs.SelectedIndex = i;
        vm.ShowLibraryRequested += () => { LibraryPane.IsActive = true; LibSearch.Focus(); };
        vm.ActivateRequested += f => Dispatcher.BeginInvoke(() => Dock.ActiveContent = f);
        BuildMenus();
        ApplyTheme();
        // Démarrage différé : la fenêtre s'affiche d'abord, la bibliothèque se charge en arrière-plan.
        Loaded += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => vm.Startup(_startupFile));
    }

    // ---------- menus et barre d'outils alimentés par le registre ----------

    private void BuildMenus()
    {
        var reg = _vm.Registry;
        MainMenu.Items.Clear();
        foreach (var name in MenuNames.Concat(reg.All.Select(d => d.Menu)).Distinct())
        {
            var top = new MenuItem { Header = reg.MenuTitle(name) };
            foreach (var id in _vm.MenuOrder.Where(i => reg.Find(i)?.Menu == name))
            {
                if (_vm.SeparatorBefore(id) && top.Items.Count > 0) top.Items.Add(new Separator());
                top.Items.Add(MakeItem(id));
                if (id == "file.open") AddRecents(top);
            }
            if (top.Items.Count > 0) MainMenu.Items.Add(top);
        }

        MainToolBar.Items.Clear();
        foreach (var id in ToolbarIds)
        {
            if (id == "-") { MainToolBar.Items.Add(new Separator()); continue; }
            var def = reg.Find(id);
            if (def == null) continue;
            var sc = reg.ShortcutOf(id);
            MainToolBar.Items.Add(new Button
            {
                Content = reg.Title(id).Replace("…", ""), Command = _vm.Cmd[id], Padding = new Thickness(6, 2, 6, 2),
                ToolTip = sc == null ? reg.Title(id) : $"{reg.Title(id)} ({sc})",
            });
        }
        ApplyChromeTheme();
    }

    private MenuItem MakeItem(string id)
    {
        var def = _vm.Registry.Find(id)!;
        return new MenuItem { Header = _vm.Registry.Title(id), Command = _vm.Cmd[id], InputGestureText = _vm.Registry.ShortcutOf(id) ?? "" };
    }

    private void AddRecents(MenuItem fileMenu)
    {
        var recents = new MenuItem { Header = Text.Get("mainwindowxaml.006"), IsEnabled = _vm.RecentProjects.Count > 0 };
        foreach (var p in _vm.RecentProjects)
            recents.Items.Add(new MenuItem { Header = p.Replace("_", "__"), Command = _vm.Cmd["file.open"], CommandParameter = p });
        fileMenu.Items.Add(recents);
    }

    // ---------- thème ----------

    private void ApplyTheme()
    {
        bool dark = _vm.IsDark;
        Dock.Theme = dark ? new Vs2013DarkTheme() : new Vs2013LightTheme();
        var bg = new SolidColorBrush(dark ? Color.FromRgb(0x25, 0x25, 0x26) : Colors.White);
        var fg = new SolidColorBrush(dark ? Color.FromRgb(0xF1, 0xF1, 0xF1) : Colors.Black);
        foreach (Control c in new Control[] { FolioList, LibTree, LibSearch, ResultsList, IssuesList, TagIssuesList, ElectricalIssuesList, ConnectionList, FindingsList, StripTree, CableTree, PlcTree, ComponentTree, ExplorerTabs, ResultsTabs }) { c.Background = bg; c.Foreground = fg; }
        ExplorerRoot.Background = bg; LibraryRoot.Background = bg; PropsRoot.Background = bg;
        PropsList.Foreground = fg;
        TextElement.SetForeground(PropsRoot, fg);
        TextElement.SetForeground(LibraryRoot, fg);
        TextElement.SetForeground(ExplorerRoot, fg);
        ApplyChromeTheme();
    }

    /// <summary>
    /// Menus, barre d'outils, barre d'état : couleurs système remplacées au niveau de la fenêtre (fonds des popups et survols des menus)
    /// et pinceaux explicites sur chaque élément construit (le thème clair retire ces surcharges et rend la main au thème Windows).
    /// </summary>
    private void ApplyChromeTheme()
    {
        bool dark = _vm.IsDark;
        var keys = new (ResourceKey Key, Color Dark)[]
        {
            (SystemColors.MenuBrushKey, Color.FromRgb(0x2D, 0x2D, 0x30)), (SystemColors.MenuBarBrushKey, Color.FromRgb(0x2D, 0x2D, 0x30)),
            (SystemColors.MenuTextBrushKey, Color.FromRgb(0xF1, 0xF1, 0xF1)), (SystemColors.ControlBrushKey, Color.FromRgb(0x2D, 0x2D, 0x30)),
            (SystemColors.ControlTextBrushKey, Color.FromRgb(0xF1, 0xF1, 0xF1)), (SystemColors.WindowBrushKey, Color.FromRgb(0x25, 0x25, 0x26)),
            (SystemColors.WindowTextBrushKey, Color.FromRgb(0xF1, 0xF1, 0xF1)), (SystemColors.HighlightBrushKey, Color.FromRgb(0x3E, 0x3E, 0x42)),
            (SystemColors.HighlightTextBrushKey, Color.FromRgb(0xFF, 0xFF, 0xFF)), (SystemColors.ControlLightBrushKey, Color.FromRgb(0x3E, 0x3E, 0x42)),
            (SystemColors.GrayTextBrushKey, Color.FromRgb(0x99, 0x99, 0x99)),
        };
        foreach (var (key, color) in keys)
        {
            if (dark) Resources[key] = new SolidColorBrush(color);
            else Resources.Remove(key);
        }
        Brush? chromeBg = dark ? new SolidColorBrush(Color.FromRgb(0x2D, 0x2D, 0x30)) : null;
        Brush? chromeFg = dark ? new SolidColorBrush(Color.FromRgb(0xF1, 0xF1, 0xF1)) : null;
        void Paint(Control c)
        {
            if (chromeBg == null) { c.ClearValue(Control.BackgroundProperty); c.ClearValue(Control.ForegroundProperty); }
            else { c.Background = chromeBg; c.Foreground = chromeFg; }
        }
        void PaintItems(ItemsControl parent)
        {
            foreach (var item in parent.Items)
                if (item is Control c)
                {
                    Paint(c);
                    if (item is ItemsControl sub) PaintItems(sub);
                }
        }
        Paint(MainMenu); PaintItems(MainMenu);
        Paint(MainToolBar); PaintItems(MainToolBar);
        Paint(MainStatusBar);
        ToolTray.Background = chromeBg ?? SystemColors.ControlBrush;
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
        _vm.Shutdown();
    }
}
