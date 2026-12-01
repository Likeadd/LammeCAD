using System.Globalization;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Layout;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Terminals;

namespace LammeCAD.Domain.Cables;

/// <summary>Motif d'une longueur non calculable (<see cref="None"/> : calculée).</summary>
public enum WireLengthReason
{
    None,
    /// <summary>Extrémité (<see cref="WireLengthRow.Detail"/>) sans élément d'implantation.</summary>
    EndNotPlaced,
    /// <summary>Extrémité placée plusieurs fois : centre ambigu.</summary>
    PlacedTwice,
    /// <summary>Encombrement de l'élément inconnu : centre inconnu.</summary>
    UnknownSize,
    /// <summary>Extrémités dans deux armoires différentes.</summary>
    DifferentEnclosures,
    /// <summary>Extrémités sur deux faces différentes (porte / plaque) : cheminement non modélisé.</summary>
    DifferentFaces,
}

/// <summary>
/// Ligne de l'estimation : <see cref="Length"/> en mm (nulle si non calculable), <see cref="Detail"/> = extrémité en cause.
/// <see cref="ViaDucts"/> : nombre de goulottes empruntées (0 = trajet direct) ; au-delà de 0 la valeur est <b>estimée</b> (<see cref="Estimated"/>).
/// </summary>
public sealed record WireLengthRow(string From, string To, string WireNumber, double? Length, WireLengthReason Reason, string Detail, int ViaDucts = 0, bool ViaLink = false, string WireKey = "")
{
    /// <summary>Longueur estimée par un cheminement dans des goulottes ou par un point de liaison entre plaques/portes, non mesurée sur le trajet réel.</summary>
    public bool Estimated => Length != null && (ViaDucts > 0 || ViaLink);
}

/// <summary>Estimation complète (jamais stockée) et la réserve par extrémité utilisée (mm).</summary>
public sealed record WireLengthReport(ValueList<WireLengthRow> Rows, double EndReserve)
{
    public int Computed => Rows.Count(r => r.Length != null);
}

/// <summary>
/// Réglage projet de la réserve par extrémité (<see cref="ProjectInfo.Settings"/>, clé <see cref="Key"/>, mm). Défaut 150 mm proposé par
/// la spec P12 (décision ouverte n° 3), sans source normative.
/// // À VALIDER par un électricien/BE avant usage réel
/// </summary>
public static class WireLengthSettings
{
    public const string Key = "wire.length.reserve";
    public const double DefaultReserve = 150, MaxReserve = 10_000;

    /// <summary>Réserve lue dans les réglages ; absente = <see cref="DefaultReserve"/> ; illisible ou hors [0, <see cref="MaxReserve"/>] → <see cref="FormatException"/>.</summary>
    public static double FromSettings(ValueMap settings)
    {
        if (!settings.TryGetValue(Key, out var raw) || string.IsNullOrWhiteSpace(raw)) return DefaultReserve;
        return TryParse(raw, out var v) ? v : throw new FormatException($"{Key} : valeur invalide « {raw} » (attendu : nombre de 0 à {MaxReserve} mm)");
    }

    /// <summary>Nombre fini dans [0, <see cref="MaxReserve"/>] (virgule ou point décimal).</summary>
    public static bool TryParse(string? raw, out double value)
    {
        value = 0;
        if (raw == null || raw.Length > 32) return false;
        return double.TryParse(raw.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value)
            && double.IsFinite(value) && value >= 0 && value <= MaxReserve;
    }
}

/// <summary>
/// Longueur indicative des fils (spec P12 § 7, <c>wire.length.calc</c>), recalculée à chaque demande comme les potentiels, jamais stockée.
/// Par ligne raccordée des listes de raccordement (borniers puis composants, chaque paire de broches une seule fois) : si les deux
/// extrémités (équipement ou bornier) ont un élément d'implantation d'encombrement connu, dans la même armoire et sur la même face,
/// L = distance de Manhattan entre les centres d'emprise + 2 × réserve ; sinon « non calculable » avec le motif. Si le fil emprunte des
/// goulottes (<see cref="DuctIndex"/> : rattachement manuel, sinon chemin en L), L = trajet extrémité → goulotte(s) → extrémité en distances de
/// Manhattan (jamais inférieur au trajet direct) + 2 × réserve, ligne marquée estimée. Cheminements réels non modélisés. Fonction pure.
/// // À VALIDER par un électricien/BE avant usage réel
/// </summary>
public static class WireLengths
{
    public const string Source = "Hypothèses LammeCAD, spec P12 § 7 (aucune source normative) : Manhattan entre centres d'emprise + réserve par extrémité";

    public static WireLengthReport Estimate(LayoutContext layout, ConnectionReport connections, double endReserve)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(connections);
        if (!double.IsFinite(endReserve) || endReserve < 0 || endReserve > WireLengthSettings.MaxReserve)
            throw new ArgumentOutOfRangeException(nameof(endReserve), endReserve, "réserve hors [0, 10 000] mm");

        var stripOfSymbol = new Dictionary<EntityId, EntityId>();
        foreach (var t in layout.Entities.Values.OfType<Terminal>().OrderBy(t => t.Id.Value))
            foreach (var l in t.Levels)
                if (l?.Symbol is { } link && layout.Entities.ContainsKey(t.StripId)) stripOfSymbol.TryAdd(link.Symbol, t.StripId);
        var placements = new Dictionary<EntityId, List<LayoutItem>>();
        foreach (var i in layout.Items)
            if (layout.Target(i) is { Valid: true, DeviceId: { } key })
            {
                if (!placements.TryGetValue(key, out var l)) placements[key] = l = new List<LayoutItem>();
                l.Add(i);
            }

        var index = DuctIndex.Build(layout);
        var rows = new List<WireLengthRow>();
        var done = new HashSet<(NodeRef, NodeRef)>();
        foreach (var r in connections.Strips.Concat(connections.Components).SelectMany(l => l.Rows))
        {
            if (r.Source is not { } a || r.Target is not { } b) continue;
            if (!done.Add(a.CompareTo(b) <= 0 ? (a, b) : (b, a))) continue;
            var (ia, ra) = End(a);
            var (ib, rb) = End(b);
            if (ra != null) { rows.Add(new WireLengthRow(r.From, r.To, r.WireNumber, null, ra.Value, r.From)); continue; }
            if (rb != null) { rows.Add(new WireLengthRow(r.From, r.To, r.WireNumber, null, rb.Value, r.To)); continue; }
            if (ia!.EnclosureId != ib!.EnclosureId) { rows.Add(new WireLengthRow(r.From, r.To, r.WireNumber, null, WireLengthReason.DifferentEnclosures, "")); continue; }
            var key = DuctWires.KeyOf(r.WireNumber, a, b);
            var ca = Center(ia);
            var cb = Center(ib);
            if (ia.Face != ib.Face || ia.Sheet != ib.Sheet)
            {
                // entre deux plaques/portes : par les points de liaison réglés de l'armoire (charnière, passe-câbles), sinon non calculable
                var enc = (Enclosure)layout.Entities[ia.EnclosureId];
                if (SheetLinks.Get(enc, ia.Face, ia.Sheet) is not { } la || SheetLinks.Get(enc, ib.Face, ib.Sheet) is not { } lb)
                    rows.Add(new WireLengthRow(r.From, r.To, r.WireNumber, null, WireLengthReason.DifferentFaces, "", 0, false, key));
                else
                    rows.Add(new WireLengthRow(r.From, r.To, r.WireNumber, Manhattan(ca, la) + SheetLinks.Gap(enc) + Manhattan(lb, cb) + (2 * endReserve), WireLengthReason.None, "", 0, true, key));
                continue;
            }
            var route = index.Route(ia, ca, cb, key, out _);
            if (route.Count == 0)
            {
                double direct = Math.Abs(ca.X - cb.X) + Math.Abs(ca.Y - cb.Y) + (2 * endReserve);
                rows.Add(new WireLengthRow(r.From, r.To, r.WireNumber, direct, WireLengthReason.None, "", 0, false, key));
                continue;
            }
            // goulottes dans l'ordre de parcours (de A vers B), entrée = point le plus proche de la position courante, sortie = point le plus proche de B
            double length = 2 * endReserve;
            var cur = ca;
            foreach (var d in route.OrderBy(d => Manhattan(ca, Clamp(ca, d.Rect))).ThenBy(d => d.Item.Id.Value))
            {
                var enter = Clamp(cur, d.Rect);
                var exit = Clamp(cb, d.Rect);
                length += Manhattan(cur, enter) + Manhattan(enter, exit);
                cur = exit;
            }
            length += Manhattan(cur, cb);
            rows.Add(new WireLengthRow(r.From, r.To, r.WireNumber, length, WireLengthReason.None, "", route.Count, false, key));
        }
        return new WireLengthReport(rows.ToValueList(), endReserve);

        (LayoutItem? Item, WireLengthReason? Refusal) End(NodeRef n)
        {
            EntityId? key = stripOfSymbol.TryGetValue(n.Entity, out var s) ? s : layout.Report.Devices.DeviceOf(n.Entity)?.Id;
            if (key == null || !placements.TryGetValue(key.Value, out var items)) return (null, WireLengthReason.EndNotPlaced);
            if (items.Count > 1) return (null, WireLengthReason.PlacedTwice);
            if (!LayoutSizes.Resolve(items[0], layout).IsKnown) return (null, WireLengthReason.UnknownSize);
            return (items[0], null);
        }

        static double Manhattan(Geometry.Point2 p, Geometry.Point2 q) => Math.Abs(p.X - q.X) + Math.Abs(p.Y - q.Y);
        static Geometry.Point2 Clamp(Geometry.Point2 p, Geometry.Rect2 r) => new(Math.Clamp(p.X, r.X, r.Right), Math.Clamp(p.Y, r.Y, r.Bottom));
        Geometry.Point2 Center(LayoutItem i) => LayoutSizes.Footprint(i, LayoutSizes.Resolve(i, layout)).Center;
    }
}
