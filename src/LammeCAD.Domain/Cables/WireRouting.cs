using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Layout;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Terminals;

namespace LammeCAD.Domain.Cables;

/// <summary>Issue du routage d'un fil.</summary>
public enum WireRouteStatus
{
    /// <summary>Routé dans les goulottes.</summary>
    Routed,
    /// <summary>Aucune goulotte sur la plaque/porte : trajet direct orthogonal.</summary>
    NoDuct,
    /// <summary>Goulottes présentes mais non reliées entre les deux extrémités : trajet direct, réseau à compléter.</summary>
    Disconnected,
}

/// <summary>
/// Tracé d'un fil sur une plaque/porte (mm de face) : <see cref="Path"/> de l'extrémité A à l'extrémité B, longueur du tracé (sans réserve),
/// goulottes empruntées dans l'ordre. <see cref="Manual"/> : fil rattaché à la main à des goulottes (seules celles-ci sont parcourues).
/// </summary>
public sealed record WireRoute(
    string From, string To, string WireNumber, string WireKey, EntityId Enclosure, LayoutFace Face, int Sheet,
    ValueList<Point2> Path, double Length, ValueList<EntityId> Ducts, WireRouteStatus Status, bool Manual);

/// <summary>Routage de tous les fils de l'implantation (jamais stocké) ; <see cref="Skipped"/> : fils non routables (extrémité non placée, autre face…).</summary>
public sealed record WireRouteReport(ValueList<WireRoute> Routes, int Skipped)
{
    /// <summary>Tracés d'une plaque/porte.</summary>
    public IEnumerable<WireRoute> On(EntityId enclosure, LayoutFace face, int sheet) =>
        Routes.Where(r => r.Enclosure == enclosure && r.Face == face && r.Sheet == sheet);

    /// <summary>Nombre de fils par goulotte (tracés routés).</summary>
    public IReadOnlyDictionary<EntityId, int> LoadByDuct() =>
        Routes.SelectMany(r => r.Ducts).GroupBy(d => d).ToDictionary(g => g.Key, g => g.Count());
}

/// <summary>
/// Routage des fils dans le réseau de goulottes (<see cref="DuctNetwork"/>) : pour chaque liaison des listes de raccordement dont les deux extrémités
/// sont placées sur la même plaque/porte, plus court chemin centre d'appareil → goulottes → centre d'appareil. Fil rattaché à la main
/// (<see cref="DuctWires"/>) : seules ses goulottes sont parcourues. Sans chemin : trajet direct en L, signalé. Fonction pure.
/// // À VALIDER par un électricien/BE avant usage réel
/// </summary>
public static class WireRouting
{
    public static WireRouteReport Compute(LayoutContext layout, ConnectionReport connections)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(connections);
        var end = WireLengths.EndResolver(layout);
        var index = DuctIndex.Build(layout);

        var routes = new List<WireRoute>();
        int skipped = 0;
        var done = new HashSet<(NodeRef, NodeRef)>();
        foreach (var r in connections.Strips.Concat(connections.Components).SelectMany(l => l.Rows))
        {
            if (r.Source is not { } a || r.Target is not { } b) continue;
            if (!done.Add(a.CompareTo(b) <= 0 ? (a, b) : (b, a))) continue;
            var (ia, _) = end(a);
            var (ib, _) = end(b);
            if (ia == null || ib == null || ia.EnclosureId != ib.EnclosureId || ia.Face != ib.Face || ia.Sheet != ib.Sheet) { skipped++; continue; }
            var wireKey = DuctWires.KeyOf(r.WireNumber, a, b);
            var ca = Center(ia);
            var cb = Center(ib);
            var path = index.Path(ia, ca, cb, wireKey, out bool manual);
            WireRouteStatus status = path != null ? WireRouteStatus.Routed : !index.HasDucts(ia) ? WireRouteStatus.NoDuct : WireRouteStatus.Disconnected;
            if (path == null)
            {
                var corner = new Point2(cb.X, ca.Y);
                var pts = new[] { ca, corner, cb }.Distinct().ToValueList();
                path = new DuctPath(pts, Math.Abs(ca.X - cb.X) + Math.Abs(ca.Y - cb.Y), ValueList<EntityId>.Empty);
            }
            routes.Add(new WireRoute(r.From, r.To, r.WireNumber, wireKey, ia.EnclosureId, ia.Face, ia.Sheet, path.Points, path.Length, path.Ducts, status, manual));
        }
        return new WireRouteReport(routes.ToValueList(), skipped);

        Point2 Center(LayoutItem i) => LayoutSizes.Footprint(i, LayoutSizes.Resolve(i, layout)).Center;
    }
}
