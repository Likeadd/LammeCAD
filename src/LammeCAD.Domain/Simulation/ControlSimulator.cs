using System.Text.RegularExpressions;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Symbols;

namespace LammeCAD.Domain.Simulation;

/// <summary>Comportement d'un élément de coupure : fermé au repos (NF), ouvert au repos (NO), toujours fermé (protection armée, lien interne).</summary>
public enum SwitchKind { NormallyOpen, NormallyClosed, Always }

/// <summary>Élément de coupure entre deux broches d'un symbole ; <see cref="Timed"/> : contact temporisé (chiffres 5 à 8).</summary>
public sealed record SwitchPath(string PinA, string PinB, SwitchKind Kind, bool Timed);

/// <summary>
/// Comportement de la bobine d'un équipement : ses contacts la suivent, avec retard à l'appel (<see cref="OnDelay"/>), à la chute (<see cref="OffDelay"/>)
/// ou aux deux, ou basculent à chaque nouvelle excitation (<see cref="Toggle"/> : télérupteur, relais bistable à une bobine).
/// </summary>
public enum TimerMode { None, OnDelay, OffDelay, OnOffDelay, Toggle }

/// <summary>Court-circuit relevé : noms de potentiels de source réunis sans charge.</summary>
public sealed record SimShort(ValueList<string> Names, ValueList<EntityId> Wires);

/// <summary>
/// État simulé (jamais persisté) : équipements excités ou actionnés, symboles alimentés (bobines, voyants, moteurs), fils et broches sous tension,
/// courts-circuits, oscillation (le schéma ne se stabilise pas : relais qui battent).
/// </summary>
public sealed record SimulationState(
    IReadOnlySet<string> EnergizedDevices, IReadOnlySet<string> ActuatedDevices, IReadOnlySet<EntityId> PoweredSymbols,
    IReadOnlySet<EntityId> LiveWires, IReadOnlyList<NodeRef> LivePins, IReadOnlyList<SimShort> Shorts, bool Oscillating, int Iterations)
{
    public static SimulationState Empty { get; } = new(new HashSet<string>(), new HashSet<string>(), new HashSet<EntityId>(), new HashSet<EntityId>(),
        Array.Empty<NodeRef>(), Array.Empty<SimShort>(), false, 0);
}

/// <summary>
/// Simulation logique de la commande (et des moteurs côté puissance) sur les potentiels calculés : les fils d'un même potentiel sont
/// équipotentiels ; entre potentiels, seuls les éléments de coupure des symboles relient (contacts NO/NF selon l'état de l'équipement,
/// protections supposées armées, liens internes). Une charge (bobine, voyant, moteur, charge) est alimentée si une de ses bornes rejoint
/// une source (L, L1…, +24 V…) et une autre un retour (N, 0 V…) ou une autre phase. Une bobine excitée bascule tous les contacts de son
/// équipement (même repère, tous folios) ; les temporisations travail/repos agissent sur les contacts temporisés (chiffres 5 à 8) ; un relais
/// à impulsion ou bistable garde l'état de ses contacts quand sa bobine retombe.
/// Fonction pure : aucune écriture dans le document.
/// </summary>
public sealed class ControlSimulator
{
    /// <summary>Nombre maximal d'itérations avant de conclure à une oscillation.</summary>
    public const int MaxIterations = 32;

    /// <summary>Temporisation par défaut d'un relais temporisé sans attribut <c>delay</c>, en secondes.</summary>
    public const double DefaultDelay = 3;

    private static readonly Regex SupplyRx = new(@"^(L[1-3]?|L\+|\+.*|\d+(\.\d+)?\s*V(AC|DC|~)?|P)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex ReturnRx = new(@"^(N|0\s*V|M|L-|-|0)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private sealed record Edge(int A, int B, SwitchKind Kind, bool Timed, string Device, EntityId Symbol);
    private sealed record LoadItem(EntityId Symbol, string Device, SymbolRole Role, int[] Nodes, int[][] Windings);

    /// <summary>Bornes d'enroulement triphasé reconnues sur un moteur.</summary>
    private static readonly string[][] ThreePhasePins =
    {
        new[] { "U", "V", "W" }, new[] { "U1", "V1", "W1" }, new[] { "T1", "T2", "T3" }, new[] { "1U", "1V", "1W" }, new[] { "2U", "2V", "2W" },
    };

    private readonly List<Edge> _edges = new();
    private readonly List<LoadItem> _loads = new();
    private readonly List<string?> _supply = new(), _return = new();
    private readonly List<Potential> _potentials = new();
    private readonly Dictionary<NodeRef, int> _nodeOfPin = new();

    /// <summary>Équipements à bobine (repère → mode de temporisation et délai en s).</summary>
    public IReadOnlyDictionary<string, (TimerMode Mode, double Delay)> CoilDevices { get; }

    /// <summary>Équipements actionnés à la main (aucune bobine) : boutons, interrupteurs, capteurs (repère → symboles).</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<EntityId>> ManualDevices { get; }

    /// <summary>Repère de chaque symbole simulé (vide : symbole sans repère, traité seul sous son identifiant).</summary>
    public IReadOnlyDictionary<EntityId, string> DeviceOf { get; }

    public ControlSimulator(IEnumerable<Entity> entities, ISymbolCatalog catalog, PotentialResult potentials)
    {
        var all = entities.ToList();
        var components = all.OfType<Component>().ToDictionary(c => c.Id);
        var symbols = all.OfType<SymbolInstance>().OrderBy(s => s.Id.Value).ToList();
        foreach (var p in potentials.Potentials)
        {
            _potentials.Add(p);
            var names = p.Names.Concat(p.Number is { Length: > 0 } n ? new[] { n } : Array.Empty<string>()).Select(x => x.Trim()).ToList();
            _supply.Add(names.FirstOrDefault(IsSupplyName));
            _return.Add(names.FirstOrDefault(x => ReturnRx.IsMatch(x)));
            int idx = _potentials.Count - 1;
            foreach (var m in p.Members.Where(m => !m.IsWire)) _nodeOfPin[m] = idx;
        }
        var coils = new Dictionary<string, (TimerMode, double)>(StringComparer.Ordinal);
        var deviceOf = new Dictionary<EntityId, string>();
        var bySymbolDevice = new Dictionary<string, List<EntityId>>(StringComparer.Ordinal);
        foreach (var s in symbols)
        {
            if (catalog.Find(s.SymbolKey) is not { } def) continue;
            string tag = (s.ComponentId is { } cid && components.TryGetValue(cid, out var comp) && comp.Tag.Trim().Length > 0 ? comp.Tag : s.Tag).Trim();
            string device = tag.Length > 0 ? tag : "#" + s.Id;
            deviceOf[s.Id] = device;
            int Node(string pin) => _nodeOfPin.TryGetValue(new NodeRef(s.Id, pin), out var i) ? i : -1;
            if (def.Role == SymbolRole.Coil)
            {
                var mode = ModeOf(s.SymbolKey);
                double delay = s.Attributes.TryGetValue("delay", out var dv) && double.TryParse(dv.Trim().TrimEnd('s', 'S').Replace(',', '.'),
                    System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d) && d >= 0 ? d : DefaultDelay;
                coils[device] = (mode, delay);
            }
            if (def.Role is SymbolRole.Coil or SymbolRole.Indicator or SymbolRole.Load or SymbolRole.Motor)
                _loads.Add(new LoadItem(s.Id, device, def.Role, def.ConnectionPoints.Select(c => Node(c.Id)).ToArray(),
                    def.Role != SymbolRole.Motor ? Array.Empty<int[]>()
                        : ThreePhasePins.Where(t => t.All(id => def.ConnectionPoints.Any(c => c.Id == id))).Select(t => t.Select(Node).ToArray()).ToArray()));
            foreach (var path in Paths(def))
            {
                int a = Node(path.PinA), b = Node(path.PinB);
                if (a >= 0 && b >= 0 && a != b) _edges.Add(new Edge(a, b, path.Kind, path.Timed, device, s.Id));
            }
            if (!bySymbolDevice.TryGetValue(device, out var list)) bySymbolDevice[device] = list = new List<EntityId>();
            list.Add(s.Id);
        }
        CoilDevices = coils;
        DeviceOf = deviceOf;
        ManualDevices = bySymbolDevice.Where(kv => !coils.ContainsKey(kv.Key) && _edges.Any(e => e.Device == kv.Key && e.Kind != SwitchKind.Always))
            .ToDictionary(kv => kv.Key, kv => (IReadOnlyList<EntityId>)kv.Value, StringComparer.Ordinal);
    }

    private static TimerMode ModeOf(string key)
    {
        bool Has(string part) => key.Contains(part, StringComparison.OrdinalIgnoreCase);
        return Has("impulse") || Has("latching") ? TimerMode.Toggle : Has("delay_both") ? TimerMode.OnOffDelay : Has("delay_off") ? TimerMode.OffDelay
            : Has("delay") || Has("timer") ? TimerMode.OnDelay : TimerMode.None;
    }

    /// <summary>Nom de potentiel d'une source (L, L1…, +24 V…), par opposition à un retour (N, 0 V…).</summary>
    public static bool IsSupplyName(string name) => SupplyRx.IsMatch(name.Trim()) && !ReturnRx.IsMatch(name.Trim());

    /// <summary>
    /// Appareil branché en dérivation (parafoudre, déclencheur, contrôleur d'isolement, sectionneur de terre) : ne laisse pas passer le circuit.
    /// </summary>
    private static bool IsShunt(string key) =>
        new[] { "surge", "release", "insulation_monitor", "earth_switch" }.Any(k => key.Contains(k, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Pôles (entrée, sortie) d'un appareil de puissance : L1-T1, L2-T2… et N-NT quand les bornes portent ces noms (quel que soit l'ordre de
    /// déclaration), sinon bornes consécutives 1-2, 3-4, 5-6. Bornes de terre exclues. Commutateur de sources I / II / O : position I.
    /// </summary>
    internal static IReadOnlyList<(string In, string Out)> Poles(SymbolDefinition def)
    {
        if (def.Role == SymbolRole.Protection && IsShunt(def.Key)) return Array.Empty<(string, string)>();
        var ids = def.ConnectionPoints.Where(c => c.Type != PinType.Earth).Select(c => c.Id).ToList();
        if (ids.Contains("I") && ids.Contains("II") && ids.Contains("O")) return new[] { ("I", "O") };
        var named = ids.Where(id => id == "N" || (id.Length == 2 && id[0] == 'L' && char.IsDigit(id[1])))
            .Select(id => (In: id, Out: id == "N" ? "NT" : "T" + id[1])).Where(p => ids.Contains(p.Out)).ToList();
        if (named.Count > 0) return named;
        return Enumerable.Range(0, ids.Count / 2).Select(i => (ids[2 * i], ids[2 * i + 1])).ToList();
    }

    /// <summary>
    /// Éléments de coupure d'un symbole. Repérage IEC à deux chiffres (dizaine = rang, unité = fonction) : 1-2 NF, 3-4 NO, 1-4 NO d'un inverseur,
    /// 5-6 NF temporisé, 7-8 NO temporisé, 5-8 NO temporisé d'un inverseur. Contacts de puissance : pôles (<see cref="Poles"/>) NO. Protection :
    /// pôles toujours fermés (protection armée) ; contacts auxiliaires d'un relais de surcharge : 95-96 NF, 97-98 NO. Sinon, contact à deux broches selon son rôle. Liens internes : toujours fermés.
    /// </summary>
    public static IReadOnlyList<SwitchPath> Paths(SymbolDefinition def)
    {
        var list = new List<SwitchPath>();
        foreach (var link in def.InternalLinks)
            for (int i = 1; i < link.Pins.Count; i++) list.Add(new SwitchPath(link.Pins[0], link.Pins[i], SwitchKind.Always, false));
        var pins = def.ConnectionPoints.Select(c => (Id: c.Id, Label: c.Label.Length > 0 ? c.Label : c.Id)).ToList();
        switch (def.Role)
        {
            case SymbolRole.PowerContact:
                list.AddRange(Poles(def).Select(p => new SwitchPath(p.In, p.Out, SwitchKind.NormallyOpen, false)));
                return list;
            case SymbolRole.Protection when pins.Count > 0 && pins.All(p => p.Label is "95" or "96" or "97" or "98"):
                break;
            case SymbolRole.Protection:
                list.AddRange(Poles(def).Select(p => new SwitchPath(p.In, p.Out, SwitchKind.Always, false)));
                return list;
            case SymbolRole.ContactNo or SymbolRole.ContactNc or SymbolRole.ContactCo or SymbolRole.Generic or SymbolRole.Sensor:
                break;
            default:
                return list;
        }
        bool twoDigits = pins.Count >= 2 && pins.All(p => p.Label.Length == 2 && char.IsDigit(p.Label[0]) && char.IsDigit(p.Label[1]));
        if (twoDigits)
        {
            foreach (var g in pins.GroupBy(p => p.Label[0]))
            {
                string? Pin(char unit) => g.FirstOrDefault(p => p.Label[1] == unit).Id;
                void Add(char x, char y, SwitchKind k, bool timed)
                {
                    if (Pin(x) is { } a && Pin(y) is { } b) list.Add(new SwitchPath(a, b, k, timed));
                }
                Add('1', '2', SwitchKind.NormallyClosed, false);
                Add('3', '4', SwitchKind.NormallyOpen, false);
                if (Pin('3') == null) Add('1', '4', SwitchKind.NormallyOpen, false);
                bool timed = g.Key != '9';   // 95-96 / 97-98 : contacts d'un relais de surcharge, non temporisés
                Add('5', '6', SwitchKind.NormallyClosed, timed);
                Add('7', '8', SwitchKind.NormallyOpen, timed);
                if (Pin('7') == null) Add('5', '8', SwitchKind.NormallyOpen, true);
            }
            if (list.Any(p => p.Kind != SwitchKind.Always)) return list;
        }
        if (pins.Count == 2 && def.Role is SymbolRole.ContactNo or SymbolRole.ContactNc or SymbolRole.Sensor)
            list.Add(new SwitchPath(pins[0].Id, pins[1].Id, def.Role == SymbolRole.ContactNc ? SwitchKind.NormallyClosed : SwitchKind.NormallyOpen, false));
        return list;
    }

    /// <summary>
    /// État stable pour les équipements manuels actionnés <paramref name="manual"/> ; <paramref name="timedSwitched"/> : équipements temporisés
    /// dont les contacts temporisés sont basculés, et relais bistables dont tous les contacts le sont (l'orchestration gère l'horloge et les
    /// impulsions). Les autres contacts suivent la bobine.
    /// <paramref name="start"/> : bobines excitées à l'état précédent (mémoire de l'auto-maintien) ; nul = repos.
    /// Mise à jour synchrone : toutes les bobines changent ensemble à chaque itération.
    /// </summary>
    public SimulationState Solve(IReadOnlySet<string> manual, IReadOnlySet<string>? timedSwitched = null, IReadOnlySet<string>? start = null)
    {
        timedSwitched ??= new HashSet<string>();
        var energized = new HashSet<string>(start ?? new HashSet<string>(), StringComparer.Ordinal);
        var seen = new List<string>();
        int iterations = 0;
        bool oscillating = false;
        Result r;
        while (true)
        {
            iterations++;
            r = Evaluate(manual, energized, timedSwitched);
            var key = string.Join("|", r.Energized.Order(StringComparer.Ordinal));
            if (r.Energized.SetEquals(energized)) break;
            if (seen.Contains(key) || iterations >= MaxIterations) { oscillating = true; break; }
            seen.Add(key);
            energized = r.Energized;
        }
        var liveWires = new HashSet<EntityId>();
        var livePins = new List<NodeRef>();
        foreach (int pot in r.LiveNodes)
            foreach (var m in _potentials[pot].Members)
                if (m.IsWire) liveWires.Add(m.Entity); else livePins.Add(m);
        livePins.Sort();
        var actuated = new HashSet<string>(manual, StringComparer.Ordinal);
        actuated.UnionWith(energized);
        foreach (var (device, _) in CoilDevices.Where(kv => kv.Value.Mode == TimerMode.Toggle))
            if (timedSwitched.Contains(device)) actuated.Add(device); else actuated.Remove(device);
        return new SimulationState(energized, actuated, r.Powered, liveWires, livePins, r.Shorts, oscillating, iterations);
    }

    private sealed record Result(HashSet<string> Energized, HashSet<EntityId> Powered, HashSet<int> LiveNodes, List<SimShort> Shorts);

    private bool Closed(Edge e, IReadOnlySet<string> manual, IReadOnlySet<string> energized, IReadOnlySet<string> timedSwitched)
    {
        if (e.Kind == SwitchKind.Always) return true;
        bool actuated = CoilDevices.TryGetValue(e.Device, out var t) && (t.Mode == TimerMode.Toggle || (e.Timed && t.Mode != TimerMode.None))
            ? timedSwitched.Contains(e.Device)
            : manual.Contains(e.Device) || energized.Contains(e.Device);
        return e.Kind == SwitchKind.NormallyOpen ? actuated : !actuated;
    }

    private Result Evaluate(IReadOnlySet<string> manual, IReadOnlySet<string> energized, IReadOnlySet<string> timedSwitched)
    {
        int n = _potentials.Count;
        var parent = Enumerable.Range(0, n).ToArray();
        int Find(int x) { while (parent[x] != x) x = parent[x] = parent[parent[x]]; return x; }
        foreach (var e in _edges)
            if (Closed(e, manual, energized, timedSwitched)) parent[Find(e.A)] = Find(e.B);
        var supplies = new Dictionary<int, SortedSet<string>>();
        var returns = new Dictionary<int, SortedSet<string>>();
        for (int i = 0; i < n; i++)
        {
            int g = Find(i);
            if (_supply[i] is { } s) (supplies.TryGetValue(g, out var a) ? a : supplies[g] = new SortedSet<string>(StringComparer.Ordinal)).Add(s);
            if (_return[i] is { } rn) (returns.TryGetValue(g, out var b) ? b : returns[g] = new SortedSet<string>(StringComparer.Ordinal)).Add(rn);
        }
        // court-circuit : deux sources différentes, ou une source et un retour, réunies sans charge
        var shorts = new List<SimShort>();
        var shorted = new HashSet<int>();
        foreach (var (g, s) in supplies)
        {
            var names = new SortedSet<string>(s, StringComparer.Ordinal);
            if (returns.TryGetValue(g, out var rr)) names.UnionWith(rr);
            if (names.Count < 2) continue;
            shorted.Add(g);
            var wires = Enumerable.Range(0, n).Where(i => Find(i) == g).SelectMany(i => _potentials[i].Members).Where(m => m.IsWire).Select(m => m.Entity).Distinct().OrderBy(x => x.Value).ToValueList();
            shorts.Add(new SimShort(names.ToValueList(), wires));
        }
        var next = new HashSet<string>(StringComparer.Ordinal);
        var powered = new HashSet<EntityId>();
        foreach (var l in _loads)
        {
            var groups = l.Nodes.Where(x => x >= 0).Select(Find).Distinct().ToList();
            if (groups.Any(shorted.Contains)) continue;
            var phases = groups.Where(supplies.ContainsKey).SelectMany(g => supplies[g]).Distinct().ToList();
            bool hasReturn = groups.Any(returns.ContainsKey);
            bool on = phases.Count >= 2 || (phases.Count >= 1 && hasReturn);
            // moteur triphasé : trois phases différentes sur un même enroulement (deux phases ne le font pas tourner)
            if (on && l.Windings.Length > 0)
                on = l.Windings.Any(w => w.All(x => x >= 0) && w.Select(Find).SelectMany(g => supplies.TryGetValue(g, out var s) ? s : Enumerable.Empty<string>()).Distinct().Count() >= 3);
            if (!on) continue;
            powered.Add(l.Symbol);
            if (l.Role == SymbolRole.Coil) next.Add(l.Device);
        }
        var live = new HashSet<int>(Enumerable.Range(0, n).Where(i => supplies.ContainsKey(Find(i)) && !shorted.Contains(Find(i))));
        shorts.Sort((a, b) => string.CompareOrdinal(string.Join(",", a.Names), string.Join(",", b.Names)));
        return new Result(next, powered, live, shorts);
    }
}
