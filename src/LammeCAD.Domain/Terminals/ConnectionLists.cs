using System.Globalization;
using LammeCAD.Domain.Cables;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Symbols;
using LammeCAD.Domain.Tagging;

namespace LammeCAD.Domain.Terminals;

/// <summary>
/// Ligne de liste de raccordement. Bornier : <see cref="Item"/> = borne, <see cref="Level"/> = niveau, <see cref="Side"/> « A »/« B »
/// (« » : niveau sans raccordement). Câble : âme, indice d'âme. Composant : symbole, 0. <see cref="Section"/> en mm², 0 = inconnue.
/// <see cref="Source"/>/<see cref="Target"/> : broches reliées (lignes de bornier et de composant raccordées ; nulles pour les âmes et les niveaux libres).
/// </summary>
public sealed record ConnectionRow(
    EntityId Item, int Level, string Side, string From, string To, string WireNumber, string Potential,
    string Cable, string Core, string Color, double Section, NodeRef? Source = null, NodeRef? Target = null);

public sealed record ConnectionList(EntityId Owner, string Title, ValueList<ConnectionRow> Rows);

/// <summary>Listes de raccordement from-to (instantané immuable).</summary>
public sealed class ConnectionReport
{
    internal ConnectionReport(List<ConnectionList> strips, List<ConnectionList> cables, List<ConnectionList> components, List<TerminalIssue> issues)
    {
        Strips = strips.AsReadOnly();
        Cables = cables.AsReadOnly();
        Components = components.AsReadOnly();
        Issues = issues.AsReadOnly();
    }

    /// <summary>Par bornier (repère ordinal, Id), lignes dans l'ordre des bornes puis niveaux, côté, cible.</summary>
    public IReadOnlyList<ConnectionList> Strips { get; }
    /// <summary>Par câble (repère, Id), une ligne par âme (indice, Id).</summary>
    public IReadOnlyList<ConnectionList> Cables { get; }
    /// <summary>Par équipement (ordre de <see cref="DeviceModel.Devices"/>), une ligne par (broche, cible).</summary>
    public IReadOnlyList<ConnectionList> Components { get; }
    public IReadOnlyList<TerminalIssue> Issues { get; }

    public ConnectionList? ForStrip(EntityId strip) => Strips.FirstOrDefault(l => l.Owner == strip);
    public ConnectionList? ForCable(EntityId cable) => Cables.FirstOrDefault(l => l.Owner == cable);
}

/// <summary>
/// Listes de raccordement (spec phase 5). Les côtés de bornes sont obtenus par des potentiels « coupés » : liaisons internes
/// retirées pour les symboles représentant un niveau de borne (ADR-0006 § 7).
/// </summary>
public static class ConnectionLists
{
    private const string SplitPrefix = "\u0001split:";

    /// <summary><paramref name="options"/> : options du moteur ayant produit <paramref name="potentials"/> (les potentiels coupés sont recalculés avec les mêmes).</summary>
    public static ConnectionReport Build(IEnumerable<Entity> entities, ISymbolCatalog catalog, PotentialResult potentials, PotentialOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(potentials);
        var all = Snapshot.Index(entities);
        var issues = new List<TerminalIssue>();
        var strips = TerminalNumbering.Strips(all);

        // 1. niveaux de bornes → groupes de broches
        var levelGroup = new Dictionary<(EntityId, int), LinkTarget>();
        var pinOwner = new Dictionary<NodeRef, (TerminalStrip S, Terminal T, int Level)>();
        foreach (var (strip, terms) in strips.OrderBy(s => s.Strip.Id.Value))
            foreach (var t in terms)
                for (int lv = 1; lv <= t.Levels.Count; lv++)
                {
                    if (t.Levels[lv - 1]?.Symbol is not { } link) continue;
                    var d = TerminalNumbering.Designation(strip, t, lv);
                    var target = Links.Resolve(link, all, catalog, out var err);
                    if (target == null) { issues.Add(new(TerminalIssueKind.MissingSymbol, t.Id, $"{d} : {err}")); continue; }
                    if (target.Definition.Role is not (SymbolRole.Terminal or SymbolRole.Connector))
                        issues.Add(new(TerminalIssueKind.WrongSymbolRole, t.Id, $"{d} : {target.Definition.Role}"));
                    var nodes = target.Pins.Select(p => new NodeRef(target.Symbol.Id, p)).ToList();
                    if (nodes.Any(pinOwner.ContainsKey)) { issues.Add(new(TerminalIssueKind.SymbolLinkedTwice, t.Id, $"{d} : {target.Symbol.Id}")); continue; }
                    foreach (var n in nodes) pinOwner[n] = (strip, t, lv);
                    levelGroup[(t.Id, lv)] = target;
                }

        // 2. potentiels coupés
        var splitSymbols = pinOwner.Keys.Select(n => n.Entity).ToHashSet();
        var folioEntities = all.Values.OfType<FolioEntity>()
            .Select(e => e is SymbolInstance s && splitSymbols.Contains(s.Id) ? s with { SymbolKey = SplitPrefix + s.SymbolKey } : e);
        var engine = new PotentialEngine(new SplitCatalog(catalog), options);
        var split = engine.Compute(folioEntities);
        var graph = WireGraph.Build(all, catalog, split, engine.Options.Tolerance);

        var ctx = new Ctx(all, catalog, potentials, graph, pinOwner, DeviceModel.Build(all.Values, catalog));

        // 3. borniers
        var stripLists = new List<ConnectionList>();
        foreach (var (strip, terms) in strips)
        {
            var rows = new List<ConnectionRow>();
            foreach (var t in terms)
                for (int lv = 1; lv <= t.Levels.Count; lv++)
                {
                    var d = TerminalNumbering.Designation(strip, t, lv);
                    bool any = false;
                    if (levelGroup.TryGetValue((t.Id, lv), out var g))
                        for (int i = 0; i < g.Pins.Count; i++)
                        {
                            var node = new NodeRef(g.Symbol.Id, g.Pins[i]);
                            foreach (var (target, path) in ctx.Targets(node))
                            {
                                rows.Add(ctx.Row(t.Id, lv, i == 0 ? "A" : "B", d, node, target, path));
                                any = true;
                            }
                        }
                    if (!any) rows.Add(new ConnectionRow(t.Id, lv, "", d, "", "", "", "", "", "", 0));
                    else if (t.Reserved) issues.Add(new(TerminalIssueKind.ReservedTerminalWired, t.Id, d));
                }
            stripLists.Add(new ConnectionList(strip.Id, strip.Tag, rows.ToValueList()));

            foreach (var (label, ms) in TerminalNumbering.Bridges(terms))
            {
                // seuls comptent les niveaux raccordés (potentiel contenant autre chose que le symbole de la borne)
                var pots = new HashSet<NodeRef>();
                foreach (var m in ms)
                    if (levelGroup.TryGetValue((m.T.Id, m.Level), out var bg) && potentials.OfPin(bg.Symbol.Id, bg.Pins[0]) is { } p
                        && p.Members.Any(n => n.Entity != bg.Symbol.Id))
                        pots.Add(p.Id);
                if (pots.Count > 1)
                    issues.Add(new(TerminalIssueKind.BridgeJoinsPotentials, ms.Select(m => m.T.Id).MinBy(id => id.Value), $"{strip.Tag} « {label} »"));
            }

            foreach (var (label, ms) in TerminalNumbering.Jumpers(terms))
            {
                var pots = new HashSet<NodeRef>();
                foreach (var m in ms)
                    if (levelGroup.TryGetValue((m.T.Id, m.Level), out var jg) && potentials.OfPin(jg.Symbol.Id, jg.Pins[0]) is { } p
                        && p.Members.Any(n => n.Entity != jg.Symbol.Id))
                        pots.Add(p.Id);
                if (pots.Count > 1)
                    issues.Add(new(TerminalIssueKind.JumperJoinsPotentials, ms.Select(m => m.T.Id).MinBy(id => id.Value), $"{strip.Tag} « {label} »"));
            }
        }

        // 4. câbles
        var cableLists = new List<ConnectionList>();
        var coresByCable = all.Values.OfType<CableCore>().GroupBy(k => k.CableId).ToDictionary(g => g.Key, g => g.OrderBy(k => k.Index).ThenBy(k => k.Id.Value).ToList());
        foreach (var c in all.Values.OfType<Cable>().OrderBy(c => c.Tag, StringComparer.Ordinal).ThenBy(c => c.Id.Value))
        {
            var rows = new List<ConnectionRow>();
            foreach (var k in coresByCable.GetValueOrDefault(c.Id) ?? new List<CableCore>())
            {
                string from = k.From is { } f ? ctx.DesignateLink(f) : "";
                string to = k.To is { } t ? ctx.DesignateLink(t) : "";
                string number = "", pot = "";
                if (k.Wire is { } wid && all.GetValueOrDefault(wid) is Wire w)
                {
                    // extrémités = broches touchées par chacun des deux bouts du fil (pas tout le potentiel)
                    string End(int e) => string.Join(", ", graph.EndPins(wid, e).Select(ctx.Designate).Distinct().Order(StringComparer.Ordinal));
                    var ends = new[] { End(0), End(1) }.OrderBy(x => x.Length == 0).ThenBy(x => x, StringComparer.Ordinal).ToArray();
                    if (k.From == null && k.To == null) (from, to) = (ends[0], ends[1]);
                    else if (k.From == null) from = ends[0] == to ? ends[1] : ends[0];
                    else if (k.To == null) to = ends[0] == from ? ends[1] : ends[0];
                    if (from.Length == 0 || to.Length == 0)
                        issues.Add(new(TerminalIssueKind.CoreEndOpen, k.Id, $"{c.Tag}.{CoreLabel(k)} : extrémité de fil sans raccordement"));
                    number = w.Number?.Trim() is { Length: > 0 } n ? n : potentials.OfWire(wid)?.Number ?? "";
                    pot = Names(potentials.OfWire(wid));
                }
                rows.Add(new ConnectionRow(k.Id, k.Index, "", from, to, number, pot, c.Tag, CoreLabel(k), k.Color, CableCheck.EffectiveSection(c, k)));
            }
            cableLists.Add(new ConnectionList(c.Id, c.Tag, rows.ToValueList()));
        }

        // 5. composants
        var compLists = new List<ConnectionList>();
        foreach (var dev in ctx.Devices.Devices)
        {
            var rows = new List<ConnectionRow>();
            foreach (var m in dev.Members)
            {
                if (m.Definition == null) continue;
                foreach (var pin in m.Definition.ConnectionPoints.Select(p => p.Id).Where(p => !string.IsNullOrEmpty(p)).Distinct(StringComparer.Ordinal))
                {
                    var node = new NodeRef(m.Symbol.Id, pin);
                    if (pinOwner.ContainsKey(node)) continue;
                    foreach (var (target, path) in ctx.Targets(node))
                        rows.Add(ctx.Row(m.Symbol.Id, 0, "", ctx.Designate(node), node, target, path));
                }
            }
            if (rows.Count > 0) compLists.Add(new ConnectionList(dev.Id, dev.Tag.Length > 0 ? dev.Tag : "?", rows.ToValueList()));
        }

        TerminalNumbering.Sort(issues);
        return new ConnectionReport(stripLists, cableLists, compLists, issues);
    }

    internal static string Names(Potential? p) => p == null ? "" : string.Join("/", p.Names);

    internal static string CoreLabel(CableCore k) => k.Marking.Trim().Length > 0 ? k.Marking.Trim() : k.Index.ToString(CultureInfo.InvariantCulture);

    private sealed class Ctx
    {
        private readonly Dictionary<EntityId, Entity> _all;
        private readonly ISymbolCatalog _catalog;
        private readonly PotentialResult _normal;
        private readonly WireGraph _graph;
        private readonly Dictionary<NodeRef, (TerminalStrip S, Terminal T, int Level)> _pinOwner;
        private readonly Dictionary<NodeRef, string> _names = new();
        private readonly Dictionary<EntityId, List<Core>> _coresByWire = new();
        private readonly Dictionary<NodeRef, List<Core>> _coresByPin = new();

        /// <summary>Âme indexée : rang global (repère de câble, Id, indice, Id d'âme) et groupes de broches de ses extrémités explicites.</summary>
        private sealed record Core(int Rank, Cable C, CableCore K, HashSet<NodeRef>? From, HashSet<NodeRef>? To);

        public Ctx(Dictionary<EntityId, Entity> all, ISymbolCatalog catalog, PotentialResult normal, WireGraph graph,
            Dictionary<NodeRef, (TerminalStrip, Terminal, int)> pinOwner, DeviceModel devices)
        {
            _all = all; _catalog = catalog; _normal = normal; _graph = graph; _pinOwner = pinOwner; Devices = devices;
            var cores = all.Values.OfType<CableCore>()
                .Select(k => (C: all.GetValueOrDefault(k.CableId) as Cable, K: k)).Where(x => x.C != null)
                .OrderBy(x => x.C!.Tag, StringComparer.Ordinal).ThenBy(x => x.C!.Id.Value).ThenBy(x => x.K.Index).ThenBy(x => x.K.Id.Value).ToList();
            for (int i = 0; i < cores.Count; i++)
            {
                var (c, k) = cores[i];
                var core = new Core(i, c!, k, Group(k.From), Group(k.To));
                if (k.Wire is { } w) Add(_coresByWire, w, core);
                foreach (var n in (core.From ?? new()).Concat(core.To ?? new()).Distinct()) Add(_coresByPin, n, core);
            }
        }

        public DeviceModel Devices { get; }

        private static void Add<TK>(Dictionary<TK, List<Core>> d, TK key, Core v) where TK : notnull
        {
            if (!d.TryGetValue(key, out var l)) d[key] = l = new();
            l.Add(v);
        }

        /// <summary>Groupe de broches d'une extrémité explicite (lien non résolu : la broche telle quelle).</summary>
        private HashSet<NodeRef>? Group(SymbolLink? l)
        {
            if (l == null) return null;
            var t = Links.Resolve(l, _all, _catalog, out _);
            return t == null ? new() { new NodeRef(l.Symbol, l.Pin ?? "") } : t.Pins.Select(p => new NodeRef(t.Symbol.Id, p)).ToHashSet();
        }

        public string Designate(NodeRef n)
        {
            if (_names.TryGetValue(n, out var cached)) return cached;
            string r;
            if (_pinOwner.TryGetValue(n, out var o)) r = TerminalNumbering.Designation(o.S, o.T, o.Level);
            else if (_all.GetValueOrDefault(n.Entity) is not SymbolInstance s) r = "?";
            else
            {
                var tag = Devices.DeviceOf(s.Id)?.Tag is { Length: > 0 } dt ? dt : s.Tag.Trim() is { Length: > 0 } st ? st : "?";
                if (n.Pin.Length == 0) r = tag;
                else
                {
                    var sdef = _catalog.Find(s.SymbolKey);
                    var label = (sdef == null ? null : LammeCAD.Domain.Symbols.PinLabelOverrides.Apply(sdef, s).Pin(n.Pin))?.Label?.Trim();
                    r = $"{tag}:{(string.IsNullOrEmpty(label) ? n.Pin : label)}";
                }
            }
            return _names[n] = r;
        }

        /// <summary>Désignation d'une extrémité explicite, résolue par groupe de broches (borne désignée même avec <c>Pin</c> vide).</summary>
        public string DesignateLink(SymbolLink l)
        {
            var t = Links.Resolve(l, _all, _catalog, out _);
            if (t == null) return Designate(new NodeRef(l.Symbol, l.Pin ?? ""));
            var first = new NodeRef(t.Symbol.Id, t.Pins[0]);
            bool oneTerminal = _pinOwner.TryGetValue(first, out var o)
                && t.Pins.All(p => _pinOwner.TryGetValue(new NodeRef(t.Symbol.Id, p), out var q) && q.T.Id == o.T.Id && q.Level == o.Level);
            return oneTerminal || t.Pins.Count == 1 ? Designate(first) : Designate(new NodeRef(t.Symbol.Id, ""));
        }

        /// <summary>Cibles par adjacence de fils (ADR-0006 § 7), triées (désignation, NodeRef), avec les fils du chemin.</summary>
        public IEnumerable<(NodeRef Target, List<EntityId> Wires)> Targets(NodeRef pin) =>
            _graph.Reach(pin).OrderBy(x => Designate(x.Target), StringComparer.Ordinal).ThenBy(x => x.Target);

        public ConnectionRow Row(EntityId item, int level, string side, string from, NodeRef node, NodeRef target, List<EntityId> path)
        {
            var normal = _normal.ByNode.GetValueOrDefault(node);
            var number = normal?.Number
                ?? path.Select(w => (_all.GetValueOrDefault(w) as Wire)?.Number?.Trim()).FirstOrDefault(n => !string.IsNullOrEmpty(n)) ?? "";
            // âme : celle du premier fil du chemin (depuis la broche) qui en porte une — le conducteur qui arrive sur la broche —,
            // ou d'extrémités explicites (node, target) ; extrémité explicite absente = quelconque ; à égalité, rang (repère, indice)
            Core? best = null;
            foreach (var w in path)
            {
                foreach (var k in _coresByWire.GetValueOrDefault(w) ?? new())
                    if (best == null || k.Rank < best.Rank) best = k;
                if (best != null) break;
            }
            foreach (var k in _coresByPin.GetValueOrDefault(node) ?? new())
                if ((best == null || k.Rank < best.Rank)
                    && ((k.From?.Contains(node) == true && k.To?.Contains(target) != false) || (k.To?.Contains(node) == true && k.From?.Contains(target) != false)))
                    best = k;
            var to = Designate(target);
            return best == null
                ? new ConnectionRow(item, level, side, from, to, number, Names(normal), "", "", "", 0, node, target)
                : new ConnectionRow(item, level, side, from, to, number, Names(normal), best.C.Tag, CoreLabel(best.K), best.K.Color, CableCheck.EffectiveSection(best.C, best.K), node, target);
        }
    }

    /// <summary>Catalogue dont les clés préfixées rendent la définition sans liaisons internes.</summary>
    private sealed class SplitCatalog : ISymbolCatalog
    {
        private readonly ISymbolCatalog _inner;
        private readonly Dictionary<string, SymbolDefinition?> _cache = new(StringComparer.Ordinal);

        public SplitCatalog(ISymbolCatalog inner) => _inner = inner;

        public IEnumerable<SymbolDefinition> All => _inner.All;

        public SymbolDefinition? Find(string key)
        {
            if (!key.StartsWith(SplitPrefix, StringComparison.Ordinal)) return _inner.Find(key);
            if (_cache.TryGetValue(key, out var d)) return d;
            var def = _inner.Find(key[SplitPrefix.Length..]);
            return _cache[key] = def == null ? null : def with { Key = key, InternalLinks = ValueList<InternalLink>.Empty };
        }
    }
}
