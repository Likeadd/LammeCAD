using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using VoltCAD.UI.ViewModels;

namespace VoltCAD.UI.Panels;

/// <summary>Contenu d'un onglet de document : héberge le canevas du folio affiché et ses surimpressions.</summary>
public partial class FolioHost : UserControl
{
    public FolioHost()
    {
        InitializeComponent();
        // la surimpression « position » vit même quand la barre d'état est masquée : le pointeur est relu ici
        Canvas.MouseMove += (_, e) =>
        {
            if (DataContext is FolioViewModel f && f.Owner.Chrome.IsEpure)
                f.Owner.StatusBarState.SetCursor(f, StatusPanel.WorldAt(f, e.GetPosition(Canvas), VisualTreeHelper.GetDpi(Canvas).PixelsPerDip));
        };
    }
}
