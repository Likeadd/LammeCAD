using System.Windows.Controls;

namespace VoltCAD.UI.Panels;

/// <summary>Barre d'état : chemin du projet, outil, accrochage, curseur, sélection. Reçoit le ViewModel par <c>DataContext</c>.</summary>
public partial class StatusPanel : UserControl
{
    public StatusPanel() => InitializeComponent();
}
