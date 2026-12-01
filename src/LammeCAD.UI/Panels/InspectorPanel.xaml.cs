using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using LammeCAD.UI.ViewModels;

namespace LammeCAD.UI.Panels;

/// <summary>Inspecteur de la sélection : sections repliables, recherche, validation visible. Reçoit le ViewModel par <c>DataContext</c>.</summary>
public partial class InspectorPanel : UserControl
{
    public InspectorPanel() => InitializeComponent();

    private static PropertyRow? RowOf(object sender) => (sender as FrameworkElement)?.DataContext as PropertyRow;

    /// <summary>La saisie est appliquée en quittant le champ (ou par Entrée) ; Échap la reprend.</summary>
    private void Field_LostFocus(object sender, RoutedEventArgs e) => RowOf(sender)?.Commit();

    private void Field_KeyDown(object sender, KeyEventArgs e)
    {
        if (RowOf(sender) is not { } row) return;
        if (e.Key == Key.Enter) { row.Commit(); e.Handled = true; }
        else if (e.Key == Key.Escape && (row.HasPending || row.HasErrors)) { row.Revert(); e.Handled = true; }
    }
}
