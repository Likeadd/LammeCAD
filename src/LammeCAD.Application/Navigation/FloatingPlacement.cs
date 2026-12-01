namespace LammeCAD.Application.Navigation;

/// <summary>Position d'un élément flottant du canevas (spec 19 § 5), en coordonnées écran (pixels indépendants de l'appareil), sans dépendance d'interface.</summary>
public static class FloatingPlacement
{
    /// <summary>
    /// Coin haut-gauche d'une barre de <paramref name="barW"/> x <paramref name="barH"/> centrée au-dessus de la sélection (rectangle écran
    /// <paramref name="selX"/>, <paramref name="selY"/>, <paramref name="selW"/>, <paramref name="selH"/>) : sous la sélection si elle ne tient pas au-dessus,
    /// toujours recalée dans la zone <paramref name="viewW"/> x <paramref name="viewH"/> avec une marge.
    /// </summary>
    public static (double X, double Y) AboveSelection(double selX, double selY, double selW, double selH, double barW, double barH, double viewW, double viewH,
        double gap = 8, double margin = 8)
    {
        double x = selX + (selW / 2) - (barW / 2);
        double y = selY - barH - gap;
        if (y < margin) y = selY + selH + gap;                    // pas de place au-dessus : en dessous
        return (Clamp(x, margin, viewW - barW - margin), Clamp(y, margin, viewH - barH - margin));
    }

    /// <summary>Borne <paramref name="v"/> à [<paramref name="min"/> ; <paramref name="max"/>] ; si la zone est trop étroite, la borne basse l'emporte.</summary>
    public static double Clamp(double v, double min, double max) => max < min ? min : Math.Min(Math.Max(v, min), max);
}
