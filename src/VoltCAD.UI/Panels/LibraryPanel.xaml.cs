using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using VoltCAD.UI.ViewModels;

namespace VoltCAD.UI.Panels;

/// <summary>Bibliothèque de symboles : recherche, arbre, insertion par double clic. Reçoit le ViewModel par <c>DataContext</c>.</summary>
public partial class LibraryPanel : UserControl
{
    public LibraryPanel() => InitializeComponent();

    private MainViewModel? Vm => DataContext as MainViewModel;

    private void LibTree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (Vm is { } vm) vm.Library.SelectedKey = (e.NewValue as SymbolNode)?.Key;
    }

    private void LibTree_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (LibTree.SelectedItem is SymbolNode n) Vm?.Registry.Execute("symbol.insert", n.Key);
    }
}
