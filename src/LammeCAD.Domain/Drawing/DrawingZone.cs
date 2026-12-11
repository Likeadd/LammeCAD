using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;

namespace LammeCAD.Domain.Drawing;

/// <summary>
/// Zone de dessin d'un folio : cadre intérieur moins le cartouche. Le cartouche et les marges sont un habillage extérieur, pas une zone de dessin :
/// les outils y repoussent points et symboles (vers le haut ou la gauche, au plus court, d'un multiple du pas de grille pour rester sur la grille).
/// </summary>
public static class DrawingZone
{
    /// <summary>
    /// Zone interdite du cartouche dans le folio (même placement et même échelle que <see cref="TitleBlocks.Draw"/>) : tout le cartouche, ou sa
    /// <see cref="TitleBlockTemplate.KeepOut"/> (page de garde : son petit cartouche seulement).
    /// </summary>
    public static Rect2 TitleBlockBounds(TitleBlockTemplate t, double folioW, double folioH)
    {
        ArgumentNullException.ThrowIfNull(t);
        double s = TitleBlocks.Scale(t, folioW, folioH);
        double x = folioW - t.RightOffset - (t.Width * s), y = folioH - t.BottomOffset - (t.Height * s);
        var k = t.EffectiveKeepOut;
        return new Rect2(x + (k.X * s), y + (k.Y * s), k.Width * s, k.Height * s);
    }

    /// <summary>Zone de dessin d'un folio : cadre intérieur et rectangle exclu du cartouche.</summary>
    public static (Rect2 Inner, Rect2 TitleBlock) Of(Folio folio, TitleBlockTemplate t)
    {
        ArgumentNullException.ThrowIfNull(folio);
        return (FolioFrame.Of(folio).Inner, TitleBlockBounds(t, folio.Width, folio.Height));
    }

    /// <summary>
    /// Déplacement à appliquer à <paramref name="box"/> (un point = rectangle de taille nulle) pour qu'il reste dans le cadre intérieur et ne
    /// recouvre pas le cartouche ; nul si déjà admis. <paramref name="clampToInner"/> faux : seul le cartouche est exclu (les marges restent tolérées). Un objet plus grand que le cadre intérieur n'est pas borné par celui-ci.
    /// </summary>
    public static Vector2 Push(Rect2 box, Rect2 inner, Rect2 titleBlock, double grid, bool clampToInner = true)
    {
        if (box.IsEmpty || !double.IsFinite(box.X) || !double.IsFinite(box.Y)) return default;
        double g = grid > 0 && double.IsFinite(grid) ? grid : 1;
        double dx = 0, dy = 0;
        if (clampToInner && !inner.IsEmpty)
        {
            if (box.Width <= inner.Width)
            {
                if (box.X < inner.X - Eps) dx = Steps(inner.X - box.X, g);
                else if (box.Right > inner.Right + Eps) dx = -Steps(box.Right - inner.Right, g);
            }
            if (box.Height <= inner.Height)
            {
                if (box.Y < inner.Y - Eps) dy = Steps(inner.Y - box.Y, g);
                else if (box.Bottom > inner.Bottom + Eps) dy = -Steps(box.Bottom - inner.Bottom, g);
            }
        }
        var moved = new Rect2(box.X + dx, box.Y + dy, box.Width, box.Height);
        if (!titleBlock.IsEmpty && Overlaps(moved, titleBlock))
        {
            // au-dessus (bord bas strictement au-dessus du cartouche) ou à gauche (bord droit strictement à gauche) : le plus court
            double up = Steps(moved.Bottom - titleBlock.Y, g, strict: true), left = Steps(moved.Right - titleBlock.X, g, strict: true);
            bool upFits = inner.IsEmpty || moved.Y - up >= inner.Y - Eps, leftFits = inner.IsEmpty || moved.X - left >= inner.X - Eps;
            if (upFits && (up <= left || !leftFits)) dy -= up;
            else dx -= left;
        }
        return new Vector2(dx, dy);
    }

    /// <summary>Point admis le plus proche (voir <see cref="Push"/>).</summary>
    public static Point2 Constrain(Point2 p, Rect2 inner, Rect2 titleBlock, double grid, bool clampToInner = true)
    {
        var d = Push(new Rect2(p.X, p.Y, 0, 0), inner, titleBlock, grid, clampToInner);
        return new Point2(p.X + d.X, p.Y + d.Y);
    }

    /// <summary>Vrai si <paramref name="box"/> empiète sur l'intérieur du cartouche (le contact avec son bord n'est pas un recouvrement).</summary>
    public static bool Overlaps(Rect2 box, Rect2 titleBlock) =>
        box.Right > titleBlock.X + Eps && box.X < titleBlock.Right - Eps && box.Bottom > titleBlock.Y + Eps && box.Y < titleBlock.Bottom - Eps
        || (box.Width == 0 && box.Height == 0 && box.X >= titleBlock.X - Eps && box.X <= titleBlock.Right + Eps && box.Y >= titleBlock.Y - Eps && box.Y <= titleBlock.Bottom + Eps);

    private const double Eps = 1e-6;

    /// <summary>Plus petit multiple de <paramref name="g"/> couvrant <paramref name="d"/> (strict : le dépasse, pour quitter le bord).</summary>
    private static double Steps(double d, double g, bool strict = false)
    {
        double k = Math.Ceiling((d / g) - Eps);
        if (strict && (k * g) - d < Eps) k++;
        return Math.Max(strict ? 1 : 0, k) * g;
    }
}
