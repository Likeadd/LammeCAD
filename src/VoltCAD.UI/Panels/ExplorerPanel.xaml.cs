using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using VoltCAD.Application.Localization;
using VoltCAD.UI.ViewModels;

namespace VoltCAD.UI.Panels;

/// <summary>Explorateur : folios, composants, borniers, câbles, automates. Reçoit le ViewModel par <c>DataContext</c>, n'accède jamais à la fenêtre principale.</summary>
public partial class ExplorerPanel : UserControl
{
    public ExplorerPanel() => InitializeComponent();

    private MainViewModel? Vm => DataContext as MainViewModel;

    private void LogicalTree_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (Vm is { } vm && ((TreeView)sender).SelectedItem is ComponentNode node && !vm.Trees.Navigate(node)) vm.Log(Text.Get("mainwindowxaml.001"));
    }

    private void LogicalTree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (e.NewValue is ComponentNode node) Vm?.SelectLogical(node.Id);
    }

    private void ComponentTree_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (ComponentTree.SelectedItem is ComponentNode node) Vm?.Components.Navigate(node);
    }
}
