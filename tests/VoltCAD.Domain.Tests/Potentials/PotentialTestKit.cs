using System.Text;
using VoltCAD.Domain.Entities;
using VoltCAD.Domain.Geometry;
using VoltCAD.Domain.Potentials;
using VoltCAD.Domain.Symbols;

namespace VoltCAD.Domain.Tests.Potentials;

/// <summary>Catalogue, constructeurs, forme canonique d'un résultat et référence naïve (BFS) pour les tests du moteur.</summary>
internal static class PotentialTestKit
{
    public const string Res = "t.res", Term = "t.term", Bridge = "t.bridge", OpIn = "t.opin", OpOut = "t.opout", Earth = "t.earth", Src = "t.src";

    private static ConnectionPoint Cp(string id, double x, double y, string label = "") => new() { Id = id, Position = new Point2(x, y), Label = label };

    private static SymbolDefinition Def(string key, SymbolRole role, ConnectionPoint[] pins, params string[][] links) => new()
    {
        Key = key,
        Role = role,
        ConnectionPoints = pins.ToValueList(),
        InternalLinks = links.Select(l => new InternalLink { Pins = l.ToValueList() }).ToValueList(),
    };

    public static readonly InMemorySymbolCatalog Catalog = new(new[]
    {
        Def(Res, SymbolRole.Generic, new[] { Cp("1", 0, 0), Cp("2", 0, 10) }),
        Def(Term, SymbolRole.Terminal, new[] { Cp("1", 0, 0), Cp("2", 0, 10) }, new[] { "1", "2" }),
        Def(Bridge, SymbolRole.Jumper, new[] { Cp("a", 0, 0), Cp("b", 10, 0) }, new[] { "a", "b" }),
        Def(OpIn, SymbolRole.OffPageIn, new[] { Cp("1", 0, 0) }),
        Def(OpOut, SymbolRole.OffPageOut, new[] { Cp("1", 0, 0) }),
        Def(Earth, SymbolRole.Earth, new[] { Cp("1", 0, 0) }),
        Def(Src, SymbolRole.Source, new[] { Cp("L", 0, 0, "L1"), Cp("N", 10, 0, "N") }),
    });

    public static readonly string[] Keys = { Res, Term, Bridge, OpIn, OpOut, Earth, Src };

    public static Wire W(EntityId folio, params (double X, double Y)[] pts) =>
        new() { Id = EntityId.New(), FolioId = folio, Points = pts.Select(p => new Point2(p.X, p.Y)).ToValueList() };

    public static SymbolInstance S(EntityId folio, string key, double x, double y, string? label = null, Rotation90 rot = Rotation90.R0) => new()
    {
        Id = EntityId.New(),
        FolioId = folio,
        SymbolKey = key,
        Position = new Point2(x, y),
        Rotation = rot,
        Attributes = label == null ? ValueMap.Empty : ValueMap.Empty.With(PotentialEngine.LabelAttribute, label),
    };

    public static PotentialResult Run(IEnumerable<FolioEntity> es, PotentialOptions? o = null) => new PotentialEngine(Catalog, o).Compute(es);

    /// <summary>Forme texte canonique : deux résultats égaux ⇔ textes égaux.</summary>
    public static string Canon(PotentialResult r)
    {
        var sb = new StringBuilder();
        foreach (var p in r.Potentials)
            sb.Append("P ").Append(p.Id).Append(" [").AppendJoin(',', p.Members).Append("] {").AppendJoin(',', p.Names).Append("} #").Append(p.Number).AppendLine();
        foreach (var (f, js) in r.Junctions.OrderBy(kv => kv.Key.Value))
            sb.Append("J ").Append(f).Append(' ').AppendJoin(';', js.Select(j => $"{j.X:R},{j.Y:R}")).AppendLine();
        foreach (var i in r.Issues) sb.Append("I ").Append(i).AppendLine();
        sb.Append("N ").Append(r.ByNode.Count);
        return sb.ToString();
    }

    /// <summary>
    /// Référence naïve : arêtes par test exhaustif de toutes les paires (aucun index spatial), puis parcours en largeur.
    /// Retourne nœud → plus petit nœud de sa composante.
    /// </summary>
    public static Dictionary<NodeRef, NodeRef> NaiveBfs(IReadOnlyList<FolioEntity> es, bool mergeEarth = true)
    {
        const double tol = Point2.Tolerance;
        var wires = es.OfType<Wire>().ToList();
        var pins = new List<(NodeRef Node, EntityId Folio, Point2 Pos, SymbolRole Role, string Label)>();
        var adj = new Dictionary<NodeRef, List<NodeRef>>();
        void Edge(NodeRef a, NodeRef b) { adj[a].Add(b); adj[b].Add(a); }
        foreach (var w in wires) adj[new NodeRef(w.Id)] = new();
        foreach (var s in es.OfType<SymbolInstance>())
        {
            var def = Catalog.Find(s.SymbolKey)!;
            foreach (var cp in def.ConnectionPoints)
            {
                var n = new NodeRef(s.Id, cp.Id);
                adj[n] = new();
                pins.Add((n, s.FolioId, s.Transform.Apply(cp.Position), def.Role, s.Attributes.TryGetValue("label", out var l) ? l.Trim() : ""));
            }
            foreach (var link in def.InternalLinks)
                for (int i = 1; i < link.Pins.Count; i++) Edge(new NodeRef(s.Id, link.Pins[0]), new NodeRef(s.Id, link.Pins[i]));
        }
        static bool OnSeg(Point2 p, Point2 a, Point2 b) =>
            p.X >= Math.Min(a.X, b.X) - tol && p.X <= Math.Max(a.X, b.X) + tol && p.Y >= Math.Min(a.Y, b.Y) - tol && p.Y <= Math.Max(a.Y, b.Y) + tol;
        foreach (var a in wires)
        {
            foreach (var end in new[] { a.Points[0], a.Points[^1] })
            {
                foreach (var p in pins) if (p.Folio == a.FolioId && p.Pos.Near(end)) Edge(new NodeRef(a.Id), p.Node);
                foreach (var b in wires)
                {
                    if (b.Id == a.Id || b.FolioId != a.FolioId) continue;
                    for (int k = 1; k < b.Points.Count; k++)
                        if (OnSeg(end, b.Points[k - 1], b.Points[k])) Edge(new NodeRef(a.Id), new NodeRef(b.Id));
                }
            }
        }
        for (int i = 0; i < pins.Count; i++)
        {
            for (int j = i + 1; j < pins.Count; j++)
            {
                var (p, q) = (pins[i], pins[j]);
                if (p.Folio == q.Folio && p.Node.Entity != q.Node.Entity && p.Pos.Near(q.Pos)) Edge(p.Node, q.Node);
                bool off(SymbolRole r) => r is SymbolRole.OffPageIn or SymbolRole.OffPageOut;
                if (off(p.Role) && off(q.Role) && p.Label.Length > 0 && p.Label == q.Label) Edge(p.Node, q.Node);
                if (mergeEarth && p.Role == SymbolRole.Earth && q.Role == SymbolRole.Earth) Edge(p.Node, q.Node);
            }
        }
        var result = new Dictionary<NodeRef, NodeRef>();
        foreach (var start in adj.Keys)
        {
            if (result.ContainsKey(start)) continue;
            var comp = new List<NodeRef> { start };
            var seen = new HashSet<NodeRef> { start };
            var queue = new Queue<NodeRef>(comp);
            while (queue.Count > 0)
                foreach (var n in adj[queue.Dequeue()])
                    if (seen.Add(n)) { comp.Add(n); queue.Enqueue(n); }
            var min = comp.Min();
            foreach (var n in comp) result[n] = min;
        }
        return result;
    }

    /// <summary>Schéma aléatoire déterministe sur grille de 5 mm : beaucoup de coïncidences, T, croisements.</summary>
    public static List<FolioEntity> RandomScenario(Random r)
    {
        EntityId Id() { var b = new byte[16]; r.NextBytes(b); return new EntityId(new Guid(b)); }
        var es = new List<FolioEntity>();
        int folios = r.Next(1, 4);
        for (int f = 0; f < folios; f++)
        {
            var folio = Id();
            int ns = r.Next(0, 7), nw = r.Next(0, 9);
            for (int i = 0; i < ns; i++)
            {
                var key = Keys[r.Next(Keys.Length)];
                es.Add(new SymbolInstance
                {
                    Id = Id(), FolioId = folio, SymbolKey = key,
                    Position = new Point2(r.Next(0, 7) * 5, r.Next(0, 7) * 5),
                    Rotation = (Rotation90)(r.Next(4) * 90),
                    Attributes = ValueMap.Empty.With("label", new[] { "A", "B", "" }[r.Next(3)]),
                });
            }
            for (int i = 0; i < nw; i++) es.Add(RandomWire(r, folio, Id()));
        }
        return es;
    }

    public static Wire RandomWire(Random r, EntityId folio, EntityId id)
    {
        var pts = new List<Point2> { new(r.Next(0, 7) * 5, r.Next(0, 7) * 5) };
        int segs = r.Next(1, 4);
        for (int k = 0; k < segs; k++)
        {
            var last = pts[^1];
            double d = r.Next(-3, 4) * 5;
            pts.Add(k % 2 == 0 ? new Point2(last.X + d, last.Y) : new Point2(last.X, last.Y + d));
        }
        return new Wire { Id = id, FolioId = folio, Points = pts.ToValueList(), Number = r.Next(4) == 0 ? "W" + r.Next(3) : null, NumberLocked = r.Next(2) == 0 };
    }
}
