using System.Text;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Symbols;

namespace LammeCAD.Domain.Tests.Potentials;

/// <summary>Catalogue, constructeurs, forme canonique d'un résultat et référence naïve écrite depuis la spec.</summary>
internal static class PotentialTestKit
{
    public const string Res = "t.res", Term = "t.term", Bridge = "t.bridge", OpIn = "t.opin", OpOut = "t.opout", Earth = "t.earth", Src = "t.src", Dup = "t.dup", Mir = "t.mir";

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
        Def(Dup, SymbolRole.Generic, new[] { Cp("1", 0, 0), Cp("1", 5, 0), Cp("2", 0, 0) }), // broche en double (la première gagne), 2 broches confondues
        Def(Mir, SymbolRole.Generic, new[] { Cp("1", 5, 0), Cp("2", 5, 10) }),
    });

    public static readonly string[] Keys = { Res, Term, Bridge, OpIn, OpOut, Earth, Src, Dup, Mir };

    public static Wire W(EntityId folio, params (double X, double Y)[] pts) =>
        new() { Id = EntityId.New(), FolioId = folio, Points = pts.Select(p => new Point2(p.X, p.Y)).ToValueList() };

    public static SymbolInstance S(EntityId folio, string key, double x, double y, string? label = null, Rotation90 rot = Rotation90.R0, bool mirror = false) => new()
    {
        Id = EntityId.New(),
        FolioId = folio,
        SymbolKey = key,
        Position = new Point2(x, y),
        Rotation = rot,
        Mirror = mirror,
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

    /// <summary>Attendu par la référence naïve (comparé au moteur).</summary>
    public sealed record Expected(
        Dictionary<NodeRef, NodeRef> MinOf, SortedSet<NodeRef> Unconnected, SortedSet<NodeRef> Floating, SortedSet<NodeRef> Shorts,
        SortedSet<NodeRef> Invalid, SortedSet<NodeRef> Unknown, Dictionary<EntityId, List<Point2>> Junctions);

    /// <summary>
    /// Référence naïve écrite depuis la spec, sans index spatial : arêtes par test exhaustif de toutes les paires, parcours en
    /// largeur. Point sur segment par boîte (Tchebychev exact pour les segments orthogonaux que produit le générateur).
    /// </summary>
    public static Expected Reference(IReadOnlyList<FolioEntity> es, PotentialOptions o)
    {
        double tol = o.Tolerance;
        bool ok(Point2 p) => Math.Abs(p.X) <= 1e9 && Math.Abs(p.Y) <= 1e9;
        var invalid = new SortedSet<NodeRef>();
        var unknown = new SortedSet<NodeRef>();
        var wires = new List<Wire>();
        foreach (var w in es.OfType<Wire>())
        {
            var pts = w.Points;
            bool valid = pts.Count >= 2 && pts.All(ok) && Wire.IsOrthogonal(pts) && !pts.All(p => p.Near(pts[0], tol));
            if (valid) wires.Add(w); else invalid.Add(new NodeRef(w.Id));
        }
        var pins = new List<(NodeRef N, EntityId F, Point2 P, SymbolRole Role, string Label, string PinName)>();
        var adj = new Dictionary<NodeRef, List<NodeRef>>();
        void E(NodeRef a, NodeRef b) { adj[a].Add(b); adj[b].Add(a); }
        foreach (var w in wires) adj[new NodeRef(w.Id)] = new();
        foreach (var s in es.OfType<SymbolInstance>())
        {
            var def = Catalog.Find(s.SymbolKey);
            if (!ok(s.Position)) { invalid.Add(new NodeRef(s.Id)); continue; }
            if (def == null) { unknown.Add(new NodeRef(s.Id)); continue; }
            var mine = def.ConnectionPoints.GroupBy(cp => cp.Id).Select(g => g.First()).ToList();
            if (!mine.All(cp => ok(s.Transform.Apply(cp.Position)))) { invalid.Add(new NodeRef(s.Id)); continue; }
            foreach (var cp in mine)
            {
                var n = new NodeRef(s.Id, cp.Id);
                adj[n] = new();
                pins.Add((n, s.FolioId, s.Transform.Apply(cp.Position), def.Role, s.Attributes.TryGetValue("label", out var l) ? l.Trim() : "",
                    string.IsNullOrWhiteSpace(cp.Label) ? cp.Id : cp.Label.Trim()));
            }
            foreach (var link in def.InternalLinks)
                for (int i = 1; i < link.Pins.Count; i++) E(new NodeRef(s.Id, link.Pins[0]), new NodeRef(s.Id, link.Pins[i]));
        }
        bool OnSeg(Point2 p, Point2 a, Point2 b) =>
            p.X >= Math.Min(a.X, b.X) - tol && p.X <= Math.Max(a.X, b.X) + tol && p.Y >= Math.Min(a.Y, b.Y) - tol && p.Y <= Math.Max(a.Y, b.Y) + tol;
        var connectedPins = new HashSet<NodeRef>();
        var junctions = new Dictionary<EntityId, List<Point2>>();
        foreach (var a in wires.OrderBy(w => w.Id.Value))
        {
            foreach (var end in new[] { a.Points[0], a.Points[^1] })
            {
                bool tee = false;
                int ends = 0;
                foreach (var p in pins)
                    if (p.F == a.FolioId && p.P.Near(end, tol)) { E(new NodeRef(a.Id), p.N); connectedPins.Add(p.N); }
                foreach (var b in wires)
                {
                    if (b.FolioId != a.FolioId) continue;
                    if (b.Points[0].Near(end, tol)) ends++;
                    if (b.Points[^1].Near(end, tol)) ends++;
                    if (b.Id == a.Id) continue;
                    bool on = false;
                    for (int k = 1; k < b.Points.Count; k++) on |= OnSeg(end, b.Points[k - 1], b.Points[k]);
                    if (!on) continue;
                    E(new NodeRef(a.Id), new NodeRef(b.Id));
                    if (!b.Points[0].Near(end, tol) && !b.Points[^1].Near(end, tol)) tee = true;
                }
                if (!tee && ends < 3) continue;
                if (!junctions.TryGetValue(a.FolioId, out var list)) junctions[a.FolioId] = list = new();
                if (!list.Any(q => q.Near(end, tol))) list.Add(end);
            }
        }
        bool off(SymbolRole r) => r is SymbolRole.OffPageIn or SymbolRole.OffPageOut;
        for (int i = 0; i < pins.Count; i++)
        {
            for (int j = i + 1; j < pins.Count; j++)
            {
                var (p, q) = (pins[i], pins[j]);
                if (p.F == q.F && p.N.Entity != q.N.Entity && p.P.Near(q.P, tol)) { E(p.N, q.N); connectedPins.Add(p.N); connectedPins.Add(q.N); }
                if (off(p.Role) && off(q.Role) && p.Label.Length > 0 && p.Label == q.Label) E(p.N, q.N);
                if (o.MergeEarth && p.Role == SymbolRole.Earth && q.Role == SymbolRole.Earth) E(p.N, q.N);
            }
        }
        var pinInfo = pins.ToDictionary(p => p.N);
        var minOf = new Dictionary<NodeRef, NodeRef>();
        var floating = new SortedSet<NodeRef>();
        var shorts = new SortedSet<NodeRef>();
        foreach (var start in adj.Keys)
        {
            if (minOf.ContainsKey(start)) continue;
            var comp = new List<NodeRef> { start };
            var seen = new HashSet<NodeRef> { start };
            var queue = new Queue<NodeRef>(comp);
            while (queue.Count > 0)
                foreach (var n in adj[queue.Dequeue()])
                    if (seen.Add(n)) { comp.Add(n); queue.Enqueue(n); }
            var min = comp.Min();
            foreach (var n in comp) minOf[n] = min;
            var cpins = comp.Where(n => !n.IsWire).Select(n => pinInfo[n]).ToList();
            if (cpins.Count == 0) floating.UnionWith(comp);
            // règle de court-circuit (spec § Détection) : noms forts d'un côté, labels de renvoi de l'autre
            var strong = cpins.Where(p => p.Role is SymbolRole.Source or SymbolRole.Earth)
                .Select(p => p.Role == SymbolRole.Earth ? "PE" : p.PinName).Distinct().Count();
            var labels = cpins.Where(p => off(p.Role) && p.Label.Length > 0).Select(p => p.Label).Distinct().Count();
            if (strong >= 2 || labels >= 2) shorts.Add(min);
        }
        var unconnected = new SortedSet<NodeRef>(pins.Where(p => !connectedPins.Contains(p.N)).Select(p => p.N));
        return new Expected(minOf, unconnected, floating, shorts, invalid, unknown, junctions);
    }

    /// <summary>Écarts entre le moteur et la référence (vide = conforme).</summary>
    public static List<string> Diff(Expected x, PotentialResult r, IEnumerable<EntityId> folios)
    {
        var errs = new List<string>();
        if (x.MinOf.Count != r.ByNode.Count) errs.Add($"nœuds {x.MinOf.Count} / {r.ByNode.Count}");
        foreach (var (k, v) in x.MinOf)
            if (!r.ByNode.TryGetValue(k, out var p) || p.Id != v) errs.Add($"partition {k}");
        void Same(string what, IEnumerable<NodeRef> expected, IssueKind kind)
        {
            var got = r.Issues.Where(i => i.Kind == kind).Select(i => i.Subject).Order().ToList();
            if (!expected.SequenceEqual(got)) errs.Add($"{what} attendu [{string.Join(",", expected)}] obtenu [{string.Join(",", got)}]");
        }
        Same("broches en l'air", x.Unconnected, IssueKind.UnconnectedPin);
        Same("fils flottants", x.Floating, IssueKind.FloatingWire);
        Same("courts-circuits", x.Shorts, IssueKind.ShortCircuit);
        Same("géométrie invalide", x.Invalid, IssueKind.InvalidGeometry);
        Same("symboles inconnus", x.Unknown, IssueKind.UnknownSymbol);
        foreach (var f in folios.Distinct())
        {
            var a = (x.Junctions.GetValueOrDefault(f) ?? new()).OrderBy(p => p.X).ThenBy(p => p.Y).ToList();
            var b = r.JunctionsOf(f).ToList();
            if (!a.SequenceEqual(b)) errs.Add($"jonctions {f} attendu {string.Join(";", a)} obtenu {string.Join(";", b)}");
        }
        return errs;
    }

    public static EntityId NextId(Random r)
    {
        var b = new byte[16];
        r.NextBytes(b);
        return new EntityId(new Guid(b));
    }

    /// <summary>Options aléatoires : tolérances 0,003 à 2,5 mm, PE fusionné ou non.</summary>
    public static PotentialOptions RandomOptions(Random r) => new(r.Next(2) == 0, new[] { 0.01, 0.01, 0.003, 0.5, 2.5 }[r.Next(5)]);

    /// <summary>
    /// Schéma aléatoire déterministe sur grille de 5 mm, origine décalée (négative, grande, non entière), décalages proches
    /// de la tolérance, symboles tournés et miroirs, broches en double, 1 à 3 folios ; parfois un symbole inconnu, une
    /// géométrie invalide (NaN, hors bornes) ou une entité très éloignée.
    /// </summary>
    public static List<FolioEntity> RandomScenario(Random r)
    {
        var origin = new Point2(new[] { 0, -7.5, 1e3, -1e5, 123456.789, 9.995 }[r.Next(6)], new[] { 0, 2.5, -1e3, 1e5, 0.005 }[r.Next(5)]);
        var es = new List<FolioEntity>();
        int folios = r.Next(1, 4);
        for (int f = 0; f < folios; f++)
        {
            var folio = NextId(r);
            int ns = r.Next(0, 7), nw = r.Next(0, 9);
            for (int i = 0; i < ns; i++)
            {
                es.Add(new SymbolInstance
                {
                    Id = NextId(r), FolioId = folio, SymbolKey = r.Next(40) == 0 ? "inconnu" : Keys[r.Next(Keys.Length)],
                    Position = new Point2(origin.X + (r.Next(0, 7) * 5) + Jitter(r), origin.Y + (r.Next(0, 7) * 5) + Jitter(r)),
                    Rotation = (Rotation90)(r.Next(4) * 90),
                    Mirror = r.Next(2) == 0,
                    Attributes = ValueMap.Empty.With("label", new[] { "A", "B", "", " A " }[r.Next(4)]),
                });
            }
            for (int i = 0; i < nw; i++) es.Add(RandomWire(r, folio, NextId(r), origin));
            switch (r.Next(20))
            {
                case 0: es.Add(new Wire { Id = NextId(r), FolioId = folio, Points = ValueList.Of(new Point2(double.NaN, 0), new Point2(double.NaN, 5)) }); break;
                case 1: es.Add(new Wire { Id = NextId(r), FolioId = folio, Points = ValueList.Of(new Point2(2e9, 0), new Point2(2e9, 5)) }); break;
                case 2: es.Add(new Wire { Id = NextId(r), FolioId = folio, Points = ValueList.Of(new Point2(1e7, 1e7), new Point2(1e7, 1e7 + 10)) }); break;
                case 3: es.Add(new Wire { Id = NextId(r), FolioId = folio, Points = ValueList.Of(new Point2(-1e9, origin.Y), new Point2(1e9, origin.Y)) }); break;
            }
        }
        return es;
    }

    private static readonly double[] Jitters = { 0.005, -0.005, 0.01, -0.01, 0.0100001, 0.015, -0.015, 0.0099999 };

    private static double Jitter(Random r) => r.Next(3) == 0 ? Jitters[r.Next(Jitters.Length)] : 0;

    public static Wire RandomWire(Random r, EntityId folio, EntityId id, Point2 origin = default)
    {
        var pts = new List<Point2> { new(origin.X + (r.Next(0, 7) * 5) + Jitter(r), origin.Y + (r.Next(0, 7) * 5) + Jitter(r)) };
        int segs = r.Next(1, 4);
        for (int k = 0; k < segs; k++)
        {
            var last = pts[^1];
            double d = (r.Next(-3, 4) * 5) + Jitter(r);
            pts.Add(k % 2 == 0 ? new Point2(last.X + d, last.Y) : new Point2(last.X, last.Y + d));
        }
        return new Wire { Id = id, FolioId = folio, Points = pts.ToValueList(), Number = r.Next(4) == 0 ? "W" + r.Next(3) : null, NumberLocked = r.Next(2) == 0 };
    }
}
