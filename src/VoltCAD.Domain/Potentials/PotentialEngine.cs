using VoltCAD.Domain.Entities;
using VoltCAD.Domain.Geometry;
using VoltCAD.Domain.Symbols;

namespace VoltCAD.Domain.Potentials;

/// <summary>
/// Moteur de potentiels (ADR-0004, spec phase 3). Deux étages :
/// 1. <b>local</b> par folio (géométrie : fils, broches, liens internes) → composantes mises en cache ;
/// 2. <b>global</b> (renvois de même label, PE) → potentiels, numéros, anomalies.
/// <see cref="Update"/> ne recalcule l'étage local que des folios touchés. Non thread-safe.
/// </summary>
public sealed class PotentialEngine
{
    /// <summary>Attribut du <see cref="SymbolInstance"/> portant le label d'un renvoi.</summary>
    public const string LabelAttribute = "label";
    /// <summary>Nom porté par tout potentiel contenant une broche de symbole de rôle Earth.</summary>
    public const string EarthName = "PE";

    private readonly ISymbolCatalog _catalog;
    private readonly Dictionary<EntityId, FolioState> _folios = new();

    public PotentialEngine(ISymbolCatalog catalog, PotentialOptions? options = null)
    {
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        Options = options ?? new PotentialOptions();
        if (!double.IsFinite(Options.Tolerance) || Options.Tolerance <= 0) throw new ArgumentOutOfRangeException(nameof(options), "tolérance > 0 attendue");
    }

    public PotentialOptions Options { get; }

    /// <summary>Dernier résultat produit.</summary>
    public PotentialResult Result { get; private set; } = PotentialResult.Empty;

    /// <summary>Calcul complet : remplace tout le cache. Les entités autres que <see cref="Wire"/> et <see cref="SymbolInstance"/> sont ignorées.</summary>
    public PotentialResult Compute(IEnumerable<FolioEntity> entities)
    {
        _folios.Clear();
        foreach (var g in entities.GroupBy(e => e.FolioId)) _folios[g.Key] = ComputeFolio(g.Key, g);
        return Result = Assemble();
    }

    /// <summary>
    /// Calcul incrémental : pour chaque folio touché, <paramref name="folioContent"/> donne son contenu <b>complet</b> actuel
    /// (vide = folio supprimé). Les autres folios gardent leur état local en cache ; l'étage global est refait.
    /// </summary>
    public PotentialResult Update(IEnumerable<EntityId> touchedFolios, Func<EntityId, IEnumerable<FolioEntity>> folioContent)
    {
        foreach (var id in touchedFolios.Distinct())
        {
            var content = folioContent(id).ToList();
            if (content.Count == 0) _folios.Remove(id);
            else _folios[id] = ComputeFolio(id, content);
        }
        return Result = Assemble();
    }

    // ---------------- étage local (un folio) ----------------

    private sealed class Comp
    {
        public required EntityId Folio;
        public required NodeRef[] Members;
        public readonly HashSet<string> Names = new(StringComparer.Ordinal);
        public readonly HashSet<string> Labels = new(StringComparer.Ordinal);
        public readonly List<string> LockedNumbers = new();
        public bool HasEarth, HasPin;
    }

    private sealed record FolioState(List<Comp> Comps, ValueList<Point2> Junctions, List<Issue> Issues, List<(EntityId Symbol, string Label, bool IsIn)> OffPages);

    private sealed record PinNode(int Node, SymbolInstance Symbol, SymbolDefinition Def, ConnectionPoint Point, Point2 Pos);

    private enum FeatureKind : byte { Pin, End, Seg }

    private readonly record struct Feature(FeatureKind Kind, int A, int B);

    private FolioState ComputeFolio(EntityId folioId, IEnumerable<FolioEntity> entities)
    {
        double tol = Options.Tolerance;
        var issues = new List<Issue>();
        var wires = new List<Wire>();
        var symbols = new List<SymbolInstance>();
        foreach (var e in entities)
        {
            if (e.FolioId != folioId) throw new ArgumentException($"entité {e.Id} hors du folio {folioId}", nameof(entities));
            switch (e)
            {
                case Wire w when Wire.IsOrthogonal(w.Points) && w.Points.All(Finite):
                    wires.Add(w);
                    break;
                case Wire w:
                    issues.Add(new Issue(IssueKind.InvalidGeometry, folioId, new NodeRef(w.Id), "fil non orthogonal, < 2 points ou coordonnée non finie"));
                    break;
                case SymbolInstance s when Finite(s.Position):
                    symbols.Add(s);
                    break;
                case SymbolInstance s:
                    issues.Add(new Issue(IssueKind.InvalidGeometry, folioId, new NodeRef(s.Id), "position non finie"));
                    break;
            }
        }
        // ordre canonique : tout ce qui suit est indépendant de l'ordre d'entrée
        wires.Sort((a, b) => a.Id.Value.CompareTo(b.Id.Value));
        symbols.Sort((a, b) => a.Id.Value.CompareTo(b.Id.Value));

        var nodes = new List<NodeRef>(wires.Count + (symbols.Count * 2));
        foreach (var w in wires) nodes.Add(new NodeRef(w.Id));
        var pins = new List<PinNode>();
        var links = new List<(int, int)>();
        var offPages = new List<(EntityId, string, bool)>();
        foreach (var s in symbols)
        {
            var def = _catalog.Find(s.SymbolKey);
            if (def == null)
            {
                issues.Add(new Issue(IssueKind.UnknownSymbol, folioId, new NodeRef(s.Id), s.SymbolKey));
                continue;
            }
            if (def.Role is SymbolRole.OffPageIn or SymbolRole.OffPageOut) offPages.Add((s.Id, LabelOf(s), def.Role == SymbolRole.OffPageIn));
            var byId = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var cp in def.ConnectionPoints)
            {
                if (string.IsNullOrEmpty(cp.Id) || byId.ContainsKey(cp.Id) || !Finite(cp.Position)) continue;
                byId[cp.Id] = nodes.Count;
                pins.Add(new PinNode(nodes.Count, s, def, cp, s.Transform.Apply(cp.Position)));
                nodes.Add(new NodeRef(s.Id, cp.Id));
            }
            foreach (var link in def.InternalLinks)
            {
                int first = -1;
                foreach (var p in link.Pins)
                {
                    if (!byId.TryGetValue(p, out var n)) continue;
                    if (first < 0) first = n; else links.Add((first, n));
                }
            }
        }

        var uf = new UnionFind(nodes.Count);
        foreach (var (a, b) in links) uf.Union(a, b);

        var grid = new Grid(wires.SelectMany(w => w.Points).Concat(pins.Select(p => p.Pos)), tol);
        for (int i = 0; i < pins.Count; i++) grid.AddPoint(pins[i].Pos, new Feature(FeatureKind.Pin, i, 0));
        for (int w = 0; w < wires.Count; w++)
        {
            var pts = wires[w].Points;
            grid.AddPoint(pts[0], new Feature(FeatureKind.End, w, 0));
            grid.AddPoint(pts[^1], new Feature(FeatureKind.End, w, 1));
            for (int k = 1; k < pts.Count; k++) grid.AddBox(pts[k - 1], pts[k], new Feature(FeatureKind.Seg, w, k));
        }

        var connected = new bool[pins.Count];
        var junctions = new List<Point2>();
        var junctionGrid = new Grid(grid);

        // extrémités de fil : sur broche, sur extrémité ou intérieur d'un autre fil
        for (int w = 0; w < wires.Count; w++)
        {
            var wpts = wires[w].Points;
            for (int end = 0; end < 2; end++)
            {
                var p = end == 0 ? wpts[0] : wpts[^1];
                int ends = 0;
                bool tee = false;
                foreach (var f in grid.At(p))
                {
                    switch (f.Kind)
                    {
                        case FeatureKind.Pin when pins[f.A].Pos.Near(p, tol):
                            uf.Union(w, pins[f.A].Node);
                            connected[f.A] = true;
                            break;
                        case FeatureKind.End when EndOf(wires[f.A], f.B).Near(p, tol):
                            ends++;
                            break;
                        case FeatureKind.Seg when f.A != w:
                            var o = wires[f.A].Points;
                            if (!OnSegment(p, o[f.B - 1], o[f.B], tol)) break;
                            uf.Union(w, f.A);
                            if (!o[0].Near(p, tol) && !o[^1].Near(p, tol)) tee = true;
                            break;
                    }
                }
                if ((tee || ends >= 3) && !junctionGrid.At(p).Any(f => junctions[f.A].Near(p, tol)))
                {
                    junctionGrid.AddPoint(p, new Feature(FeatureKind.Pin, junctions.Count, 0));
                    junctions.Add(p);
                }
            }
        }

        // broches coïncidentes de symboles différents
        for (int i = 0; i < pins.Count; i++)
        {
            foreach (var f in grid.At(pins[i].Pos))
            {
                if (f.Kind != FeatureKind.Pin || f.A <= i || pins[f.A].Symbol.Id == pins[i].Symbol.Id || !pins[f.A].Pos.Near(pins[i].Pos, tol)) continue;
                uf.Union(pins[i].Node, pins[f.A].Node);
                connected[i] = connected[f.A] = true;
            }
        }
        for (int i = 0; i < pins.Count; i++)
            if (!connected[i]) issues.Add(new Issue(IssueKind.UnconnectedPin, folioId, nodes[pins[i].Node], pins[i].Point.Label));

        // composantes locales
        var pinOfNode = new int[nodes.Count];
        Array.Fill(pinOfNode, -1);
        for (int i = 0; i < pins.Count; i++) pinOfNode[pins[i].Node] = i;
        var groups = new Dictionary<int, List<int>>();
        for (int n = 0; n < nodes.Count; n++)
        {
            int r = uf.Find(n);
            if (!groups.TryGetValue(r, out var g)) groups[r] = g = new List<int>();
            g.Add(n);
        }
        var comps = new List<Comp>(groups.Count);
        foreach (var g in groups.Values)
        {
            var members = g.Select(n => nodes[n]).ToArray();
            Array.Sort(members);
            var c = new Comp { Folio = folioId, Members = members };
            foreach (var n in g)
            {
                if (n < wires.Count)
                {
                    var w = wires[n];
                    if (w.NumberLocked && !string.IsNullOrWhiteSpace(w.Number)) c.LockedNumbers.Add(w.Number.Trim());
                    continue;
                }
                var pin = pins[pinOfNode[n]];
                c.HasPin = true;
                switch (pin.Def.Role)
                {
                    case SymbolRole.Earth:
                        c.HasEarth = true;
                        c.Names.Add(EarthName);
                        break;
                    case SymbolRole.Source:
                        c.Names.Add(string.IsNullOrWhiteSpace(pin.Point.Label) ? pin.Point.Id : pin.Point.Label.Trim());
                        break;
                    case SymbolRole.OffPageIn or SymbolRole.OffPageOut:
                        var label = LabelOf(pin.Symbol);
                        if (label.Length == 0) break;
                        c.Labels.Add(label);
                        c.Names.Add(label);
                        break;
                }
            }
            comps.Add(c);
        }
        junctions.Sort((a, b) => a.X != b.X ? a.X.CompareTo(b.X) : a.Y.CompareTo(b.Y));
        return new FolioState(comps, junctions.ToValueList(), issues, offPages);
    }

    // ---------------- étage global ----------------

    private PotentialResult Assemble()
    {
        var comps = new List<Comp>();
        var issues = new List<Issue>();
        var junctions = new Dictionary<EntityId, ValueList<Point2>>();
        var offPages = new List<(EntityId Folio, EntityId Symbol, string Label, bool IsIn)>();
        foreach (var (id, st) in _folios.OrderBy(kv => kv.Key.Value))
        {
            comps.AddRange(st.Comps);
            issues.AddRange(st.Issues);
            if (st.Junctions.Count > 0) junctions[id] = st.Junctions;
            offPages.AddRange(st.OffPages.Select(o => (id, o.Symbol, o.Label, o.IsIn)));
        }

        var uf = new UnionFind(comps.Count);
        var firstByLabel = new Dictionary<string, int>(StringComparer.Ordinal);
        int earth = -1;
        for (int i = 0; i < comps.Count; i++)
        {
            foreach (var label in comps[i].Labels)
            {
                if (firstByLabel.TryGetValue(label, out var j)) uf.Union(i, j);
                else firstByLabel[label] = i;
            }
            if (Options.MergeEarth && comps[i].HasEarth)
            {
                if (earth < 0) earth = i; else uf.Union(i, earth);
            }
        }
        var groups = new Dictionary<int, List<Comp>>();
        for (int i = 0; i < comps.Count; i++)
        {
            int r = uf.Find(i);
            if (!groups.TryGetValue(r, out var g)) groups[r] = g = new List<Comp>();
            g.Add(comps[i]);
        }

        var potentials = new List<Potential>(groups.Count);
        var byNode = new Dictionary<NodeRef, Potential>();
        var numberOwners = new Dictionary<string, List<(Potential P, EntityId Folio)>>(StringComparer.Ordinal);
        foreach (var g in groups.Values)
        {
            NodeRef[] members;
            if (g.Count == 1) members = g[0].Members; // déjà trié (cas courant : pas de renvoi ni de PE)
            else
            {
                members = g.SelectMany(c => c.Members).ToArray();
                Array.Sort(members);
            }
            var names = SortedDistinct(g.SelectMany(c => c.Names));
            var numbers = SortedDistinct(g.SelectMany(c => c.LockedNumbers));
            var id = members[0];
            var folio = g.First(c => c.Members[0] == id).Folio;
            var pot = new Potential(id, members.ToValueList(), names.ToValueList(), numbers.Length == 1 ? numbers[0] : null);
            potentials.Add(pot);
            foreach (var m in members) byNode[m] = pot;

            if (names.Length >= 2) issues.Add(new Issue(IssueKind.ShortCircuit, folio, id, string.Join(" / ", names)));
            if (numbers.Length >= 2) issues.Add(new Issue(IssueKind.WireNumberConflict, folio, id, string.Join(" / ", numbers)));
            foreach (var n in numbers)
            {
                if (!numberOwners.TryGetValue(n, out var list)) numberOwners[n] = list = new();
                list.Add((pot, folio));
            }
            if (!g.Any(c => c.HasPin))
                foreach (var c in g)
                    foreach (var m in c.Members)
                        issues.Add(new Issue(IssueKind.FloatingWire, c.Folio, m, ""));
        }
        foreach (var (n, owners) in numberOwners)
            if (owners.Count >= 2)
                foreach (var (p, f) in owners) issues.Add(new Issue(IssueKind.WireNumberDuplicate, f, p.Id, n));

        var sides = offPages.Where(o => o.Label.Length > 0).GroupBy(o => o.Label, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => (In: g.Any(o => o.IsIn), Out: g.Any(o => !o.IsIn)), StringComparer.Ordinal);
        foreach (var o in offPages)
        {
            if (o.Label.Length == 0) issues.Add(new Issue(IssueKind.OffPageUnmatched, o.Folio, new NodeRef(o.Symbol), "renvoi sans label"));
            else if (sides[o.Label] is not (true, true)) issues.Add(new Issue(IssueKind.OffPageUnmatched, o.Folio, new NodeRef(o.Symbol), o.Label));
        }

        potentials.Sort((a, b) => a.Id.CompareTo(b.Id));
        issues.Sort((a, b) =>
        {
            int c = a.Kind.CompareTo(b.Kind);
            if (c == 0) c = a.Subject.CompareTo(b.Subject);
            return c != 0 ? c : string.CompareOrdinal(a.Detail, b.Detail);
        });
        return new PotentialResult(potentials, byNode, junctions, issues);
    }

    // ---------------- utilitaires ----------------

    private static string[] SortedDistinct(IEnumerable<string> xs)
    {
        var a = xs.Distinct(StringComparer.Ordinal).ToArray();
        if (a.Length > 1) Array.Sort(a, StringComparer.Ordinal);
        return a;
    }

    private static string LabelOf(SymbolInstance s) => s.Attributes.TryGetValue(LabelAttribute, out var l) ? l.Trim() : "";

    private static bool Finite(Point2 p) => double.IsFinite(p.X) && double.IsFinite(p.Y);

    private static Point2 EndOf(Wire w, int end) => end == 0 ? w.Points[0] : w.Points[^1];

    /// <summary>Point sur un segment orthogonal, à tolérance de Tchebychev (cohérent avec <see cref="Point2.Near"/>).</summary>
    private static bool OnSegment(Point2 p, Point2 a, Point2 b, double tol) =>
        p.X >= Math.Min(a.X, b.X) - tol && p.X <= Math.Max(a.X, b.X) + tol &&
        p.Y >= Math.Min(a.Y, b.Y) - tol && p.Y <= Math.Max(a.Y, b.Y) + tol;

    private sealed class UnionFind
    {
        private readonly int[] _p;

        public UnionFind(int n)
        {
            _p = new int[n];
            for (int i = 0; i < n; i++) _p[i] = i;
        }

        public int Find(int x)
        {
            while (_p[x] != x) x = _p[x] = _p[_p[x]];
            return x;
        }

        public void Union(int a, int b)
        {
            a = Find(a);
            b = Find(b);
            if (a != b) _p[Math.Max(a, b)] = Math.Min(a, b);
        }
    }

    /// <summary>
    /// Grille uniforme : chaque élément est inscrit dans toutes les cellules de sa boîte gonflée de la tolérance,
    /// une requête ponctuelle ne lit donc qu'une cellule. Cellules en tableau plat + listes chaînées d'entrées (aucune
    /// allocation par cellule) ; taille de cellule adaptée à l'étendue (≤ ~1024 cellules par axe, tableau ≤ ~4 Mo).
    /// </summary>
    private sealed class Grid
    {
        private readonly int[] _head;
        private readonly List<(Feature F, int Next)> _entries = new();
        private readonly double _x0, _y0, _size, _tol;
        private readonly int _nx, _ny;

        public Grid(IEnumerable<Point2> extent, double tol)
        {
            var r = Rect2.Bounding(extent);
            if (r.IsEmpty) r = new Rect2(0, 0, 0, 0);
            _tol = tol;
            _size = Math.Max(Math.Max(10, 4 * tol), Math.Max(r.Width, r.Height) / 1024);
            _x0 = r.X - _size; // une cellule de marge : les boîtes sont gonflées de la tolérance
            _y0 = r.Y - _size;
            _nx = (int)(r.Width / _size) + 3;
            _ny = (int)(r.Height / _size) + 3;
            _head = new int[_nx * _ny];
            Array.Fill(_head, -1);
        }

        /// <summary>Grille vide de même géométrie.</summary>
        public Grid(Grid like)
        {
            (_x0, _y0, _size, _tol, _nx, _ny) = (like._x0, like._y0, like._size, like._tol, like._nx, like._ny);
            _head = new int[_nx * _ny];
            Array.Fill(_head, -1);
        }

        public void AddPoint(Point2 p, Feature f) => AddBox(p, p, f);

        public void AddBox(Point2 a, Point2 b, Feature f)
        {
            int x0 = Cell(Math.Min(a.X, b.X) - _tol, _x0, _nx), x1 = Cell(Math.Max(a.X, b.X) + _tol, _x0, _nx);
            int y0 = Cell(Math.Min(a.Y, b.Y) - _tol, _y0, _ny), y1 = Cell(Math.Max(a.Y, b.Y) + _tol, _y0, _ny);
            for (int x = x0; x <= x1; x++)
            {
                for (int y = y0; y <= y1; y++)
                {
                    int c = (y * _nx) + x;
                    _entries.Add((f, _head[c]));
                    _head[c] = _entries.Count - 1;
                }
            }
        }

        /// <summary>Candidats de la cellule de <paramref name="p"/> (sur-ensemble des éléments à tolérance de p).</summary>
        public IEnumerable<Feature> At(Point2 p)
        {
            for (int i = _head[(Cell(p.Y, _y0, _ny) * _nx) + Cell(p.X, _x0, _nx)]; i >= 0; i = _entries[i].Next)
                yield return _entries[i].F;
        }

        private int Cell(double v, double origin, int n) => Math.Clamp((int)Math.Floor((v - origin) / _size), 0, n - 1);
    }
}
