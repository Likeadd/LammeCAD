using System.Globalization;
using VoltCAD.Domain.Entities;
using VoltCAD.Domain.Layout;
using VoltCAD.Domain.Potentials;
using VoltCAD.Domain.Terminals;

namespace VoltCAD.Domain.Cables;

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

/// <summary>Ligne de l'estimation : <see cref="Length"/> en mm (nulle si non calculable), <see cref="Detail"/> = extrémité en cause.</summary>
public sealed record WireLengthRow(string From, string To, string WireNumber, double? Length, WireLengthReason Reason, string Detail);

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
/// L = distance de Manhattan entre les centres d'emprise + 2 × réserve ; sinon « non calculable » avec le motif. Les goulottes et
/// cheminements réels ne sont pas pris en compte. Fonction pure.
/// // À VALIDER par un électricien/BE avant usage réel
/// </summary>
public static class WireLengths
{
    public const string Source = "Hypothèses VoltCAD, spec P12 § 7 (aucune source normative) : Manhattan entre centres d'emprise + réserve par extrémité";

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
            if (ia.Face != ib.Face || ia.Sheet != ib.Sheet) { rows.Add(new WireLengthRow(r.From, r.To, r.WireNumber, null, WireLengthReason.DifferentFaces, "")); continue; }
            var ca = Center(ia);
            var cb = Center(ib);
            double length = Math.Abs(ca.X - cb.X) + Math.Abs(ca.Y - cb.Y) + (2 * endReserve);
            rows.Add(new WireLengthRow(r.From, r.To, r.WireNumber, length, WireLengthReason.None, ""));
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

        Geometry.Point2 Center(LayoutItem i) => LayoutSizes.Footprint(i, LayoutSizes.Resolve(i, layout)).Center;
    }
}
