using System.Windows.Controls;
using System.Windows.Input;
using VoltCAD.UI.ViewModels;

namespace VoltCAD.UI.Panels;

/// <summary>Calques : double clic = calque courant. Reçoit le ViewModel par <c>DataContext</c>.</summary>
public partial class LayersPanel : UserControl
{
    public LayersPanel() => InitializeComponent();

    private void LayersList_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (LayersList.SelectedItem is LayerRow row && DataContext is MainViewModel vm) vm.Registry.Execute("layer.current", new LayerCurrentArgs(row.Name));
    }
}
