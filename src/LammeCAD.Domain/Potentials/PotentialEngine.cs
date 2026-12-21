using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Symbols;

namespace LammeCAD.Domain.Potentials;

/// <summary>
/// Moteur de potentiels (ADR-0004, spec phase 3). Deux étages :
/// 1. <b>local</b> par folio (géométrie : fils, broches, liens internes) → composantes mises en cache ;
/// 2. <b>global</b> (renvois de même label, PE) → potentiels, numéros, anomalies.
/// <see cref="Update"/> ne recalcule l'étage local que des folios touchés. <see cref="Compute"/> et <see cref="Update"/>
/// sont atomiques (cache et <see cref="Result"/> inchangés en cas d'exception). Non thread-safe.
/// </summary>
public sealed class PotentialEngine
{
    /// <summary>Attribut du <see cref="SymbolInstance"/> portant le label d'un renvoi.</summary>
    public const string LabelAttribute = "label";
    /// <summary>Nom porté par tout potentiel contenant une broche de symbole de rôle Earth.</summary>
    public const string EarthName = "PE";
    /// <summary>Borne des coordonnées monde acceptées (mm) ; au-delà, ou non finie : <see cref="IssueKind.InvalidGeometry"/>.</summary>
    public const double MaxCoordinate = 1e9;

    private const string InvalidCoordinate = "coordonnée non finie ou hors de ±1e9 mm";

    private readonly ISymbolCatalog _catalog;
    private Dictionary<EntityId, FolioState> _folios = new();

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
        var next = new Dictionary<EntityId, FolioState>();
        using (ReuseScratch()) foreach (var g in entities.GroupBy(e => e.FolioId)) next[g.Key] = ComputeFolio(g.Key, g);
        return Commit(next);
    }

    /// <summary>Active la réutilisation des index de travail pour la durée d'un calcul, puis les lâche (rien n'est retenu par le moteur).</summary>
    private ScratchScope ReuseScratch()
    {
        _reuseScratch = true;
        return new ScratchScope(this);
    }

    private readonly struct ScratchScope(PotentialEngine engine) : IDisposable
    {
        public void Dispose()
        {
            engine._reuseScratch = false;
            engine._scratchIndex = engine._scratchJunctions = null;
        }
    }

    /// <summary>
    /// Calcul incrémental : pour chaque folio touché, <paramref name="folioContent"/> donne son contenu <b>complet</b> actuel
    /// (vide = folio supprimé). Les autres folios gardent leur état local en cache ; l'étage global est refait.
    /// </summary>
    public PotentialResult Update(IEnumerable<EntityId> touchedFolios, Func<EntityId, IEnumerable<FolioEntity>> folioContent)
    {
        var next = new Dictionary<EntityId, FolioState>(_folios);
        using (ReuseScratch())
            foreach (var id in touchedFolios.Distinct())
            {
                var content = folioContent(id).ToList();
                if (content.Count == 0) next.Remove(id);
                else next[id] = ComputeFolio(id, content);
            }
        return Commit(next);
    }

    /// <summary>Le cache n'est remplacé qu'une fois le résultat complet obtenu.</summary>
    private PotentialResult Commit(Dictionary<EntityId, FolioState> next)
    {
        var result = Assemble(next);
        _folios = next;
        _singles = _pendingSingles;
        return Result = result;
    }

    /// <summary>Résultat global d'une composante seule dans son groupe : ne dépend que de la composante (instance immuable une fois calculée).</summary>
    private sealed record SoloResult(Potential Pot, Issue[] Issues, string[] Numbers);

    // étage global : composantes seules du dernier résultat (identité de référence), pour ne refaire que les folios touchés
    private Dictionary<Comp, SoloResult> _singles = new(ReferenceEqualityComparer.Instance);
    private Dictionary<Comp, SoloResult> _pendingSingles = new(ReferenceEqualityComparer.Instance);

    // ---------------- étage local (un folio) ----------------

    private sealed class Comp
    {
        public required EntityId Folio;
        public required NodeRef[] Members;
        /// <summary>Noms forts : broches de source, PE.</summary>
        public readonly HashSet<string> Names = new(StringComparer.Ordinal);
        /// <summary>Labels de renvoi (alias ou adresse, pas un nom de potentiel).</summary>
        public readonly HashSet<string> Labels = new(StringComparer.Ordinal);
        public readonly List<string> LockedNumbers = new();
        public bool HasEarth, HasPin;
    }

    private sealed record FolioState(List<Comp> Comps, ValueList<Point2> Junctions, List<Issue> Issues, List<(EntityId Symbol, string Label, bool IsIn)> OffPages);

    private sealed record PinNode(int Node, SymbolInstance Symbol, SymbolDefinition Def, ConnectionPoint Point, Point2 Pos);

    private enum FeatureKind : byte { Pin, End, Seg }

    private readonly record struct Feature(FeatureKind Kind, int A, int B);

    // Index de travail réutilisés d'un folio à l'autre PENDANT un calcul (Compute/Update), puis lâchés : même contenu qu'un index neuf
    // (vidé à chaque folio), sans les déchets LOH de plusieurs dizaines de Mio par grand folio ; rien n'est retenu entre deux calculs.
    private SpatialHash? _scratchIndex, _scratchJunctions;
    private bool _reuseScratch;

    private SpatialHash Scratch(ref SpatialHash? slot, double tol)
    {
        if (!_reuseScratch) return new SpatialHash(tol);
        slot ??= new SpatialHash(tol);
        slot.Clear();
        return slot;
    }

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
                case Wire w when WireDefect(w.Points, tol) is { } defect:
                    issues.Add(new Issue(IssueKind.InvalidGeometry, folioId, new NodeRef(w.Id), defect));
                    break;
                case Wire w:
                    wires.Add(w);
                    break;
                case SymbolInstance s when !Valid(s.Position):
                    issues.Add(new Issue(IssueKind.InvalidGeometry, folioId, new NodeRef(s.Id), InvalidCoordinate));
                    break;
                case SymbolInstance s:
                    symbols.Add(s);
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
            var symbolPins = new List<(ConnectionPoint Cp, Point2 Pos)>();
            var byId = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var cp in def.ConnectionPoints)
            {
                if (string.IsNullOrEmpty(cp.Id) || byId.ContainsKey(cp.Id) || !Finite(cp.Position)) continue;
                byId[cp.Id] = nodes.Count + symbolPins.Count;
                symbolPins.Add((cp, s.Transform.Apply(cp.Position)));
            }
            if (!symbolPins.TrueForAll(p => Valid(p.Pos)))
            {
                issues.Add(new Issue(IssueKind.InvalidGeometry, folioId, new NodeRef(s.Id), InvalidCoordinate + " (broche)"));
                continue;
            }
            if (def.Role is SymbolRole.OffPageIn or SymbolRole.OffPageOut) offPages.Add((s.Id, LabelOf(s), def.Role == SymbolRole.OffPageIn));
            foreach (var (cp, pos) in symbolPins)
            {
                pins.Add(new PinNode(nodes.Count, s, def, cp, pos));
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

        var index = Scratch(ref _scratchIndex, tol);
        long cellCount = 0;
        foreach (var p in pins) cellCount += index.CellsOf(p.Pos, p.Pos);
        foreach (var w in wires)
        {
            var pts = w.Points;
            cellCount += index.CellsOf(pts[0], pts[0]) + index.CellsOf(pts[^1], pts[^1]);
            for (int k = 1; k < pts.Count; k++) cellCount += index.CellsOf(pts[k - 1], pts[k]);
        }
        index.Reserve(cellCount);
        for (int i = 0; i < pins.Count; i++) index.AddPoint(pins[i].Pos, new Feature(FeatureKind.Pin, i, 0));
        for (int w = 0; w < wires.Count; w++)
        {
            var pts = wires[w].Points;
            index.AddPoint(pts[0], new Feature(FeatureKind.End, w, 0));
            index.AddPoint(pts[^1], new Feature(FeatureKind.End, w, 1));
            for (int k = 1; k < pts.Count; k++) index.AddBox(pts[k - 1], pts[k], new Feature(FeatureKind.Seg, w, k));
        }

        var connected = new bool[pins.Count];
        var junctions = new List<Point2>();
        var junctionIndex = Scratch(ref _scratchJunctions, tol);

        // extrémités de fil : sur broche, sur extrémité ou intérieur d'un autre fil
        for (int w = 0; w < wires.Count; w++)
        {
            var wpts = wires[w].Points;
            for (int end = 0; end < 2; end++)
            {
                var p = end == 0 ? wpts[0] : wpts[^1];
                int ends = 0;
                bool tee = false;
                foreach (var f in index.At(p))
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
                if ((tee || ends >= 3) && !junctionIndex.At(p).Any(f => junctions[f.A].Near(p, tol)))
                {
                    junctionIndex.AddPoint(p, new Feature(FeatureKind.Pin, junctions.Count, 0));
                    junctions.Add(p);
                }
            }
        }

        // broches coïncidentes de symboles différents
        // ponytail: O(k²) pour k broches empilées au même point (copier-coller sans déplacement) ; trier par cellule si cela devient courant
        for (int i = 0; i < pins.Count; i++)
        {
            foreach (var f in index.At(pins[i].Pos))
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
                        if (label.Length > 0) c.Labels.Add(label);
                        break;
                }
            }
            comps.Add(c);
        }
        junctions.Sort((a, b) => a.X != b.X ? a.X.CompareTo(b.X) : a.Y.CompareTo(b.Y));
        return new FolioState(comps, junctions.ToValueList(), issues, offPages);
    }

    // ---------------- étage global ----------------

    private PotentialResult Assemble(Dictionary<EntityId, FolioState> folios)
    {
        var comps = new List<Comp>();
        var issues = new List<Issue>();
        var junctions = new Dictionary<EntityId, ValueList<Point2>>();
        var offPages = new List<(EntityId Folio, EntityId Symbol, string Label, bool IsIn)>();
        foreach (var (id, st) in folios.OrderBy(kv => kv.Key.Value))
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
        var byNode = new Dictionary<NodeRef, Potential>(comps.Sum(c => c.Members.Length));
        var numberOwners = new Dictionary<string, List<(Potential P, EntityId Folio)>>(StringComparer.Ordinal);
        var singles = new Dictionary<Comp, SoloResult>(ReferenceEqualityComparer.Instance);
        foreach (var g in groups.Values)
        {
            // composante seule (cas courant) : résultat local repris du calcul précédent si la composante est la même instance (folio non touché)
            if (g.Count == 1 && _singles.TryGetValue(g[0], out var cached))
            {
                singles[g[0]] = cached;
                potentials.Add(cached.Pot);
                foreach (var m in cached.Pot.Members)
                    if (!byNode.TryAdd(m, cached.Pot)) throw new ArgumentException($"identifiant d'entité en double : {m}", "entities");
                issues.AddRange(cached.Issues);
                foreach (var n in cached.Numbers)
                {
                    if (!numberOwners.TryGetValue(n, out var list)) numberOwners[n] = list = new();
                    list.Add((cached.Pot, g[0].Folio));
                }
                continue;
            }
            int issuesBefore = issues.Count;
            NodeRef[] members;
            if (g.Count == 1) members = g[0].Members; // déjà trié (cas courant : pas de renvoi ni de PE)
            else
            {
                members = g.SelectMany(c => c.Members).ToArray();
                Array.Sort(members);
            }
            var strong = SortedDistinct(g.SelectMany(c => c.Names));
            var labels = SortedDistinct(g.SelectMany(c => c.Labels));
            var names = SortedDistinct(strong.Concat(labels));
            var numbers = SortedDistinct(g.SelectMany(c => c.LockedNumbers));
            var id = members[0];
            var folio = g.First(c => c.Members[0] == id).Folio;
            var pot = new Potential(id, members.ToValueList(), names.ToValueList(), numbers.Length == 1 ? numbers[0] : null);
            potentials.Add(pot);
            foreach (var m in members)
                if (!byNode.TryAdd(m, pot)) throw new ArgumentException($"identifiant d'entité en double : {m}", "entities");

            // court-circuit (ADR-0004 § 8) : ≥ 2 noms forts distincts, ou ≥ 2 labels de renvoi distincts ; un label seul face à un nom fort n'en est pas un
            if (strong.Length >= 2 || labels.Length >= 2) issues.Add(new Issue(IssueKind.ShortCircuit, folio, id, string.Join(" / ", names)));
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
            if (g.Count == 1) singles[g[0]] = new SoloResult(pot, issues.GetRange(issuesBefore, issues.Count - issuesBefore).ToArray(), numbers);
        }
        _pendingSingles = singles;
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

    /// <summary>Coordonnées finies et |v| ≤ <see cref="MaxCoordinate"/> (NaN : faux).</summary>
    private static bool Valid(Point2 p) => Math.Abs(p.X) <= MaxCoordinate && Math.Abs(p.Y) <= MaxCoordinate;

    /// <summary>
    /// Défaut d'un fil, ou null. Orthogonal : chaque segment a |dx| ou |dy| &lt; max(Tolerance, <see cref="Point2.Tolerance"/>)
    /// (tout fil accepté par <see cref="Wire.IsOrthogonal"/> l'est aussi). Longueur nulle : tous les points à tolérance du premier.
    /// </summary>
    private static string? WireDefect(ValueList<Point2> pts, double tol)
    {
        if (pts.Count < 2) return "fil de moins de 2 points";
        if (!pts.All(Valid)) return InvalidCoordinate;
        double ortho = Math.Max(tol, Point2.Tolerance);
        for (int i = 1; i < pts.Count; i++)
            if (!(Math.Abs(pts[i].X - pts[i - 1].X) < ortho || Math.Abs(pts[i].Y - pts[i - 1].Y) < ortho)) return "fil non orthogonal";
        var first = pts[0];
        return pts.All(p => p.Near(first, tol)) ? "fil de longueur nulle" : null;
    }

    private static Point2 EndOf(Wire w, int end) => end == 0 ? w.Points[0] : w.Points[^1];

    /// <summary>
    /// Point à tolérance d'un segment quasi orthogonal : dans la plage du segment le long de son axe principal (± tol), et à
    /// ± tol en travers du segment interpolé au point le plus proche de cette plage. Identique au test par boîte (Tchebychev
    /// exact) pour un segment orthogonal ; pour un segment légèrement incliné, jamais plus permissif que la tolérance.
    /// </summary>
    private static bool OnSegment(Point2 p, Point2 a, Point2 b, double tol) =>
        Math.Abs(b.Y - a.Y) >= Math.Abs(b.X - a.X)
            ? OnAxis(p.Y, a.Y, b.Y, p.X, a.X, b.X, tol)
            : OnAxis(p.X, a.X, b.X, p.Y, a.Y, b.Y, tol);

    /// <summary>u : coordonnée le long du segment (axe principal), v : en travers.</summary>
    private static bool OnAxis(double pu, double au, double bu, double pv, double av, double bv, double tol)
    {
        double lo = Math.Min(au, bu), hi = Math.Max(au, bu);
        if (pu < lo - tol || pu > hi + tol) return false;
        // av ≠ bv ⇒ au ≠ bu (axe principal : |bu - au| ≥ |bv - av|)
        double v = av == bv ? av : av + ((Math.Clamp(pu, lo, hi) - au) / (bu - au) * (bv - av));
        return pv >= v - tol && pv <= v + tol;
    }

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
    /// Hachage spatial clairsemé à taille de cellule <b>fixe</b> <c>max(10 mm, 4·tol)</c> (de l'ordre d'un pas de broche) :
    /// le coût ne dépend que du nombre d'éléments, jamais de l'étendue du dessin (ADR-0004 § 3). Chaque élément est inscrit
    /// dans toutes les cellules de sa boîte gonflée de la tolérance, dans <b>une seule</b> couche ; une requête ponctuelle lit
    /// une cellule par couche occupée, donc rend chaque élément au plus une fois.
    /// Couche 0 : cellules carrées (points, segments couvrant ≤ <see cref="SpatialCells.MaxAlong"/> cellules). Segment plus long (fil
    /// quasi orthogonal, donc fin) : couche orientée de niveau k, cellule fine en travers et de côté size·16^k le long de son
    /// axe, k minimal tel que le segment couvre ≤ MaxAlong cellules → ≤ 2·MaxAlong inscriptions par segment quelle que soit
    /// sa longueur (≤ 7 niveaux pour ±1e9 mm). Têtes de liste en dictionnaire, entrées en liste chaînée plate.
    /// </summary>
    private sealed class SpatialHash
    {
        private readonly Dictionary<SpatialCells.Key, int> _head = new();
        private readonly List<(Feature F, int Next)> _entries = new();
        private readonly double _size, _tol;
        private long _layers; // bit (2·niveau + vertical) : couches occupées

        public SpatialHash(double tol)
        {
            _tol = tol;
            _size = SpatialCells.SizeOf(tol);
        }

        /// <summary>Vide l'index en gardant sa capacité : un index réutilisé d'un folio à l'autre ne laisse pas de déchets LOH par folio.</summary>
        public void Clear()
        {
            _head.Clear();
            _entries.Clear();
            _layers = 0;
        }

        /// <summary>Capacité pour <paramref name="cells"/> inscriptions : aucune réallocation (ni déchets) pendant le remplissage.</summary>
        public void Reserve(long cells)
        {
            int n = (int)Math.Min(cells, int.MaxValue / 4);
            _head.EnsureCapacity(n);
            _entries.EnsureCapacity(n);
        }

        /// <summary>Nombre d'inscriptions que <see cref="AddBox"/> ferait pour cette boîte (même découpage).</summary>
        public long CellsOf(Point2 a, Point2 b) => SpatialCells.Locate(a, b, _size, _tol).Count;

        public void AddPoint(Point2 p, Feature f) => AddBox(p, p, f);

        public void AddBox(Point2 a, Point2 b, Feature f)
        {
            var s = SpatialCells.Locate(a, b, _size, _tol);
            _layers |= 1L << s.Layer;
            for (long v = s.V0; v <= s.V1; v++)
            {
                for (long u = s.U0; u <= s.U1; u++)
                {
                    var k = new SpatialCells.Key(s.Layer, v, u);
                    _entries.Add((f, _head.TryGetValue(k, out var h) ? h : -1));
                    _head[k] = _entries.Count - 1;
                }
            }
        }

        /// <summary>Candidats pour <paramref name="p"/> : sur-ensemble des éléments à tolérance de p, chacun une seule fois.</summary>
        public IEnumerable<Feature> At(Point2 p)
        {
            for (int layer = 0; layer < 64; layer++)
            {
                if ((_layers & (1L << layer)) == 0) continue;
                if (!_head.TryGetValue(SpatialCells.KeyAt(layer, p, _size), out var i)) continue;
                for (; i >= 0; i = _entries[i].Next) yield return _entries[i].F;
            }
        }
    }
}

/// <summary>
/// Géométrie des cellules du hachage spatial du moteur (voir <c>PotentialEngine.SpatialHash</c>), partagée avec les contrôles
/// d'admission (<see cref="Exchange.Neutral.ExchangePlanner"/>) pour qu'ils mesurent exactement l'index et le travail du moteur.
/// </summary>
internal static class SpatialCells
{
    public const int MaxAlong = 32;
    public const int LevelShift = 4; // facteur 16 entre niveaux (puissance de 2 : calcul exact)

    internal readonly record struct Key(int Layer, long Across, long Along);

    /// <summary>Cellules couvertes : couche, plage en travers [V0, V1] et le long [U0, U1].</summary>
    internal readonly record struct Span(int Layer, long V0, long V1, long U0, long U1)
    {
        public long Count => (V1 - V0 + 1) * (U1 - U0 + 1);
    }

    public static double SizeOf(double tol) => Math.Max(10, 4 * tol);

    public static Span Locate(Point2 a, Point2 b, double size, double tol)
    {
        double x0 = Math.Min(a.X, b.X) - tol, x1 = Math.Max(a.X, b.X) + tol;
        double y0 = Math.Min(a.Y, b.Y) - tol, y1 = Math.Max(a.Y, b.Y) + tol;
        bool vertical = y1 - y0 > x1 - x0;
        var (u0, u1, v0, v1) = vertical ? (y0, y1, x0, x1) : (x0, x1, y0, y1);
        int level = 0;
        double along = size;
        while (Cell(u1, along) - Cell(u0, along) >= MaxAlong)
        {
            level++;
            along = Math.ScaleB(along, LevelShift);
        }
        if (level == 0) (vertical, u0, u1, v0, v1) = (false, x0, x1, y0, y1); // couche 0 isotrope : clé (ligne Y, colonne X)
        return new Span((2 * level) + (vertical ? 1 : 0), Cell(v0, size), Cell(v1, size), Cell(u0, along), Cell(u1, along));
    }

    /// <summary>Cellule lue par une requête ponctuelle dans une couche.</summary>
    public static Key KeyAt(int layer, Point2 p, double size)
    {
        double along = Math.ScaleB(size, LevelShift * (layer / 2));
        return (layer & 1) == 1 ? new Key(layer, Cell(p.X, size), Cell(p.Y, along)) : new Key(layer, Cell(p.Y, size), Cell(p.X, along));
    }

    // coordonnées bornées (±1e9 mm) et size ≥ 10 : quotient loin de long.MaxValue, aucune conversion saturée
    private static long Cell(double v, double size) => (long)Math.Floor(v / size);
}
