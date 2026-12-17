using System.Windows;
using System.Windows.Controls;

namespace LammeCAD.UI.Themes;

/// <summary>
/// Bande d'onglets en pastilles. Une seule ligne à la taille naturelle quand tout tient ; sinon une grille alignée en colonnes
/// (chaque colonne à la largeur de son onglet le plus large, place restante répartie, lignes équilibrées). Onglets à gauche ou à droite : une colonne.
/// Les marges des onglets font l'espacement ; la marge du panneau compense celle du bord droit et du bas.
/// </summary>
public sealed class PillTabPanel : Panel
{
    private bool Vertical => TemplatedParent is TabControl { TabStripPlacement: Dock.Left or Dock.Right };

    protected override Size MeasureOverride(Size available)
    {
        double maxW = 0, maxH = 0, sumW = 0, sumH = 0;
        foreach (UIElement child in InternalChildren)
        {
            child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            maxW = Math.Max(maxW, child.DesiredSize.Width);
            maxH = Math.Max(maxH, child.DesiredSize.Height);
            sumW += child.DesiredSize.Width;
            sumH += child.DesiredSize.Height;
        }
        if (Vertical) return new Size(maxW, sumH);
        if (double.IsInfinity(available.Width) || sumW <= available.Width) return new Size(sumW, maxH);
        var widths = Columns(available.Width);
        int rows = (int)Math.Ceiling(InternalChildren.Count / (double)widths.Length);
        return new Size(Math.Max(available.Width, widths.Sum()), rows * maxH);
    }

    protected override Size ArrangeOverride(Size final)
    {
        var children = InternalChildren.Cast<UIElement>().ToList();
        if (Vertical)
        {
            double y = 0;
            foreach (var c in children) { c.Arrange(new Rect(0, y, final.Width, c.DesiredSize.Height)); y += c.DesiredSize.Height; }
            return final;
        }
        double maxH = children.Count == 0 ? 0 : children.Max(c => c.DesiredSize.Height);
        if (children.Sum(c => c.DesiredSize.Width) <= final.Width)
        {
            double x = 0;
            foreach (var c in children) { c.Arrange(new Rect(x, 0, c.DesiredSize.Width, maxH)); x += c.DesiredSize.Width; }
            return final;
        }
        var widths = Columns(final.Width);
        double extra = Math.Max(0, final.Width - widths.Sum()) / widths.Length;   // place restante répartie : la grille occupe toute la largeur
        for (int i = 0; i < children.Count; i++)
        {
            int col = i % widths.Length;
            double x = 0;
            for (int k = 0; k < col; k++) x += widths[k] + extra;
            children[i].Arrange(new Rect(x, i / widths.Length * maxH, widths[col] + extra, maxH));
        }
        return final;
    }

    /// <summary>Largeur de chaque colonne (la plus large de ses onglets) pour le plus grand nombre de colonnes qui tient, lignes équilibrées.</summary>
    private double[] Columns(double width)
    {
        var desired = InternalChildren.Cast<UIElement>().Select(c => c.DesiredSize.Width).ToList();
        int n = Math.Max(1, desired.Count);
        double[] best = { desired.DefaultIfEmpty(0).Max() };
        for (int cols = 2; cols <= n; cols++)
        {
            var w = new double[cols];
            for (int i = 0; i < desired.Count; i++) w[i % cols] = Math.Max(w[i % cols], desired[i]);
            if (w.Sum() > width) break;
            best = w;
        }
        // lignes équilibrées : 6 onglets sur 4 colonnes deviennent 2 lignes de 3
        int rows = (int)Math.Ceiling(n / (double)best.Length);
        int balanced = (int)Math.Ceiling(n / (double)rows);
        if (balanced < best.Length)
        {
            best = new double[balanced];
            for (int i = 0; i < desired.Count; i++) best[i % balanced] = Math.Max(best[i % balanced], desired[i]);
        }
        return best;
    }
}
