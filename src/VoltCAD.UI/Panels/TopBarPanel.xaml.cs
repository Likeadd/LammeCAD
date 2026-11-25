using System.Windows.Controls;

namespace VoltCAD.UI.Panels;

/// <summary>Haut de fenêtre : menu, barres d'outils (fichier, dessin) et bandeau d'avertissement de calcul. Reçoit le ViewModel par <c>DataContext</c>.</summary>
public partial class TopBarPanel : UserControl
{
    public TopBarPanel() => InitializeComponent();

    /// <summary>Remet le menu en première ligne du panneau (après un passage dans la barre de titre).</summary>
    internal void RestoreMenu()
    {
        if (!Stack.Children.Contains(MainMenu)) Stack.Children.Insert(0, MainMenu);
    }
}
