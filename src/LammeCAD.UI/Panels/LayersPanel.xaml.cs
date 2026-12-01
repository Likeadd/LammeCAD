using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using LammeCAD.UI.ViewModels;

namespace LammeCAD.UI.Panels;

/// <summary>Calques : double clic = calque courant ; menu contextuel, F2 et Suppr = commandes de calque. Reçoit le ViewModel par <c>DataContext</c>.</summary>
public partial class LayersPanel : UserControl
{
    static LayersPanel() =>
        EventManager.RegisterClassHandler(typeof(Window), Keyboard.PreviewKeyDownEvent, new KeyEventHandler((_, e) => RowKey(e)));

    public LayersPanel()
    {
        InitializeComponent();
        LayersList.ContextMenu = new ContextMenu();
        LayersList.ContextMenuOpening += List_ContextMenuOpening;
        // le clic droit n'ouvre que le menu : la ligne n'est désignée qu'au choix d'une entrée
        LayersList.PreviewMouseRightButtonDown += (_, e) => { if (RowAt(e.OriginalSource) != null) e.Handled = true; };
    }

    private LayerRow? RowAt(object source) =>
        source is DependencyObject d && ItemsControl.ContainerFromElement(LayersList, d) is ListViewItem { DataContext: LayerRow row } ? row : null;

    private static void RowKey(KeyEventArgs e)
    {
        if (e.Key is not (Key.F2 or Key.Delete) || Keyboard.Modifiers != ModifierKeys.None) return;
        if (e.OriginalSource is not ListViewItem { DataContext: LayerRow row } item) return;
        for (DependencyObject? d = item; d != null; d = VisualTreeHelper.GetParent(d))
        {
            if (d is not LayersPanel { DataContext: MainViewModel vm }) continue;
            e.Handled = true;
            if (vm.ProjectExplorer.LayerNode(row.Name) is { } node) vm.ProjectExplorer.HandleKey(node, e.Key);
            return;
        }
    }

    private void LayersList_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (LayersList.SelectedItem is LayerRow row && DataContext is MainViewModel vm) vm.Registry.Execute("layer.current", new LayerCurrentArgs(row.Name));
    }

    private void List_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (DataContext is not MainViewModel vm || RowAt(e.OriginalSource) is not { } row || vm.ProjectExplorer.LayerNode(row.Name) is not { } node)
        {
            e.Handled = true;
            return;
        }
        LayersList.ContextMenu!.Items.Clear();
        foreach (var entry in vm.ProjectExplorer.Menu(node))
        {
            var item = new MenuItem { Header = entry.Title, InputGestureText = entry.Gesture, IsEnabled = entry.Enabled };
            System.Windows.Automation.AutomationProperties.SetName(item, entry.Title.Replace("…", ""));
            item.Click += (_, _) => vm.ProjectExplorer.Run(node, entry.CommandId);
            LayersList.ContextMenu.Items.Add(item);
        }
    }
}
