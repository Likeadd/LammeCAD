using System.Globalization;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;

namespace LammeCAD.Domain.Layout;

/// <summary>
/// Accessoires d'implantation à rôle : barrette de terre (PE) et poignée de sectionneur en porte. Rôle porté par l'attribut « role » d'un élément
/// <see cref="LayoutItemKind.Accessory"/> : aucun membre persisté nouveau, un lecteur antérieur y voit un accessoire ordinaire.
/// </summary>
public static class LayoutAccessories
{
    public const string RoleKey = "role", EarthBar = "pe", Handle = "handle", HandleOfKey = "handle.of", PointsKey = "points";

    /// <summary>Pas de raccordement par défaut d'une barrette PE (mm) et marge à chaque extrémité. // À VALIDER par un électricien/BE avant usage réel</summary>
    public const double DefaultEarthPitch = 10, EarthBarEnd = 10, EarthBarHeight = 15, EarthBarDepth = 20;

    /// <summary>Encombrement par défaut d'une poignée en porte (mm, carré). Indicatif : l'article réel prime. // À VALIDER par un électricien/BE avant usage réel</summary>
    public const double DefaultHandleSize = 60, HandleDepth = 30;

    /// <summary>Écart toléré (mm) entre le centre de la poignée et l'axe du sectionneur reporté en porte.</summary>
    public const double HandleTolerance = 1;

    public static string? RoleOf(LayoutItem i) =>
        i.Kind == LayoutItemKind.Accessory && i.Attributes.TryGetValue(RoleKey, out var r) ? r : null;

    public static bool IsEarthBar(LayoutItem i) => RoleOf(i) == EarthBar;

    public static bool IsHandle(LayoutItem i) => RoleOf(i) == Handle;

    /// <summary>Élément d'implantation (le sectionneur sur la plaque) commandé par la poignée ; nul si absent ou illisible.</summary>
    public static EntityId? HandleTarget(LayoutItem i) =>
        IsHandle(i) && i.Attributes.TryGetValue(HandleOfKey, out var s) && Guid.TryParse(s, out var g) ? new EntityId(g) : null;

    /// <summary>
    /// Points de raccordement proposés pour une barrette PE : arrivée PE, une tresse par porte et par plaque, une âme PE par câble qui aboutit dans
    /// l'armoire, plus 20 % de réserve ; au moins 4. Proposition modifiable, aucune valeur normative.
    /// </summary>
    public static int SuggestEarthPoints(int cablesWithPe, int doors, int plates)
    {
        int needed = 1 + Math.Max(0, doors) + Math.Max(0, plates) + Math.Max(0, cablesWithPe);
        return Math.Max(4, (int)Math.Ceiling(needed * 1.2));
    }

    /// <summary>Encombrement d'une barrette de <paramref name="points"/> points au pas <paramref name="pitch"/> (mm).</summary>
    public static Dimensions EarthBarSize(int points, double pitch)
    {
        if (points < 1 || points > 200) throw new ArgumentOutOfRangeException(nameof(points), "nombre de points hors [1, 200]");
        if (!(pitch is >= 3 and <= 50)) throw new ArgumentOutOfRangeException(nameof(pitch), "pas hors [3, 50] mm");
        return new Dimensions((points * pitch) + (2 * EarthBarEnd), EarthBarHeight, EarthBarDepth);
    }

    public static int PointsOf(LayoutItem i) =>
        i.Attributes.TryGetValue(PointsKey, out var s) && int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? n : 0;

    /// <summary>
    /// Report sur la porte <paramref name="door"/> (coordonnées de la porte) d'un point de la plaque <paramref name="plate"/> : la plaque est supposée
    /// centrée dans l'armoire, la porte à sa position propre (<see cref="Enclosure.DoorPosition"/>).
    /// </summary>
    public static Point2 PlateToDoor(Enclosure enc, int plate, int door, Point2 p)
    {
        var (pw, ph) = enc.PlateSize(plate);
        var dp = enc.DoorPosition(door);
        return new Point2(p.X + ((enc.Width - pw) / 2) - dp.X, p.Y + ((enc.Height - ph) / 2) - dp.Y);
    }
}
