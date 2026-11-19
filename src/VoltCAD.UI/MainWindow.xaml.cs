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
        MainMenu.Items.Clear();
        foreach (var m in MenuBuilder.BuildMenus(_vm)) MainMenu.Items.Add(m);
        MainToolBar.Items.Clear();
        foreach (var t in MenuBuilder.BuildToolbar(_vm)) MainToolBar.Items.Add(t);
        ApplyChromeTheme();
    }

    // ---------- thème ----------

    private void ApplyTheme()
    {
        var dict = ThemeDictionaries.Load(_vm.ActiveThemeMode);
        Dock.Theme = _vm.IsDark ? new Vs2013DarkTheme() : new Vs2013LightTheme();
        var bg = (Brush)dict[SystemColors.WindowBrushKey];
        var fg = (Brush)dict[SystemColors.WindowTextBrushKey];
        foreach (Control c in new Control[] { FolioList, LibTree, LibSearch, ResultsList, IssuesList, TagIssuesList, ElectricalIssuesList, ConnectionList, FindingsList, StripTree, CableTree, PlcTree, ComponentTree, ExplorerTabs, ResultsTabs }) { c.Background = bg; c.Foreground = fg; }
        ExplorerRoot.Background = bg; LibraryRoot.Background = bg; PropsRoot.Background = bg;
        PropsList.Foreground = fg;
        TextElement.SetForeground(PropsRoot, fg);
        TextElement.SetForeground(LibraryRoot, fg);
        TextElement.SetForeground(ExplorerRoot, fg);
        ApplyChromeTheme();
    }

    /// <summary>
    /// Menus, barre d'outils, barre d'état : couleurs système du thème (<c>Themes/*.xaml</c>) posées au niveau de la fenêtre
    /// (fonds des popups, survols) et pinceaux explicites sur chaque élément construit. Non vérifié à l'écran.
    /// </summary>
    private void ApplyChromeTheme()
    {
        var dict = ThemeDictionaries.Load(_vm.ActiveThemeMode);
        foreach (var key in ThemeDictionaries.SystemKeys) Resources[key] = dict[key];
        Brush chromeBg = (Brush)dict[SystemColors.MenuBrushKey], chromeFg = (Brush)dict[SystemColors.MenuTextBrushKey];
        void Paint(Control c) { c.Background = chromeBg; c.Foreground = chromeFg; }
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
        ToolTray.Background = chromeBg;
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
