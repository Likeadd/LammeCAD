using System.Globalization;
using System.Text.RegularExpressions;
using VoltCAD.Domain.Articles;
using VoltCAD.Domain.Entities;
using VoltCAD.Domain.Geometry;

namespace VoltCAD.Domain.Layout;

/// <summary>Forme d'une découpe de porte : ronde (diamètre = <see cref="DrillingRow.Width"/>) ou rectangulaire (largeur × hauteur).</summary>
public enum CutoutShape { Round, Rectangular }

/// <summary>
/// État d'une ligne de perçage : <see cref="Known"/> = découpe lue sur l'article ; <see cref="Missing"/> = aucune caractéristique « Perçage » / « Découpe »
/// (ou aucun article) ; <see cref="Unreadable"/> = valeur illisible ; <see cref="UnknownCenter"/> = encombrement inconnu, centre non déterminé.
/// Aucune valeur n'est jamais inventée : seule une ligne <see cref="Known"/> a une forme et des dimensions.
/// </summary>
public enum DrillingStatus { Known, Missing, Unreadable, UnknownCenter }

/// <summary>Ligne du perçage de porte : repère, article, centre (mm de porte, origine haut-gauche) et découpe.</summary>
public sealed record DrillingRow(
    EntityId Item, EntityId Enclosure, int Door, string Tag, string Article, Point2 Center, CutoutShape? Shape, double Width, double Height,
    DrillingStatus Status, string Detail)
{
    /// <summary>Dimensions de la découpe en texte (« Ø 22,5 » ou « 30 × 40 »), vide si inconnue.</summary>
    public string CutoutText => Status != DrillingStatus.Known ? "" : Shape == CutoutShape.Round
        ? "Ø " + LayoutText.Num(Width, 2) : LayoutText.Num(Width, 2) + " × " + LayoutText.Num(Height, 2);
}

/// <summary>Perçage de porte : lignes triées et source des données.</summary>
public sealed record DrillingReport(ValueList<DrillingRow> Rows, string Source)
{
    /// <summary>Appareils de face avant dont la découpe est inconnue (absente, illisible ou centre indéterminé).</summary>
    public int Unknown => Rows.Count(r => r.Status != DrillingStatus.Known);
}

/// <summary>
/// Perçage de porte (F-12 suite) : pour chaque appareil, bornier ou automate posé sur une porte (<see cref="LayoutFace.Front"/>), la découpe est <b>lue sur l'article</b>
/// (caractéristique « Perçage » ou « Découpe » : « 22,5 », « Ø22,5 mm » = ronde ; « 30 x 40 » ou « 30 × 40 mm » = rectangulaire), au centre de l'emprise de
/// l'appareil. Caractéristique absente ou illisible : ligne signalée, aucune valeur par défaut. Fonction pure, rien n'est stocké.
/// // À VALIDER par un électricien/BE avant usage réel : le centre de la découpe est supposé égal au centre de l'emprise de l'appareil
/// </summary>
public static class DoorDrilling
{
    public const string Source = "Caractéristique « Perçage » ou « Découpe » de l'article (catalogue) ; centre = centre d'emprise de l'appareil posé sur la porte";

    /// <summary>Noms de caractéristique reconnus (insensibles à la casse et aux accents).</summary>
    public static readonly IReadOnlyList<string> Keys = new[] { "Perçage", "Découpe" };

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

            DrillingRow Row(CutoutShape? s, double w, double h, DrillingStatus st, string detail) =>
                new(it.Id, it.EnclosureId, it.Sheet, info.Tag.Trim(), article, center, s, w, h, st, detail);

            DrillingRow row = Row(null, 0, 0, DrillingStatus.Missing, entries.Count == 0 ? "aucun article" : "caractéristique « Perçage » ou « Découpe » absente de l'article");
            foreach (var e in entries)
            {
                var a = layout.Articles.Find(e.Reference);
                if (a == null) { row = Row(null, 0, 0, DrillingStatus.Missing, $"{e.Reference} : article inconnu"); continue; }
                if (Characteristic(a, Keys, out var key, s => TryParse(s, out _, out _, out _)) is not { } raw) continue;
                row = TryParse(raw, out var shape, out var w, out var h)
                    ? Row(shape, w, h, DrillingStatus.Known, $"{key} = {raw.Trim()} ({e.Reference})")
                    : Row(null, 0, 0, DrillingStatus.Unreadable, $"{key} illisible : « {raw.Trim()} » ({e.Reference})");
                break;
            }
            if (!size.IsKnown) row = row with { Status = DrillingStatus.UnknownCenter, Shape = null, Width = 0, Height = 0, Detail = "encombrement inconnu : centre de la découpe indéterminé" };
            rows.Add((enc.Location, row));
        }
        var sorted = rows.OrderBy(r => r.Location, StringComparer.OrdinalIgnoreCase).ThenBy(r => r.Row.Door)
            .ThenBy(r => r.Row.Center.Y).ThenBy(r => r.Row.Center.X).ThenBy(r => r.Row.Tag, StringComparer.OrdinalIgnoreCase).ThenBy(r => r.Row.Item.Value)
            .Select(r => r.Row).ToList();
        return new DrillingReport(sorted.ToValueList(), Source);
    }
}
