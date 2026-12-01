using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Symbols;

namespace LammeCAD.Domain.Terminals;

/// <summary>
/// Graphe d'adjacence fil/broche à l'intérieur des potentiels coupés (ADR-0006 § 7, revue P5 B1). Le moteur de potentiels
/// décide <b>qui</b> est au même potentiel ; ce graphe dit <b>par quel fil</b> : arêtes fil–broche (extrémité de fil sur la
/// broche), fil–fil (extrémité sur un autre fil, hors point de broche où les deux fils s'arrêtent : ils se rejoignent alors
/// par la broche) et broche–broche (broches coïncidentes). Mêmes règles géométriques et même tolérance que le moteur.
/// Les renvois (<see cref="SymbolRole.OffPageIn"/>/<see cref="SymbolRole.OffPageOut"/>) sont traversés (même label, même
/// potentiel) ; toute autre broche arrête le parcours (c'est une cible).
/// </summary>
internal sealed class WireGraph
{
    private readonly Dictionary<NodeRef, NodeRef[]> _adj = new();
    private readonly Dictionary<(EntityId Wire, int End), NodeRef[]> _ends = new();
    private readonly Dictionary<NodeRef, NodeRef[]> _hub = new();
    private readonly HashSet<NodeRef> _pass = new();

    private WireGraph() { }

    public static WireGraph Build(IReadOnlyDictionary<EntityId, Entity> all, ISymbolCatalog catalog, PotentialResult split, double tol)
    {
        var g = new WireGraph();
        var adj = new Dictionary<NodeRef, HashSet<NodeRef>>();
        var ends = new Dictionary<(EntityId, int), HashSet<NodeRef>>();
        var pins = new Dictionary<EntityId, List<(NodeRef N, Point2 P)>>();
        var wires = new Dictionary<EntityId, List<Wire>>();
        var offPages = new Dictionary<(NodeRef Potential, string Label), List<NodeRef>>();

        foreach (var e in all.Values)
        {
            if (e is Wire w && split.ByNode.ContainsKey(new NodeRef(w.Id))) Bucket(wires, w.FolioId).Add(w);
            if (e is not SymbolInstance s || catalog.Find(s.SymbolKey) is not { } def) continue;
            bool offPage = def.Role is SymbolRole.OffPageIn or SymbolRole.OffPageOut;
            var label = s.Attributes.TryGetValue(PotentialEngine.LabelAttribute, out var l) ? l.Trim() : "";
            foreach (var cp in def.ConnectionPoints)
            {
                if (string.IsNullOrEmpty(cp.Id)) continue;
                var n = new NodeRef(s.Id, cp.Id);
                if (!split.ByNode.TryGetValue(n, out var pot) || adj.ContainsKey(n)) continue;
                adj[n] = new HashSet<NodeRef>();
                Bucket(pins, s.FolioId).Add((n, s.Transform.Apply(cp.Position)));
                if (offPage) g._pass.Add(n);
                if (offPage && label.Length > 0) Bucket(offPages, (pot.Id, label)).Add(n);
            }
        }
        foreach (var list in wires.Values) foreach (var w in list) adj[new NodeRef(w.Id)] = new HashSet<NodeRef>();

        void Link(NodeRef a, NodeRef b)
        {
            adj[a].Add(b);
            adj[b].Add(a);
        }

        double cell = Math.Max(10, 4 * tol);
        long C(double v) => (long)Math.Floor(v / cell);
        foreach (var folio in pins.Keys.Union(wires.Keys))
        {
            var fp = pins.GetValueOrDefault(folio) ?? new();
            var fw = wires.GetValueOrDefault(folio) ?? new();
            var pinCells = new Dictionary<(long, long), List<int>>();
            for (int i = 0; i < fp.Count; i++) Bucket(pinCells, (C(fp[i].P.X), C(fp[i].P.Y))).Add(i);
            // segments quasi orthogonaux : rangée = cellule en travers (X d'un vertical, Y d'un horizontal) ; inscrits dans chaque
            // cellule le long de l'axe couverte (gonflée de tol), ou, au-delà de LongSpan cellules, dans la liste « longs » de la rangée
            // ponytail: liste « longs » balayée linéairement : O(longs fils d'une même rangée) par requête ; hiérarchiser comme le moteur si cela compte
            const long LongSpan = 64;
            var cells = new Dictionary<(bool Vertical, long Across, long Along), List<(int W, int Seg)>>();
            var longs = new Dictionary<(bool Vertical, long Across), List<(int W, int Seg)>>();
            for (int w = 0; w < fw.Count; w++)
            {
                var pts = fw[w].Points;
                for (int k = 1; k < pts.Count; k++)
                {
                    bool vertical = Math.Abs(pts[k].Y - pts[k - 1].Y) >= Math.Abs(pts[k].X - pts[k - 1].X);
                    var (a, b) = vertical ? (pts[k - 1].Y, pts[k].Y) : (pts[k - 1].X, pts[k].X);
                    long across = C(vertical ? pts[k - 1].X : pts[k - 1].Y), lo = C(Math.Min(a, b) - tol), hi = C(Math.Max(a, b) + tol);
                    if (hi - lo > LongSpan) Bucket(longs, (vertical, across)).Add((w, k));
                    else for (long u = lo; u <= hi; u++) Bucket(cells, (vertical, across, u)).Add((w, k));
                }
            }

            IEnumerable<(int W, int Seg)> SegmentsAt(Point2 p)
            {
                foreach (var vertical in new[] { false, true })
                    for (long d = -1; d <= 1; d++)
                    {
                        long across = C(vertical ? p.X : p.Y) + d;
                        if (cells.TryGetValue((vertical, across, C(vertical ? p.Y : p.X)), out var l)) foreach (var x in l) yield return x;
                        if (longs.TryGetValue((vertical, across), out var ll)) foreach (var x in ll) yield return x;
                    }
            }

            List<int> PinsAt(Point2 p)
            {
                var found = new List<int>();
                for (long dx = -1; dx <= 1; dx++)
                    for (long dy = -1; dy <= 1; dy++)
                        if (pinCells.TryGetValue((C(p.X) + dx, C(p.Y) + dy), out var l))
                            found.AddRange(l.Where(i => fp[i].P.Near(p, tol)));
                return found;
            }

            for (int w = 0; w < fw.Count; w++)
            {
                var wn = new NodeRef(fw[w].Id);
                var pts = fw[w].Points;
                for (int end = 0; end < 2; end++)
                {
                    var p = end == 0 ? pts[0] : pts[^1];
                    var here = ends[(fw[w].Id, end)] = new HashSet<NodeRef>();
                    var at = PinsAt(p);
                    foreach (var i in at)
                    {
                        Link(wn, fp[i].N);
                        here.Add(fp[i].N);
                    }
                    foreach (var (o, k) in SegmentsAt(p))
                    {
                        if (o == w || !OnSegment(p, fw[o].Points[k - 1], fw[o].Points[k], tol)) continue;
                        // deux fils qui s'arrêtent sur la même broche se rejoignent par la broche, pas directement
                        if (at.Count > 0 && (fw[o].Points[0].Near(p, tol) || fw[o].Points[^1].Near(p, tol))) continue;
                        var on = new NodeRef(fw[o].Id);
                        Link(wn, on);
                        here.Add(on);
                    }
                }
            }
            for (int i = 0; i < fp.Count; i++)
                foreach (var j in PinsAt(fp[i].P))
                    if (fp[j].N.Entity != fp[i].N.Entity) Link(fp[i].N, fp[j].N);
        }

        foreach (var (n, set) in adj) g._adj[n] = Sorted(set);
        foreach (var (k, set) in ends) g._ends[k] = Sorted(set);
        foreach (var group in offPages.Values)
            foreach (var n in group) g._hub[n] = Sorted(group.Where(m => m != n));
        return g;
    }

    /// <summary>
    /// Broches atteintes depuis <paramref name="start"/> en suivant fils et broches coïncidentes, arrêt à chaque broche
    /// (renvois traversés), avec les fils du chemin (arbre de parcours en largeur, voisins triés : déterministe).
    /// </summary>
    public List<(NodeRef Target, List<EntityId> Wires)> Reach(NodeRef start)
    {
        var parent = new Dictionary<NodeRef, NodeRef> { [start] = start };
        var targets = new List<NodeRef>();
        Walk(Neighbours(start), start, parent, targets);
        return targets.Select(t =>
        {
            var path = new List<EntityId>();
            for (var n = t; n != start; n = parent[n])
                if (n.IsWire) path.Add(n.Entity);
            path.Reverse(); // ordre : de la broche de départ vers la cible
            return (t, path);
        }).ToList();
    }

    /// <summary>Broches au bout <paramref name="end"/> (0 = premier point) du fil, sans repasser par le fil.</summary>
    public List<NodeRef> EndPins(EntityId wire, int end)
    {
        var self = new NodeRef(wire);
        var parent = new Dictionary<NodeRef, NodeRef> { [self] = self };
        var targets = new List<NodeRef>();
        Walk(_ends.GetValueOrDefault((wire, end)) ?? Array.Empty<NodeRef>(), self, parent, targets);
        return targets;
    }

    private void Walk(IEnumerable<NodeRef> seeds, NodeRef root, Dictionary<NodeRef, NodeRef> parent, List<NodeRef> targets)
    {
        var queue = new Queue<NodeRef>();
        foreach (var s in seeds)
            if (parent.TryAdd(s, root)) queue.Enqueue(s);
        while (queue.Count > 0)
        {
            var n = queue.Dequeue();
            if (!n.IsWire && !_pass.Contains(n)) { targets.Add(n); continue; }
            foreach (var m in Neighbours(n))
                if (parent.TryAdd(m, n)) queue.Enqueue(m);
        }
    }

    private IEnumerable<NodeRef> Neighbours(NodeRef n)
    {
        var a = _adj.GetValueOrDefault(n) ?? Array.Empty<NodeRef>();
        return _hub.TryGetValue(n, out var h) ? a.Concat(h) : a;
    }

    private static NodeRef[] Sorted(IEnumerable<NodeRef> xs)
    {
        var a = xs.ToArray();
        Array.Sort(a);
        return a;
    }

    private static List<TV> Bucket<TK, TV>(Dictionary<TK, List<TV>> d, TK k) where TK : notnull
    {
        if (!d.TryGetValue(k, out var l)) d[k] = l = new List<TV>();
        return l;
    }

    // Copie de PotentialEngine.OnSegment (même tolérance, même règle) : le graphe doit voir exactement les contacts du moteur.
    private static bool OnSegment(Point2 p, Point2 a, Point2 b, double tol) =>
        Math.Abs(b.Y - a.Y) >= Math.Abs(b.X - a.X)
            ? OnAxis(p.Y, a.Y, b.Y, p.X, a.X, b.X, tol)
            : OnAxis(p.X, a.X, b.X, p.Y, a.Y, b.Y, tol);

    private static bool OnAxis(double pu, double au, double bu, double pv, double av, double bv, double tol)
    {
        double lo = Math.Min(au, bu), hi = Math.Max(au, bu);
        if (pu < lo - tol || pu > hi + tol) return false;
        double v = av == bv ? av : av + ((Math.Clamp(pu, lo, hi) - au) / (bu - au) * (bv - av));
        return pv >= v - tol && pv <= v + tol;
    }
}
