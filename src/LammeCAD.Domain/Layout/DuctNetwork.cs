using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;

namespace LammeCAD.Domain.Layout;

/// <summary>Chemin d'un fil dans les goulottes d'une plaque/porte : tracé orthogonal (mm de face), longueur, goulottes dans l'ordre de parcours.</summary>
public sealed record DuctPath(ValueList<Point2> Points, double Length, ValueList<EntityId> Ducts);

/// <summary>
/// Réseau des goulottes d'une plaque/porte et plus court chemin d'un fil (Dijkstra). Chaque goulotte est réduite à son axe (sens de la plus grande
/// dimension) ; deux goulottes dont les emprises se touchent (à <see cref="JoinTolerance"/> près) sont reliées à leur jonction (té, croix, bout à bout).
/// Un fil sort de son appareil perpendiculairement vers l'axe d'une goulotte proche (la plus proche, ou à moins de <see cref="EntrySlack"/> de plus),
/// suit les axes et ressort de même vers l'autre extrémité. Hypothèses LammeCAD, aucune source normative ; fonction pure et déterministe.
/// // À VALIDER par un électricien/BE avant usage réel
/// </summary>
public static class DuctNetwork
{
    /// <summary>Écart (mm) en deçà duquel deux goulottes sont considérées comme raccordées.</summary>
    public const double JoinTolerance = 2;

    /// <summary>Distance supplémentaire (mm) au-delà de la goulotte la plus proche pour qu'une goulotte reste une entrée possible.</summary>
    public const double EntrySlack = 100;

    private sealed record Duct(int Index, EntityId Id, Rect2 Rect, bool Horizontal)
    {
        public double Lo => Horizontal ? Rect.X : Rect.Y;
        public double Hi => Horizontal ? Rect.Right : Rect.Bottom;
        public double Axis => Horizontal ? Rect.Y + (Rect.Height / 2) : Rect.X + (Rect.Width / 2);
        public double Station(Point2 p) => Math.Clamp(Horizontal ? p.X : p.Y, Lo, Hi);
        public Point2 At(double s) => Horizontal ? new Point2(s, Axis) : new Point2(Axis, s);
    }

    /// <summary>
    /// Plus court chemin de <paramref name="a"/> à <paramref name="b"/> par les goulottes <paramref name="ducts"/> (même plaque/porte).
    /// Nul si aucune goulotte, ou si aucune goulotte proche de <paramref name="a"/> n'est reliée à une goulotte proche de <paramref name="b"/>.
    /// </summary>
    public static DuctPath? Route(IReadOnlyList<(LayoutItem Item, Rect2 Rect)> ducts, Point2 a, Point2 b)
    {
        ArgumentNullException.ThrowIfNull(ducts);
        if (ducts.Count == 0) return null;
        var ds = ducts.OrderBy(d => d.Item.Id.Value).Select((d, i) => new Duct(i, d.Item.Id, d.Rect, d.Rect.Width >= d.Rect.Height)).ToList();

        // nœuds : (goulotte, abscisse sur l'axe)
        var nodes = new List<(int Duct, double S)>();
        var nodeOf = new Dictionary<(int, double), int>();
        var edges = new List<List<(int To, double Cost)>>();
        int Node(int duct, double s)
        {
            var key = (duct, Math.Round(s, 6));
            if (nodeOf.TryGetValue(key, out int n)) return n;
            nodeOf[key] = n = nodes.Count;
            nodes.Add((duct, key.Item2));
            edges.Add(new List<(int, double)>());
            return n;
        }
        void Edge(int u, int v, double cost)
        {
            edges[u].Add((v, cost));
            edges[v].Add((u, cost));
        }

        foreach (var d in ds) { Node(d.Index, d.Lo); Node(d.Index, d.Hi); }
        for (int i = 0; i < ds.Count; i++)
            for (int j = i + 1; j < ds.Count; j++)
            {
                Duct p = ds[i], q = ds[j];
                if (!p.Rect.Inflate(JoinTolerance).Intersects(q.Rect)) continue;
                double sp, sq;
                if (p.Horizontal != q.Horizontal)
                {
                    // té ou croix : jonction à l'intersection des axes, ramenée dans chaque goulotte
                    var h = p.Horizontal ? p : q;
                    var v = p.Horizontal ? q : p;
                    double sh = Math.Clamp(v.Axis, h.Lo, h.Hi), sv = Math.Clamp(h.Axis, v.Lo, v.Hi);
                    (sp, sq) = p.Horizontal ? (sh, sv) : (sv, sh);
                }
                else
                {
                    // parallèles (bout à bout ou côte à côte) : milieu du recouvrement, ou de l'interstice
                    double m = (Math.Max(p.Lo, q.Lo) + Math.Min(p.Hi, q.Hi)) / 2;
                    sp = Math.Clamp(m, p.Lo, p.Hi);
                    sq = Math.Clamp(m, q.Lo, q.Hi);
                }
                Edge(Node(p.Index, sp), Node(q.Index, sq), Manhattan(p.At(sp), q.At(sq)));
            }

        // entrées et sorties : goulottes proches de chaque extrémité
        int source = -1, target = -2;
        var entries = Entries(ds, a).Select(e => (Node: Node(e.Duct.Index, e.S), e.Cost)).ToList();
        var exits = Entries(ds, b).Select(e => (Node: Node(e.Duct.Index, e.S), e.Cost)).ToList();

        // tronçons le long de chaque axe, entre stations consécutives
        foreach (var g in nodes.Select((n, id) => (n.Duct, n.S, Id: id)).GroupBy(n => n.Duct))
        {
            var sorted = g.OrderBy(n => n.S).ToList();
            for (int k = 1; k < sorted.Count; k++) Edge(sorted[k - 1].Id, sorted[k].Id, sorted[k].S - sorted[k - 1].S);
        }

        // Dijkstra depuis toutes les entrées (coût initial = trajet appareil → axe)
        int count = nodes.Count;
        var dist = Enumerable.Repeat(double.PositiveInfinity, count).ToArray();
        var prev = Enumerable.Repeat(source, count).ToArray();
        var queue = new PriorityQueue<int, double>();
        foreach (var (node, cost) in entries)
            if (cost < dist[node]) { dist[node] = cost; prev[node] = source; queue.Enqueue(node, cost); }
        while (queue.TryDequeue(out int u, out double du))
        {
            if (du > dist[u]) continue;
            foreach (var (v, c) in edges[u])
                if (du + c < dist[v] - 1e-9) { dist[v] = du + c; prev[v] = u; queue.Enqueue(v, dist[v]); }
        }
        int best = target;
        double total = double.PositiveInfinity;
        foreach (var (node, cost) in exits.OrderBy(e => e.Node))
            if (dist[node] + cost < total - 1e-9) { total = dist[node] + cost; best = node; }
        if (best == target) return null;

        var chain = new List<int>();
        for (int u = best; u != source; u = prev[u]) chain.Add(u);
        chain.Reverse();

        var pts = new List<Point2> { a };
        var order = new List<EntityId>();
        foreach (int u in chain)
        {
            var d = ds[nodes[u].Duct];
            var p = d.At(nodes[u].S);
            if (pts.Count == 1) pts.Add(d.Horizontal ? new Point2(p.X, a.Y) : new Point2(a.X, p.Y));
            pts.Add(p);
            if (order.Count == 0 || order[^1] != d.Id) order.Add(d.Id);
        }
        var last = ds[nodes[best].Duct];
        var lp = last.At(nodes[best].S);
        pts.Add(last.Horizontal ? new Point2(lp.X, b.Y) : new Point2(b.X, lp.Y));
        pts.Add(b);

        // points confondus et points alignés retirés : tracé minimal
        var clean = new List<Point2>();
        foreach (var p in pts)
        {
            if (clean.Count > 0 && Manhattan(clean[^1], p) < 1e-9) continue;
            if (clean.Count >= 2 && Collinear(clean[^2], clean[^1], p)) clean[^1] = p;
            else clean.Add(p);
        }
        double length = 0;
        for (int k = 1; k < clean.Count; k++) length += Manhattan(clean[k - 1], clean[k]);
        return new DuctPath(clean.ToValueList(), length, order.ToValueList());
    }

    private static IEnumerable<(Duct Duct, double S, double Cost)> Entries(List<Duct> ds, Point2 p)
    {
        var all = ds.Select(d => (Duct: d, S: d.Station(p))).Select(x => (x.Duct, x.S, Cost: Manhattan(p, x.Duct.At(x.S)))).ToList();
        double min = all.Min(x => x.Cost);
        return all.Where(x => x.Cost <= min + EntrySlack);
    }

    private static bool Collinear(Point2 a, Point2 b, Point2 c) =>
        (Math.Abs(a.X - b.X) < 1e-9 && Math.Abs(b.X - c.X) < 1e-9 && (b.Y - a.Y) * (c.Y - b.Y) >= 0)
        || (Math.Abs(a.Y - b.Y) < 1e-9 && Math.Abs(b.Y - c.Y) < 1e-9 && (b.X - a.X) * (c.X - b.X) >= 0);

    private static double Manhattan(Point2 p, Point2 q) => Math.Abs(p.X - q.X) + Math.Abs(p.Y - q.Y);
}
