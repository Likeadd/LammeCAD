using System.Windows.Controls;
using System.Windows.Input;
using LammeCAD.UI.ViewModels;

namespace LammeCAD.UI.Panels;

/// <summary>Historique des modifications : double clic = retour à l'étape. Reçoit le ViewModel par <c>DataContext</c>.</summary>
public partial class HistoryPanel : UserControl
{
    public HistoryPanel() => InitializeComponent();

    private void HistoryList_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (HistoryList.SelectedItem is HistoryRow row && DataContext is MainViewModel vm) vm.History.UndoTo(row.Number);
    }
}
