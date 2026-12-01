using System.Globalization;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;

namespace LammeCAD.Domain.Layout;

/// <summary>
/// Points de liaison entre plaques et portes d'une armoire (charnière, passe-câbles), sans nouveau membre persisté : attributs de l'armoire
/// « link.F.N » / « link.P.N » (F = porte, P = plaque, N = indice) = « x;y » en mm de face, et « link.gap » = longueur ajoutée au passage (mm, défaut 0).
/// Un fil entre deux plaques/portes passe par le point de liaison de chacune ; sans point réglé sur l'une des deux, la longueur n'est pas calculée.
/// Valeurs saisies par l'utilisateur, sans source normative. // À VALIDER par un électricien/BE avant usage réel
/// </summary>
public static class SheetLinks
{
    public const string GapKey = "link.gap";
    public const double MaxGap = 10_000;

    public static string KeyOf(LayoutFace face, int sheet) => $"link.{(face == LayoutFace.Front ? 'F' : 'P')}.{sheet.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>Point de liaison de la plaque/porte (mm de face) ; nul si non réglé ou illisible.</summary>
    public static Point2? Get(Enclosure enc, LayoutFace face, int sheet)
    {
        ArgumentNullException.ThrowIfNull(enc);
        if (!enc.Attributes.TryGetValue(KeyOf(face, sheet), out var raw) || raw == null || raw.Length > 64) return null;
        var p = raw.Split(';');
        if (p.Length != 2 || !double.TryParse(p[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var x)
            || !double.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var y)) return null;
        if (!(double.IsFinite(x) && double.IsFinite(y) && Math.Abs(x) <= 1_000_000 && Math.Abs(y) <= 1_000_000)) return null;
        // hors de la face (plaque réduite depuis) : point inexistant, jamais utilisé pour une longueur de fil
        if (sheet < 1 || x < 0 || y < 0 || x > enc.FaceWidth(face, sheet) + 1e-9 || y > enc.FaceHeight(face, sheet) + 1e-9) return null;
        return new Point2(x, y);
    }

    /// <summary>Longueur ajoutée au passage entre deux plaques/portes (mm) ; absente ou illisible = 0.</summary>
    public static double Gap(Enclosure enc)
    {
        ArgumentNullException.ThrowIfNull(enc);
        return enc.Attributes.TryGetValue(GapKey, out var raw) && raw != null && raw.Length <= 32
            && double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var g) && double.IsFinite(g) && g >= 0 && g <= MaxGap ? g : 0;
    }

    /// <summary>Attributs avec le point de liaison réglé (<paramref name="point"/> nul : retiré). Point non fini ou hors de la face → <see cref="ArgumentException"/>.</summary>
    public static ValueMap With(Enclosure enc, LayoutFace face, int sheet, Point2? point)
    {
        ArgumentNullException.ThrowIfNull(enc);
        var key = KeyOf(face, sheet);
        if (point is not { } p) return enc.Attributes.Without(key);
        if (!double.IsFinite(p.X) || !double.IsFinite(p.Y)) throw new ArgumentException("point de liaison non fini");
        if (p.X < 0 || p.Y < 0 || p.X > enc.FaceWidth(face, sheet) + 1e-9 || p.Y > enc.FaceHeight(face, sheet) + 1e-9)
            throw new ArgumentException("le point de liaison doit être sur la face");
        return enc.Attributes.With(key, p.X.ToString("R", CultureInfo.InvariantCulture) + ";" + p.Y.ToString("R", CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// Attributs sans les dimensions (« plate.size.N », « door.size.N »), positions de porte (« door.pos.N ») et points de liaison (« link.P.N », « link.F.N ») des plaques ou portes qui n'existent plus
    /// (indice au-delà du nombre de l'armoire) : appelé quand le nombre de plaques ou de portes diminue, pour que l'armoire reste valide.
    /// </summary>
    public static ValueMap Prune(Enclosure enc)
    {
        ArgumentNullException.ThrowIfNull(enc);
        var map = enc.Attributes;
        foreach (var key in map.Keys.ToList())
        {
            int max;
            string prefix;
            if (key.StartsWith(Enclosure.PlateSizeKey, StringComparison.Ordinal)) (prefix, max) = (Enclosure.PlateSizeKey, enc.Plates);
            else if (key.StartsWith(Enclosure.DoorSizeKey, StringComparison.Ordinal)) (prefix, max) = (Enclosure.DoorSizeKey, enc.Doors);
            else if (key.StartsWith(Enclosure.DoorPositionKey, StringComparison.Ordinal)) (prefix, max) = (Enclosure.DoorPositionKey, enc.Doors);
            else if (key.StartsWith("link.P.", StringComparison.Ordinal)) (prefix, max) = ("link.P.", enc.Plates);
            else if (key.StartsWith("link.F.", StringComparison.Ordinal)) (prefix, max) = ("link.F.", enc.Doors);
            else continue;
            if (int.TryParse(key.AsSpan(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n > max) map = map.Without(key);
        }
        return map;
    }

    /// <summary>Attributs avec la longueur de passage (0 : retirée).</summary>
    public static ValueMap WithGap(Enclosure enc, double gap)
    {
        ArgumentNullException.ThrowIfNull(enc);
        if (!double.IsFinite(gap) || gap < 0 || gap > MaxGap) throw new ArgumentOutOfRangeException(nameof(gap), gap, $"longueur de passage hors [0, {MaxGap}] mm");
        return gap == 0 ? enc.Attributes.Without(GapKey) : enc.Attributes.With(GapKey, gap.ToString("R", CultureInfo.InvariantCulture));
    }
}
