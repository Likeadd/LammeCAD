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
    private static readonly string[] MenuNames = { "Fichier", "Édition", "Affichage", "Insertion", "Outils", "Fenêtre", "Aide" };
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
        foreach (var root in new FrameworkElement[] { ExplorerRoot, LibraryRoot, PropsRoot, ResultsList }) root.DataContext = vm;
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
            var top = new MenuItem { Header = name };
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
                Content = def.Title.Replace("…", ""), Command = _vm.Cmd[id], Padding = new Thickness(6, 2, 6, 2),
                ToolTip = sc == null ? def.Title : $"{def.Title} ({sc})",
            });
        }
    }

    private MenuItem MakeItem(string id)
    {
        var def = _vm.Registry.Find(id)!;
        return new MenuItem { Header = def.Title, Command = _vm.Cmd[id], InputGestureText = _vm.Registry.ShortcutOf(id) ?? "" };
    }

    private void AddRecents(MenuItem fileMenu)
    {
        var recents = new MenuItem { Header = "Projets récents", IsEnabled = _vm.RecentProjects.Count > 0 };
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
        foreach (Control c in new Control[] { FolioList, LibTree, LibSearch, ResultsList }) { c.Background = bg; c.Foreground = fg; }
        ExplorerRoot.Background = bg; LibraryRoot.Background = bg; PropsRoot.Background = bg;
        PropsList.Foreground = fg;
        TextElement.SetForeground(PropsRoot, fg);
        TextElement.SetForeground(LibraryRoot, fg);
        TextElement.SetForeground(ExplorerRoot, fg);
    }

    // ---------- événements ----------

    private void Dock_ActiveContentChanged(object? sender, EventArgs e)
    {
        if (Dock.ActiveContent is FolioViewModel f) _vm.ActiveFolio = f;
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
