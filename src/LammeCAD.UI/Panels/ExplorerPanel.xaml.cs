using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using LammeCAD.Application.Commands;
using LammeCAD.UI.ViewModels;

namespace LammeCAD.UI.Panels;

/// <summary>
/// Explorateur : projet, folios, composants, borniers, câbles, automates, calques. Reçoit le ViewModel par <c>DataContext</c>, n'accède jamais à la
/// fenêtre principale. Ce code ne fait que traduire les gestes (clic, clavier, menu, glisser) en appels de <see cref="ProjectExplorerViewModel"/>.
/// </summary>
public partial class ExplorerPanel : UserControl
{
    private Point _pressed;
    private ExplorerNode? _dragCandidate;

    /// <summary>
    /// F2, Suppr et Entrée visent le nœud ayant le focus. La fenêtre traite ses raccourcis en phase tunnel (Suppr = supprimer la sélection du dessin) :
    /// un gestionnaire de classe passe avant elle, sans que ce panneau la référence.
    /// </summary>
    static ExplorerPanel() =>
        EventManager.RegisterClassHandler(typeof(Window), Keyboard.PreviewKeyDownEvent, new KeyEventHandler((_, e) => NodeKey(e)));

    public ExplorerPanel()
    {
        InitializeComponent();
        foreach (var view in new ItemsControl[] { ProjectTree, FolioList, ComponentTree, StripTree, CableTree, PlcTree, LayerTree })
        {
            view.ContextMenu = new ContextMenu();
            view.ContextMenuOpening += View_ContextMenuOpening;
            view.PreviewMouseRightButtonDown += View_RightButtonDown;
            view.MouseDoubleClick += View_DoubleClick;
            if (view is TreeView tree) tree.SelectedItemChanged += Tree_SelectedItemChanged;
        }
        foreach (var view in new ItemsControl[] { ProjectTree, FolioList })
        {
            view.PreviewMouseLeftButtonDown += Drag_ButtonDown;
            view.PreviewMouseMove += Drag_Move;
        }
        IsVisibleChanged += (_, _) => Vm?.ProjectExplorer.SetShown(IsVisible);
        AllowDrop = true;
        DragEnter += Drag_Over;
        DragOver += Drag_Over;
        Drop += Drag_Drop;
    }

    private MainViewModel? Vm => DataContext as MainViewModel;

    // ---------- nœud sous un élément ----------

    private static DependencyObject? ParentOf(DependencyObject d) =>
        d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);

    private static ExplorerNode? NodeAt(object? source)
    {
        for (var d = source as DependencyObject; d != null; d = ParentOf(d))
        {
            if (d is TreeViewItem { DataContext: ExplorerNode a }) return a;
            if (d is ListBoxItem { DataContext: ExplorerNode b }) return b;
        }
        return null;
    }

    private static ExplorerPanel? Owner(object? source)
    {
        for (var d = source as DependencyObject; d != null; d = ParentOf(d))
            if (d is ExplorerPanel panel) return panel;
        return null;
    }

    // ---------- clavier ----------

    private static void NodeKey(KeyEventArgs e)
    {
        if (e.Key is not (Key.F2 or Key.Delete or Key.Enter) || Keyboard.Modifiers != ModifierKeys.None) return;
        if (e.OriginalSource is not (TreeViewItem or ListBoxItem) || Owner(e.OriginalSource)?.Vm is not { } vm) return;
        if (NodeAt(e.OriginalSource) is not { } node) return;
        // Suppr sur un nœud sans commande ne doit pas retomber sur la sélection du dessin
        e.Handled = true;
        if (e.Key == Key.Enter) vm.ProjectExplorer.Activate(node);
        else vm.ProjectExplorer.HandleKey(node, e.Key);
    }

    // ---------- souris ----------

    private void Tree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        // un changement venu du modèle (repère du folio actif) n'a pas le focus : il ne doit rien déclencher
        if (e.NewValue is ExplorerNode node && ((TreeView)sender).IsKeyboardFocusWithin) Vm?.ProjectExplorer.Select(node);
    }

    private void View_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left && NodeAt(e.OriginalSource) is { } node) Vm?.ProjectExplorer.Activate(node);
    }

    /// <summary>Le clic droit n'ouvre que le menu : ni focus ni sélection (ils activeraient un folio ou un objet).</summary>
    private void View_RightButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (NodeAt(e.OriginalSource) != null) e.Handled = true;
    }

    private void View_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        var view = (ItemsControl)sender;
        var node = NodeAt(e.OriginalSource);
        var items = node == null || Vm == null ? Array.Empty<ExplorerMenuItem>() : Vm.ProjectExplorer.Menu(node);
        if (items.Count == 0) { e.Handled = true; return; }
        view.ContextMenu!.Items.Clear();
        foreach (var entry in items)
        {
            var item = new MenuItem { Header = entry.Title, InputGestureText = entry.Gesture, IsEnabled = entry.Enabled };
            System.Windows.Automation.AutomationProperties.SetName(item, entry.Title.Replace("…", ""));
            item.Click += (_, _) => Vm?.ProjectExplorer.Run(node!, entry.CommandId);
            view.ContextMenu.Items.Add(item);
        }
    }

    // ---------- glisser-déposer des folios ----------

    private void Drag_ButtonDown(object sender, MouseButtonEventArgs e)
    {
        _pressed = e.GetPosition(this);
        _dragCandidate = NodeAt(e.OriginalSource);
    }

    private void Drag_Move(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _dragCandidate is not { } node) return;
        var delta = e.GetPosition(this) - _pressed;
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        _dragCandidate = null;
        if (ProjectExplorerViewModel.DragData(node) is { } data)
            DragDrop.DoDragDrop((DependencyObject)sender, new DataObject(DragFormats.FolioId, data), DragDropEffects.Move);
    }

    /// <summary>Seul un folio posé sur un folio est accepté ; les autres formats (fichiers) remontent à la fenêtre.</summary>
    private void Drag_Over(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DragFormats.FolioId)) return;
        bool ok = Vm?.ProjectExplorer.CanDrop(e.Data.GetData(DragFormats.FolioId) as string, NodeAt(e.OriginalSource)) == true;
        e.Effects = ok ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    private void Drag_Drop(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DragFormats.FolioId)) return;
        e.Handled = true;
        Vm?.ProjectExplorer.Drop(e.Data.GetData(DragFormats.FolioId) as string, NodeAt(e.OriginalSource));
    }

    // ---------- développement ----------

    private void ClearSearch_Click(object sender, RoutedEventArgs e)
    {
        ExplorerFilterBox.Clear();
        ExplorerFilterBox.Focus();
    }

    private void ExpandAll_Click(object sender, RoutedEventArgs e)
    {
        if (Vm is { } vm) vm.ProjectExplorer.ExpandAll(vm.ProjectExplorer.Branches[Math.Max(0, ExplorerTabs.SelectedIndex)]);
    }

    private void CollapseAll_Click(object sender, RoutedEventArgs e)
    {
        if (Vm is { } vm) vm.ProjectExplorer.CollapseAll(vm.ProjectExplorer.Branches[Math.Max(0, ExplorerTabs.SelectedIndex)]);
    }
}
