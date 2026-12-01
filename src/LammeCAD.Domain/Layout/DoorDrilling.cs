using System.Globalization;
using System.Text.RegularExpressions;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;

namespace LammeCAD.Domain.Layout;

/// <summary>Forme d'une découpe de porte : ronde (diamètre = <see cref="DrillingRow.Width"/>) ou rectangulaire (largeur × hauteur).</summary>
public enum CutoutShape { Round, Rectangular }

/// <summary>
/// État d'une ligne de perçage : <see cref="Known"/> = découpe lue sur l'article ; <see cref="Missing"/> = aucune caractéristique « Perçage » / « Découpe »
/// (ou aucun article) ; <see cref="Unreadable"/> = valeur illisible ; <see cref="UnknownCenter"/> = encombrement inconnu, centre non déterminé.
/// Aucune valeur n'est jamais inventée : seule une ligne <see cref="Known"/> a une forme et des dimensions.
/// </summary>
public enum DrillingStatus { Known, Missing, Unreadable, UnknownCenter }

/// <summary>
/// Ligne du perçage de porte : repère, article, centre (mm de porte, origine haut-gauche) et découpe. <see cref="Width"/> × <see cref="Height"/> : découpe telle que lue
/// sur l'article ; <see cref="Rotation"/> : rotation de la découpe sur la porte (celle de l'appareil posé) ; <see cref="PlacedWidth"/> × <see cref="PlacedHeight"/> :
/// découpe dans les axes de la porte (largeur et hauteur échangées à 90° et 270°). <see cref="DoorWidth"/> × <see cref="DoorHeight"/> : dimensions de la porte ;
/// <see cref="OutsideDoor"/> : découpe connue qui dépasse de la porte (signalée, jamais déplacée).
/// </summary>
public sealed record DrillingRow(
    EntityId Item, EntityId Enclosure, int Door, string Tag, string Article, Point2 Center, CutoutShape? Shape, double Width, double Height,
    DrillingStatus Status, string Detail, Rotation90 Rotation = Rotation90.R0, double DoorWidth = 0, double DoorHeight = 0, bool OutsideDoor = false,
    Point2 DoorPosition = default)
{
    /// <summary>Centre de la découpe dans la face avant de l'armoire (mm) : centre sur la porte + position de la porte (<see cref="Enclosure.DoorPosition"/>).</summary>
    public Point2 EnclosureCenter => new(Center.X + DoorPosition.X, Center.Y + DoorPosition.Y);

    /// <summary>Vrai si la découpe est tournée d'un quart de tour (90° ou 270°) : largeur et hauteur échangées dans les axes de la porte.</summary>
    public bool QuarterTurn => Rotation is Rotation90.R90 or Rotation90.R270;

    /// <summary>Largeur de la découpe dans les axes de la porte (mm), 0 si inconnue.</summary>
    public double PlacedWidth => QuarterTurn ? Height : Width;

    /// <summary>Hauteur de la découpe dans les axes de la porte (mm), 0 si inconnue.</summary>
    public double PlacedHeight => QuarterTurn ? Width : Height;

    /// <summary>Dimensions de la découpe en texte (« Ø 22,5 » ou « 30 × 40 »), vide si inconnue.</summary>
    public string CutoutText => Status != DrillingStatus.Known ? "" : Shape == CutoutShape.Round
        ? "Ø " + LayoutText.Num(Width, 2) : LayoutText.Num(Width, 2) + " × " + LayoutText.Num(Height, 2);

    /// <summary>Découpe dans les axes de la porte (« Ø 22,5 » ou « 40 × 30 » après un quart de tour), vide si inconnue.</summary>
    public string PlacedText => Status != DrillingStatus.Known ? "" : Shape == CutoutShape.Round
        ? "Ø " + LayoutText.Num(Width, 2) : LayoutText.Num(PlacedWidth, 2) + " × " + LayoutText.Num(PlacedHeight, 2);

    /// <summary>Rotation en degrés (0, 90, 180 ou 270).</summary>
    public int RotationDegrees => (int)Rotation;
}

/// <summary>Perçage de porte : lignes triées et source des données.</summary>
public sealed record DrillingReport(ValueList<DrillingRow> Rows, string Source)
{
    /// <summary>Appareils de face avant dont la découpe est inconnue (absente, illisible ou centre indéterminé).</summary>
    public int Unknown => Rows.Count(r => r.Status != DrillingStatus.Known);

    /// <summary>Découpes connues qui dépassent de leur porte.</summary>
    public int Outside => Rows.Count(r => r.OutsideDoor);
}

/// <summary>
/// Perçage de porte (F-12 suite) : pour chaque appareil, bornier ou automate posé sur une porte (<see cref="LayoutFace.Front"/>), la découpe est <b>lue sur l'article</b>
/// (caractéristique « Perçage » ou « Découpe » : « 22,5 », « Ø22,5 mm » = ronde ; « 30 x 40 » ou « 30 × 40 mm » = rectangulaire), au centre de l'emprise de
/// l'appareil. Caractéristique absente ou illisible : ligne signalée, aucune valeur par défaut. La découpe tourne avec l'appareil (<see cref="LayoutItem.Rotation"/> :
/// 0, 90, 180 ou 270°, largeur et hauteur échangées à 90° et 270°) et son centre est celui de l'emprise <b>après</b> rotation ; une découpe qui dépasse de la porte
/// (dimensions propres, <see cref="Enclosure.DoorSize"/>) est signalée. Centre décalé par la caractéristique facultative <see cref="OffsetKeys"/> du même article ;
/// position de la porte dans l'armoire (<see cref="Enclosure.DoorPosition"/>) reportée sur chaque ligne. Fonction pure, rien n'est stocké.
/// // À VALIDER par un électricien/BE avant usage réel : sans décalage déclaré, le centre de la découpe est supposé égal au centre de l'emprise de l'appareil
/// </summary>
public static class DoorDrilling
{
    public const string Source = "Caractéristique « Perçage » ou « Découpe » de l'article (catalogue) ; centre = centre d'emprise de l'appareil posé sur la porte, après rotation, "
        + "décalé de la caractéristique « Décalage découpe » si l'article la donne ; la découpe tourne avec l'appareil";

    /// <summary>Noms de caractéristique reconnus (insensibles à la casse et aux accents).</summary>
    public static readonly IReadOnlyList<string> Keys = new[] { "Perçage", "Découpe" };

    /// <summary>
    /// Noms de la caractéristique d'article donnant le décalage du centre de découpe par rapport au centre de l'emprise (« dx;dy » en mm, axes de l'appareil
    /// non tourné : X vers la droite, Y vers le bas ; tourné avec l'appareil comme un symbole, <see cref="Transform2"/>). Absente : décalage nul (comportement
    /// antérieur). // À VALIDER par un électricien/BE avant usage réel : valeur à lire sur la fiche du constructeur
    /// </summary>
    public static readonly IReadOnlyList<string> OffsetKeys = new[] { "Décalage découpe", "Décalage perçage" };

    /// <summary>Décalage « dx;dy » (mm, virgule ou point décimal) ; faux si illisible, non fini ou au-delà de <see cref="MaxCutout"/> en valeur absolue.</summary>
    public static bool TryParseOffset(string? raw, out double dx, out double dy)
    {
        dx = dy = 0;
        if (raw == null || raw.Length > 64) return false;
        var parts = raw.Split(';');
        return parts.Length == 2 && Num(parts[0], out dx) && Num(parts[1], out dy) && Math.Abs(dx) <= MaxCutout && Math.Abs(dy) <= MaxCutout;

        static bool Num(string s, out double v) =>
            double.TryParse(s.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out v) && double.IsFinite(v);
    }

    /// <summary>Plus grande dimension de découpe acceptée (mm).</summary>
    public const double MaxCutout = 2_000;

    private static readonly Regex Pattern = new(
        @"^\s*(?:[ØøΦφ⌀]|d\s*=?)?\s*(\d+(?:[.,]\d+)?)\s*(?:mm)?\s*(?:[x×*]\s*(\d+(?:[.,]\d+)?)\s*(?:mm)?)?\s*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(50));

    /// <summary>Découpe lue dans un texte ; faux si illisible, nulle, négative ou au-delà de <see cref="MaxCutout"/>.</summary>
    public static bool TryParse(string? raw, out CutoutShape shape, out double width, out double height)
    {
        shape = CutoutShape.Round; width = height = 0;
        if (raw == null || raw.Length > 64) return false;
        try
        {
            var m = Pattern.Match(raw);
            if (!m.Success || !Num(m.Groups[1].Value, out width)) return false;
            if (m.Groups[2].Success)
            {
                if (!Num(m.Groups[2].Value, out height)) return false;
                shape = CutoutShape.Rectangular;
            }
            else height = width;
            return width > 0 && height > 0 && width <= MaxCutout && height <= MaxCutout;
        }
        catch (RegexMatchTimeoutException) { return false; }

        static bool Num(string s, out double v) =>
            double.TryParse(s.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out v) && double.IsFinite(v);
    }

    /// <summary>
    /// Valeur d'une caractéristique de l'article désignée par l'un des <paramref name="names"/> (comparaison repliée), nulle si absente ou vide.
    /// Les noms sont parcourus dans l'ordre donné ; avec <paramref name="readable"/>, la première valeur lisible l'emporte, à défaut la première non vide.
    /// </summary>
    internal static string? Characteristic(Article article, IEnumerable<string> names, out string key, Func<string, bool>? readable = null)
    {
        key = "";
        string? fallback = null, fallbackKey = null;
        foreach (var name in names)
        {
            var folded = CatalogText.Fold(name);
            foreach (var kv in article.Characteristics)
            {
                if (CatalogText.Fold(kv.Key) != folded || string.IsNullOrWhiteSpace(kv.Value)) continue;
                if (readable == null || readable(kv.Value)) { key = kv.Key; return kv.Value; }
                if (fallback == null) { fallback = kv.Value; fallbackKey = kv.Key; }
            }
        }
        key = fallbackKey ?? "";
        return fallback;
    }

    /// <summary>Perçage des appareils de porte ; <paramref name="enclosure"/> nul = toutes les armoires.</summary>
    public static DrillingReport Compute(LayoutContext layout, EntityId? enclosure = null)
    {
        ArgumentNullException.ThrowIfNull(layout);
        var rows = new List<(string Location, DrillingRow Row)>();
        foreach (var it in layout.Items)
        {
            if (it.Face != LayoutFace.Front || it.IsOwn || it.Error() != null) continue;
            if (enclosure is { } only && it.EnclosureId != only) continue;
            if (layout.Entities.GetValueOrDefault(it.EnclosureId) is not Enclosure { } enc || enc.Error() != null) continue;
            var info = layout.Target(it);
            if (!info.Valid) continue;
            var size = LayoutSizes.Resolve(it, layout);
            var center = size.IsKnown ? LayoutSizes.Footprint(it, size).Center : it.Position;
            var entries = layout.Resolve(it).Entries;
            string article = info.ArticleText;

            var (doorW, doorH) = enc.DoorSize(it.Sheet);
            var doorAt = enc.DoorPosition(it.Sheet);
            DrillingRow Row(CutoutShape? s, double w, double h, DrillingStatus st, string detail) =>
                new(it.Id, it.EnclosureId, it.Sheet, info.Tag.Trim(), article, center, s, w, h, st, detail, it.Rotation, doorW, doorH, false, doorAt);

            DrillingRow row = Row(null, 0, 0, DrillingStatus.Missing, entries.Count == 0 ? "aucun article" : "caractéristique « Perçage » ou « Découpe » absente de l'article");
            foreach (var e in entries)
            {
                var a = layout.Articles.Find(e.Reference);
                if (a == null) { row = Row(null, 0, 0, DrillingStatus.Missing, $"{e.Reference} : article inconnu"); continue; }
                if (Characteristic(a, Keys, out var key, s => TryParse(s, out _, out _, out _)) is not { } raw) continue;
                row = TryParse(raw, out var shape, out var w, out var h)
                    ? Row(shape, w, h, DrillingStatus.Known, $"{key} = {raw.Trim()} ({e.Reference})")
                    : Row(null, 0, 0, DrillingStatus.Unreadable, $"{key} illisible : « {raw.Trim()} » ({e.Reference})");
                // décalage facultatif du centre de découpe (même article) : tourne avec l'appareil ; illisible = découpe non placée, jamais ignoré en silence
                if (row.Status == DrillingStatus.Known && Characteristic(a, OffsetKeys, out var okey, s => TryParseOffset(s, out _, out _)) is { } rawOff)
                {
                    if (TryParseOffset(rawOff, out var dx, out var dy))
                    {
                        var d = new Transform2(new Point2(0, 0), it.Rotation).Apply(new Point2(dx, dy));
                        row = row with { Center = new Point2(center.X + d.X, center.Y + d.Y), Detail = row.Detail + $" ; {okey} = {rawOff.Trim()}" };
                    }
                    else row = Row(null, 0, 0, DrillingStatus.Unreadable, $"{okey} illisible : « {rawOff.Trim()} » ({e.Reference})");
                }
                break;
            }
            if (!size.IsKnown) row = row with { Status = DrillingStatus.UnknownCenter, Shape = null, Width = 0, Height = 0, Detail = "encombrement inconnu : centre de la découpe indéterminé" };
            else if (row.Status == DrillingStatus.Known && Outside(row))
                row = row with { OutsideDoor = true, Detail = row.Detail + $" ; dépasse de la porte {LayoutText.Num(doorW, 1)} × {LayoutText.Num(doorH, 1)}" };
            rows.Add((enc.Location, row));
        }
        var sorted = rows.OrderBy(r => r.Location, StringComparer.OrdinalIgnoreCase).ThenBy(r => r.Row.Door)
            .ThenBy(r => r.Row.Center.Y).ThenBy(r => r.Row.Center.X).ThenBy(r => r.Row.Tag, StringComparer.OrdinalIgnoreCase).ThenBy(r => r.Row.Item.Value)
            .Select(r => r.Row).ToList();
        return new DrillingReport(sorted.ToValueList(), Source);
    }

    /// <summary>Vrai si la découpe (dans les axes de la porte) sort du rectangle de la porte.</summary>
    private static bool Outside(DrillingRow r)
    {
        const double eps = 1e-6;
        double hw = r.PlacedWidth / 2, hh = r.PlacedHeight / 2;
        return r.Center.X - hw < -eps || r.Center.Y - hh < -eps || r.Center.X + hw > r.DoorWidth + eps || r.Center.Y + hh > r.DoorHeight + eps;
    }
}
