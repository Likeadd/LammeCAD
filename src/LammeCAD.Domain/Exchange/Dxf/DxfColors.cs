namespace LammeCAD.Domain.Exchange.Dxf;

/// <summary>
/// Couleurs de l'import DXF : ACI 1-6, 8, 9 et couleur vraie (code 420) seulement ; le reste de l'index (7, 10-255) n'est pas converti (aucune palette de 256 entrées embarquée).
/// </summary>
public static class DxfColors
{
    public const uint Black = 0xFF000000;

    // Mêmes valeurs que l'export DXF (couleurs primaires et secondaires RVB pures ; gris d'usage courant pour 8 et 9).
    // source : couleurs RVB pures (1-6) et gris d'usage courant (8-9) ; non tirée d'une table d'éditeur.
    // À VALIDER par un électricien/BE avant usage réel (couleurs d'un dessin importé, informatives).
    private static readonly (int Aci, uint Argb)[] Table =
    {
        (1, 0xFFFF0000), (2, 0xFFFFFF00), (3, 0xFF00FF00), (4, 0xFF00FFFF), (5, 0xFF0000FF), (6, 0xFFFF00FF), (8, 0xFF414141), (9, 0xFF808080),
    };

    /// <summary>Vrai si l'indice (signe ignoré) est converti : 1-6, 8, 9.</summary>
    public static bool TryAci(int aci, out uint argb)
    {
        int a = aci == int.MinValue ? 0 : Math.Abs(aci);
        foreach (var (i, c) in Table)
            if (i == a) { argb = c; return true; }
        argb = 0;
        return false;
    }

    /// <summary>Couleur vraie 24 bits (code 420) → ARGB opaque.</summary>
    public static uint FromTrueColor(uint rgb) => 0xFF000000u | (rgb & 0x00FFFFFFu);
}
