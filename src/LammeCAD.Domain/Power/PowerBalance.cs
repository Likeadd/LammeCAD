using System.Globalization;
using LammeCAD.Domain.Entities;

namespace LammeCAD.Domain.Power;

public enum PowerIssueKind
{
    MissingBoard, InvalidBoard, InvalidCircuit, DuplicateBoardTag, DuplicateCircuitTag, MissingSupplyCircuit,
    SupplyCycle, MissingLoadRef, FeederLoadIgnored, PhaseMismatch, PhaseUnassigned, CircuitOverload, BoardOverload, PhaseImbalance,
    /// <summary>Courants majorants : des circuits sans phase (dans le tableau ou en aval) comptent sur les trois phases.</summary>
    ProvisionalCurrent,
    /// <summary>Tableau aval de tension ou de nombre de phases différent de son départ amont (courant ramené à la tension amont).</summary>
    SupplyMismatch,
    /// <summary>Tableau triphasé dont U et √3·V diffèrent de plus de 2 %.</summary>
    VoltageMismatch,
}

public sealed record PowerIssue(PowerIssueKind Kind, EntityId Subject, string Detail);

/// <summary>Seuil d'alerte de déséquilibre (%).</summary>
public sealed record PowerOptions(double ImbalanceThreshold = 10)
{
    internal void Validate()
    {
        if (!(double.IsFinite(ImbalanceThreshold) && ImbalanceThreshold >= 0))
            throw new ArgumentException($"seuil de déséquilibre invalide : {ImbalanceThreshold}");
    }
}

/// <summary>Valeurs par phase (courants en A).</summary>
public sealed record PhaseValues(double L1, double L2, double L3)
{
    public static PhaseValues Zero { get; } = new(0, 0, 0);
    public double Total => L1 + L2 + L3;
    public double Max => Math.Max(L1, Math.Max(L2, L3));
    public double Average => Total / 3;
    /// <summary>(max − moyenne) / moyenne × 100 ; 0 si la moyenne est nulle.</summary>
    public double Imbalance => Average > 0 ? (Max - Average) / Average * 100 : 0;
    public double this[int phase] => phase switch { 0 => L1, 1 => L2, 2 => L3, _ => throw new ArgumentOutOfRangeException(nameof(phase)) };

    internal static PhaseValues Of(double[] v) => new(v[0], v[1], v[2]);
}

/// <summary>Bilan d'un circuit : puissances en kW / kvar / kVA, courants en A.</summary>
public sealed record CircuitPower(
    EntityId Circuit, EntityId Board, double InstalledPower, double UsedPower, double ReactivePower, double ApparentPower,
    double DesignCurrent, PhaseValues Currents, double UnassignedCurrent, ValueList<EntityId> FeedsBoards);

/// <summary>Bilan d'un tableau : <see cref="DemandPower"/> = Ks · <see cref="UsedPower"/> ; courants de phase après Ks.</summary>
public sealed record BoardPower(
    EntityId Board, double InstalledPower, double UsedPower, double Ks, double DemandPower, double ReactivePower, double ApparentPower,
    double PowerFactor, double DesignCurrent, PhaseValues Currents, double UnassignedCurrent, double Imbalance);

/// <summary>Résultat du bilan. <see cref="Board"/> et <see cref="Circuit"/> en O(1) (index paresseux, hors égalité, remis à zéro par <c>with</c>).</summary>
public sealed record PowerReport
{
    private ValueList<BoardPower> _boards;
    private ValueList<CircuitPower> _circuits;
    private Dictionary<EntityId, BoardPower>? _boardIndex;
    private Dictionary<EntityId, CircuitPower>? _circuitIndex;

    public PowerReport(ValueList<BoardPower> Boards, ValueList<CircuitPower> Circuits, ValueList<PowerIssue> Issues)
    {
        this.Boards = Boards;
        this.Circuits = Circuits;
        this.Issues = Issues;
    }

    public ValueList<BoardPower> Boards { get => _boards; init { _boards = value; _boardIndex = null; } }
    public ValueList<CircuitPower> Circuits { get => _circuits; init { _circuits = value; _circuitIndex = null; } }
    public ValueList<PowerIssue> Issues { get; init; }

    public void Deconstruct(out ValueList<BoardPower> Boards, out ValueList<CircuitPower> Circuits, out ValueList<PowerIssue> Issues)
    {
        Boards = this.Boards;
        Circuits = this.Circuits;
        Issues = this.Issues;
    }

    public BoardPower? Board(EntityId id) => (_boardIndex ??= Index(_boards, b => b.Board)).GetValueOrDefault(id);
    public CircuitPower? Circuit(EntityId id) => (_circuitIndex ??= Index(_circuits, c => c.Circuit)).GetValueOrDefault(id);

    public bool Equals(PowerReport? other) =>
        other is not null && _boards == other._boards && _circuits == other._circuits && Issues == other.Issues;

    public override int GetHashCode() => HashCode.Combine(_boards, _circuits, Issues);

    /// <summary>Premier élément par identifiant (comme une recherche linéaire).</summary>
    private static Dictionary<EntityId, T> Index<T>(ValueList<T> items, Func<T, EntityId> key)
    {
        var d = new Dictionary<EntityId, T>(items.Count);
        foreach (var x in items) d.TryAdd(key(x), x);
        return d;
    }
}

/// <summary>Bilan de puissance (spec phase 7 § Bilan, ADR-0009 § 5-8). Pur, déterministe, invariant par permutation.</summary>
public static class PowerBalance
{
    public static PowerReport Compute(IEnumerable<Entity> entities, PowerOptions? options = null)
    {
        var o = options ?? new PowerOptions();
        o.Validate();
        return new PowerModel(entities).Run(balance: false, rebalanceAssigned: false, o).Report;
    }

    /// <summary>Ordre « naturel » : suites de chiffres ASCII comparées par valeur (puis la plus courte), le reste en ordinal.</summary>
    public static int CompareNatural(string? a, string? b)
    {
        a ??= ""; b ??= "";
        int i = 0, j = 0;
        while (i < a.Length && j < b.Length)
        {
            if (char.IsAsciiDigit(a[i]) && char.IsAsciiDigit(b[j]))
            {
                int si = i, sj = j;
                while (i < a.Length && char.IsAsciiDigit(a[i])) i++;
                while (j < b.Length && char.IsAsciiDigit(b[j])) j++;
                var da = a.AsSpan(si, i - si).TrimStart('0');
                var db = b.AsSpan(sj, j - sj).TrimStart('0');
                int c = da.Length.CompareTo(db.Length);
                if (c == 0) c = da.SequenceCompareTo(db);
                if (c == 0) c = (i - si).CompareTo(j - sj);
                if (c != 0) return c;
            }
            else
            {
                int c = a[i].CompareTo(b[j]);
                if (c != 0) return c;
                i++; j++;
            }
        }
        return (a.Length - i).CompareTo(b.Length - j);
    }

    internal static string F(double v, int decimals = 2) =>
        Math.Round(v, decimals, MidpointRounding.AwayFromZero).ToString("0." + new string('#', decimals), CultureInfo.InvariantCulture).Replace('.', ',');
}

/// <summary>Plan d'équilibrage : nouvelles phases des circuits (triés par Id).</summary>
public sealed record PhaseChange(EntityId Circuit, PhaseSet Old, PhaseSet New);

public sealed record PhasePlan(ValueList<PhaseChange> Changes)
{
    public bool IsEmpty => Changes.Count == 0;
    public static Circuit Apply(Circuit c, PhaseChange change) => c with { Phases = change.New };

    public IEnumerable<Entity> ApplyTo(IEnumerable<Entity> entities)
    {
        var map = Changes.ToDictionary(c => c.Circuit);
        return entities.Select(e => e is Circuit c && map.TryGetValue(c.Id, out var ch) ? Apply(c, ch) : e).ToList();
    }
}

/// <summary>Répartition des circuits mono/biphasés sur L1/L2/L3 (exacte jusqu'à 12 affectables, sinon LPT + recherche locale ; ADR-0009 § 7).</summary>
public static class PhaseBalancer
{
    /// <summary><c>rebalanceAssigned</c> faux : les circuits déjà affectés (non verrouillés) gardent leurs phases.</summary>
    public static PhasePlan Plan(IEnumerable<Entity> entities, bool rebalanceAssigned = true)
    {
        var model = new PowerModel(entities);
        var run = model.Run(balance: true, rebalanceAssigned, new PowerOptions());
        var changes = model.Circuits
            .Where(c => run.Phases[c.Id] != c.Phases)
            .Select(c => new PhaseChange(c.Id, c.Phases, run.Phases[c.Id]))
            .OrderBy(c => c.Circuit.Value).ToValueList();
        return new PhasePlan(changes);
    }
}


/// <summary>Graphe tableaux / circuits validé, ordonné canoniquement ; une passe d'évaluation (avec ou sans équilibrage).</summary>
internal sealed class PowerModel
{
    private const double Eps = 1e-9;
    /// <summary>Écart relatif toléré entre tensions (cohérence U / √3·V, tension amont / aval).</summary>
    internal const double VoltageTolerance = 0.02;
    /// <summary>Nombre d'affectables jusqu'auquel l'équilibrage est exact (3¹² feuilles au pire, élaguées).</summary>
    internal const int ExactLimit = 12;
    private static readonly double Sqrt3 = Math.Sqrt(3);

    private readonly Dictionary<EntityId, Entity> _all;
    private readonly List<PowerIssue> _issues = new();
    private readonly Dictionary<EntityId, List<Circuit>> _circuitsOf = new();
    /// <summary>Circuit → tableaux aval (liens valides hors boucle), ordre canonique.</summary>
    private readonly Dictionary<EntityId, List<Board>> _feeds = new();
    /// <summary>Tableau → circuit amont (lien valide hors boucle).</summary>
    private readonly Dictionary<EntityId, Circuit> _supply = new();
    private readonly List<Board> _evalOrder = new();

    public List<Board> Boards { get; }
    /// <summary>Circuits valides de tableaux valides, ordre canonique global (tableau, circuit).</summary>
    public List<Circuit> Circuits { get; } = new();

    public IReadOnlyList<Circuit> CircuitsOf(EntityId board) => _circuitsOf.GetValueOrDefault(board) ?? new List<Circuit>();
    public IReadOnlyList<Board> FedBy(EntityId circuit) => _feeds.GetValueOrDefault(circuit) ?? new List<Board>();
    /// <summary>Circuit amont retenu par le bilan (nul si absent, invalide ou en boucle).</summary>
    public Circuit? SupplyOf(EntityId board) => _supply.GetValueOrDefault(board);
    public Dictionary<EntityId, Entity> All => _all;

    public static int CompareBoards(Board a, Board b)
    {
        int c = PowerBalance.CompareNatural(a.Tag, b.Tag);
        return c != 0 ? c : a.Id.Value.CompareTo(b.Id.Value);
    }

    public static int CompareCircuits(Circuit a, Circuit b)
    {
        int c = a.Order.CompareTo(b.Order);
        if (c == 0) c = PowerBalance.CompareNatural(a.Tag, b.Tag);
        return c != 0 ? c : a.Id.Value.CompareTo(b.Id.Value);
    }

    private static bool Differs(double v, double reference) => Math.Abs(v - reference) > VoltageTolerance * reference;

    public PowerModel(IEnumerable<Entity> entities)
    {
        _all = Terminals.Snapshot.Index(entities);
        var boards = new List<Board>();
        foreach (var b in _all.Values.OfType<Board>())
        {
            if (b.Error() is { } err) { _issues.Add(new(PowerIssueKind.InvalidBoard, b.Id, err)); continue; }
            boards.Add(b);
            if (b.PhaseCount == 3 && Differs(Sqrt3 * b.PhaseVoltage, b.Voltage))
                _issues.Add(new(PowerIssueKind.VoltageMismatch, b.Id, $"{b.Tag} : U {PowerBalance.F(b.Voltage)} V ≠ √3 × {PowerBalance.F(b.PhaseVoltage)} V"));
        }
        boards.Sort(CompareBoards);
        Boards = boards;
        var valid = boards.ToDictionary(b => b.Id);

        foreach (var c in _all.Values.OfType<Circuit>())
        {
            if (c.Error() is { } err) { _issues.Add(new(PowerIssueKind.InvalidCircuit, c.Id, err)); continue; }
            if (_all.GetValueOrDefault(c.BoardId) is not Board) { _issues.Add(new(PowerIssueKind.MissingBoard, c.Id, c.BoardId.ToString())); continue; }
            if (!valid.ContainsKey(c.BoardId)) continue;
            if (!_circuitsOf.TryGetValue(c.BoardId, out var l)) _circuitsOf[c.BoardId] = l = new List<Circuit>();
            l.Add(c);
            if (c.LoadRef is { } lr && _all.GetValueOrDefault(lr) is not (Component or SymbolInstance))
                _issues.Add(new(PowerIssueKind.MissingLoadRef, c.Id, lr.ToString()));
        }
        foreach (var b in boards)
        {
            if (!_circuitsOf.TryGetValue(b.Id, out var l)) continue;
            l.Sort(CompareCircuits);
            Circuits.AddRange(l);
            foreach (var g in l.Where(c => c.Tag.Trim().Length > 0).GroupBy(c => c.Tag.Trim(), StringComparer.Ordinal).Where(g => g.Count() > 1))
                foreach (var c in g) _issues.Add(new(PowerIssueKind.DuplicateCircuitTag, c.Id, g.Key));
        }
        foreach (var g in boards.Where(b => b.Tag.Trim().Length > 0).GroupBy(b => b.Tag.Trim(), StringComparer.Ordinal).Where(g => g.Count() > 1))
            foreach (var b in g) _issues.Add(new(PowerIssueKind.DuplicateBoardTag, b.Id, g.Key));

        // liens amont : cible valide, puis boucles
        var circuitById = Circuits.ToDictionary(c => c.Id);
        var upstream = new Dictionary<EntityId, EntityId>();
        foreach (var b in boards)
        {
            if (b.SupplyCircuit is not { } sc) continue;
            if (circuitById.TryGetValue(sc, out var uc)) upstream[b.Id] = uc.BoardId;
            else _issues.Add(new(PowerIssueKind.MissingSupplyCircuit, b.Id, sc.ToString()));
        }
        var inCycle = new HashSet<EntityId>();
        foreach (var b in boards)
        {
            var seen = new HashSet<EntityId>();
            for (var cur = b.Id; upstream.TryGetValue(cur, out var up) && seen.Add(up); cur = up)
                if (up == b.Id) { inCycle.Add(b.Id); break; }
        }
        foreach (var id in inCycle) _issues.Add(new(PowerIssueKind.SupplyCycle, id, valid[id].Tag));
        var downCount = boards.ToDictionary(b => b.Id, _ => 0);
        foreach (var b in boards)
        {
            if (inCycle.Contains(b.Id) || !upstream.TryGetValue(b.Id, out var ub)) continue;
            var feeder = circuitById[b.SupplyCircuit!.Value];
            if (!_feeds.TryGetValue(feeder.Id, out var l)) _feeds[feeder.Id] = l = new List<Board>();
            l.Add(b);                                    // boards déjà en ordre canonique
            _supply[b.Id] = feeder;
            downCount[ub]++;
            if (SupplyMismatch(b, feeder, valid[ub]) is { } why) _issues.Add(new(PowerIssueKind.SupplyMismatch, b.Id, why));
        }

        // Kahn : tableaux aval d'abord, à égalité ordre canonique
        var index = boards.Select((b, i) => (b.Id, i)).ToDictionary(x => x.Id, x => x.i);
        var ready = new SortedSet<int>(boards.Where(b => downCount[b.Id] == 0).Select(b => index[b.Id]));
        while (ready.Count > 0)
        {
            int i = ready.Min;
            ready.Remove(i);
            var b = boards[i];
            _evalOrder.Add(b);
            if (inCycle.Contains(b.Id) || !upstream.TryGetValue(b.Id, out var ub)) continue;
            if (--downCount[ub] == 0) ready.Add(index[ub]);
        }
    }

    /// <summary>
    /// Tension d'alimentation du lien : tableau tri ↔ U amont ; tableau mono ↔ U amont si départ biphasé, sinon V amont.
    /// Nombre de phases : départ tri ⇔ tableau tri.
    /// </summary>
    private static string? SupplyMismatch(Board down, Circuit feeder, Board up)
    {
        var why = new List<string>();
        if ((feeder.PhaseCount == 3) != (down.PhaseCount == 3))
            why.Add($"départ {feeder.Tag} à {feeder.PhaseCount} phase(s), tableau à {down.PhaseCount}");
        double supply = down.PhaseCount == 3 || feeder.PhaseCount == 2 ? up.Voltage : up.PhaseVoltage;
        double own = down.PhaseCount == 3 ? down.Voltage : down.PhaseVoltage;
        if (Differs(own, supply)) why.Add($"{PowerBalance.F(own)} V alimenté en {PowerBalance.F(supply)} V");
        return why.Count == 0 ? null : $"{down.Tag} / {up.Tag} : {string.Join(" ; ", why)}";
    }

    public sealed record RunResult(PowerReport Report, Dictionary<EntityId, PhaseSet> Phases);

    /// <summary><c>Provisional</c> : nombre de circuits sans phase en aval d'un départ de tableau.</summary>
    private sealed record Basic(double Installed, double Used, double Reactive, double Apparent, double Ib, PhaseValues? FeederCurrents,
        double FeederUnassigned, List<Board> Feeds, int Provisional);

    public RunResult Run(bool balance, bool rebalanceAssigned, PowerOptions o)
    {
        var issues = new List<PowerIssue>(_issues);
        var phases = Circuits.ToDictionary(c => c.Id, c => c.Phases);
        var boardRes = new Dictionary<EntityId, BoardPower>();
        var boardProv = new Dictionary<EntityId, int>();
        var circRes = new Dictionary<EntityId, CircuitPower>();

        foreach (var board in _evalOrder)
        {
            var list = CircuitsOf(board.Id);
            var basics = list.Select(c => BasicOf(c, board, boardRes, boardProv)).ToList();
            if (balance) Assign(board, list, basics, phases, rebalanceAssigned);

            double inst = 0, used = 0, reac = 0, unassigned = 0;
            int provisional = 0;
            var cur = new double[3];
            for (int k = 0; k < list.Count; k++)
            {
                var c = list[k];
                var bc = basics[k];
                var v = new double[3];
                double un = 0;
                provisional += bc.Provisional;
                if (bc.FeederCurrents is { } fc) { v[0] = fc.L1; v[1] = fc.L2; v[2] = fc.L3; un = bc.FeederUnassigned; }
                else if (c.PhaseCount == 3) v[0] = v[1] = v[2] = bc.Ib;
                else
                {
                    var ph = EffectivePhases(c, board, phases[c.Id]);
                    if (ph == PhaseSet.None)
                    {
                        // B1 : phase inconnue → majorant (Ib sur chaque phase), jamais 0 A
                        un = bc.Ib * c.PhaseCount;
                        v[0] = v[1] = v[2] = bc.Ib;
                        provisional++;
                    }
                    else for (int p = 0; p < 3; p++) if (Has(ph, p)) v[p] = bc.Ib;
                }
                inst += bc.Installed; used += bc.Used; reac += bc.Reactive; unassigned += un;
                for (int p = 0; p < 3; p++) cur[p] += v[p];
                circRes[c.Id] = new CircuitPower(c.Id, board.Id, bc.Installed, bc.Used, bc.Reactive, bc.Apparent, bc.Ib,
                    PhaseValues.Of(v), un, bc.Feeds.Select(b => b.Id).ToValueList());

                if (!balance) CircuitIssues(c, board, bc, phases[c.Id], issues);
            }
            double ks = board.Ks;
            double pd = ks * used, qd = ks * reac, s = Math.Sqrt((pd * pd) + (qd * qd));
            var currents = new PhaseValues(ks * cur[0], ks * cur[1], ks * cur[2]);
            double imbalance = board.PhaseCount == 3 ? currents.Imbalance : 0;
            var bp = new BoardPower(board.Id, inst, used, ks, pd, qd, s, s > 0 ? pd / s : 1, currents.Max, currents, ks * unassigned, imbalance);
            boardRes[board.Id] = bp;
            boardProv[board.Id] = provisional;
            if (!balance)
            {
                if (provisional > 0)
                    issues.Add(new(PowerIssueKind.ProvisionalCurrent, board.Id, $"{board.Tag} : Ib provisoire (majorant), {provisional} circuit(s) sans phase"));
                if (board.RatedCurrent > 0 && bp.DesignCurrent > board.RatedCurrent + Eps)
                    issues.Add(new(PowerIssueKind.BoardOverload, board.Id, $"{board.Tag} : Ib {PowerBalance.F(bp.DesignCurrent)} A > {PowerBalance.F(board.RatedCurrent)} A"));
                if (provisional == 0 && imbalance > o.ImbalanceThreshold + Eps)
                    issues.Add(new(PowerIssueKind.PhaseImbalance, board.Id, $"{board.Tag} : {PowerBalance.F(imbalance)} % > {PowerBalance.F(o.ImbalanceThreshold)} %"));
            }
        }

        issues.Sort((a, b) =>
        {
            int c = a.Kind.CompareTo(b.Kind);
            if (c == 0) c = a.Subject.Value.CompareTo(b.Subject.Value);
            return c != 0 ? c : string.CompareOrdinal(a.Detail, b.Detail);
        });
        var report = new PowerReport(
            Boards.Select(b => boardRes[b.Id]).ToValueList(),
            Circuits.Select(c => circRes[c.Id]).ToValueList(),
            issues.ToValueList());
        return new RunResult(report, phases);
    }

    private static bool Has(PhaseSet s, int p) => ((int)s & (1 << p)) != 0;

    /// <summary>Tableau monophasé : un circuit mono sans phase compte sur L1.</summary>
    internal static PhaseSet EffectivePhases(Circuit c, Board board, PhaseSet ph) =>
        board.PhaseCount == 1 && c.PhaseCount == 1 && ph == PhaseSet.None ? PhaseSet.L1 : ph;

    private static double CurrentOf(double s, int n, Board b) => n switch
    {
        1 => s * 1000 / b.PhaseVoltage,
        2 => s * 1000 / b.Voltage,
        _ => s * 1000 / (Sqrt3 * b.Voltage),
    };

    private static double ApparentOf(double ib, int n, Board b) => n switch
    {
        1 => ib * b.PhaseVoltage / 1000,
        2 => ib * b.Voltage / 1000,
        _ => ib * Sqrt3 * b.Voltage / 1000,
    };

    /// <summary>
    /// Départ de tableau (M1) : P, Q reportés ; courants ramenés à la tension du tableau amont à puissance égale
    /// (tableau tri : × U aval / U amont ; tableau mono sous départ tri : Ib aval × V aval / V amont sur chaque phase, phase inconnue).
    /// </summary>
    private Basic BasicOf(Circuit c, Board board, Dictionary<EntityId, BoardPower> boardRes, Dictionary<EntityId, int> boardProv)
    {
        var feeds = _feeds.GetValueOrDefault(c.Id) ?? new List<Board>();
        var l = c.Load;
        if (feeds.Count > 0)
        {
            double inst = 0, used = 0, reac = 0, un = 0;
            int prov = 0;
            var cur = new double[3];
            foreach (var d in feeds)
            {
                var r = boardRes[d.Id];
                inst += r.InstalledPower; used += r.DemandPower; reac += r.ReactivePower;
                prov += boardProv[d.Id];
                if (d.PhaseCount == 3)
                {
                    double k = d.Voltage / board.Voltage;
                    for (int p = 0; p < 3; p++) cur[p] += r.Currents[p] * k;
                    un += r.UnassignedCurrent * k;
                }
                else
                {
                    double k = d.PhaseVoltage / board.PhaseVoltage;
                    for (int p = 0; p < 3; p++) cur[p] += r.DesignCurrent * k;
                    un += r.UnassignedCurrent * k;
                }
            }
            double s = Math.Sqrt((used * used) + (reac * reac));
            if (l.DesignCurrent is { } imposed) return new Basic(inst, used, reac, s, imposed, null, 0, feeds, prov);
            if (c.PhaseCount == 3) return new Basic(inst, used, reac, s, Math.Max(cur[0], Math.Max(cur[1], cur[2])), PhaseValues.Of(cur), un, feeds, prov);
            return new Basic(inst, used, reac, s, CurrentOf(s, c.PhaseCount, board), null, 0, feeds, prov);
        }
        double installed = l.Power / l.Efficiency;
        double sin = Math.Sqrt(Math.Max(0, 1 - (l.PowerFactor * l.PowerFactor)));
        if (l.DesignCurrent is { } ib)
        {
            double sa = ApparentOf(ib, c.PhaseCount, board);
            return new Basic(installed, sa * l.PowerFactor, sa * sin, sa, ib, null, 0, feeds, 0);
        }
        double pu = l.Ku * installed, sp = pu / l.PowerFactor;
        return new Basic(installed, pu, sp * sin, sp, CurrentOf(sp, c.PhaseCount, board), null, 0, feeds, 0);
    }

    private static void CircuitIssues(Circuit c, Board board, Basic bc, PhaseSet ph, List<PowerIssue> issues)
    {
        if (bc.Feeds.Count > 0 && c.Load.Power > 0)
            issues.Add(new(PowerIssueKind.FeederLoadIgnored, c.Id, $"{c.Tag} alimente {string.Join(", ", bc.Feeds.Select(b => b.Tag))}"));
        if (bc.Provisional > 0)
            issues.Add(new(PowerIssueKind.ProvisionalCurrent, c.Id, $"{c.Tag} : Ib provisoire, {bc.Provisional} circuit(s) sans phase en aval"));
        if (board.PhaseCount == 1 && (c.PhaseCount != 1 || (ph != PhaseSet.None && ph != PhaseSet.L1)))
            issues.Add(new(PowerIssueKind.PhaseMismatch, c.Id, $"{c.Tag} : {c.PhaseCount} phase(s) {ph} sur tableau monophasé {board.Tag}"));
        if (board.PhaseCount == 3 && c.PhaseCount < 3 && bc.FeederCurrents == null && ph == PhaseSet.None)
            issues.Add(new(PowerIssueKind.PhaseUnassigned, c.Id, c.Tag));
        if (c.Protection.Rating > 0 && bc.Ib > c.Protection.Rating + Eps)
            issues.Add(new(PowerIssueKind.CircuitOverload, c.Id, $"{c.Tag} : Ib {PowerBalance.F(bc.Ib)} A > In {PowerBalance.F(c.Protection.Rating)} A"));
    }

    /// <summary>
    /// Équilibrage d'un tableau (M2). Charge fixe, puis affectables triés par Ib décroissant (ordre canonique à égalité).
    /// Objectif lexicographique : courant de phase max, puis Σ carrés (égalité à 1e-9 près). ≤ <see cref="ExactLimit"/> affectables :
    /// optimum exact (séparation-évaluation) ; au-delà : LPT puis recherche locale (déplacements et échanges). Cible indépendante
    /// des phases courantes → idempotent ; aucun aléa → déterministe.
    /// </summary>
    private static void Assign(Board board, IReadOnlyList<Circuit> list, List<Basic> basics, Dictionary<EntityId, PhaseSet> phases, bool rebalanceAssigned)
    {
        if (board.PhaseCount == 1)
        {
            foreach (var c in list)
                if (c.PhaseCount == 1 && !c.PhasesLocked && (rebalanceAssigned || c.Phases == PhaseSet.None)) phases[c.Id] = PhaseSet.L1;
            return;
        }
        var load = new double[3];
        var assignable = new List<int>();
        for (int k = 0; k < list.Count; k++)
        {
            var c = list[k];
            var bc = basics[k];
            if (bc.FeederCurrents is { } fc) { load[0] += fc.L1; load[1] += fc.L2; load[2] += fc.L3; continue; }
            if (c.PhaseCount == 3) { for (int p = 0; p < 3; p++) load[p] += bc.Ib; continue; }
            if (c.PhasesLocked || (!rebalanceAssigned && c.Phases != PhaseSet.None))
            {
                for (int p = 0; p < 3; p++) if (Has(c.Phases, p)) load[p] += bc.Ib;
                continue;
            }
            assignable.Add(k);
        }
        assignable.Sort((a, b) =>
        {
            int c = basics[b].Ib.CompareTo(basics[a].Ib);
            return c != 0 ? c : a.CompareTo(b);
        });
        var ib = assignable.Select(k => basics[k].Ib).ToArray();
        var bi = assignable.Select(k => list[k].PhaseCount == 2).ToArray();
        var choice = assignable.Count <= ExactLimit ? PhaseSearch.Exact(load, ib, bi) : PhaseSearch.Improve(load, ib, bi, PhaseSearch.Lpt(load, ib, bi));
        for (int i = 0; i < assignable.Count; i++) phases[list[assignable[i]].Id] = PhaseSearch.SetOf(choice[i], bi[i]);
    }
}

/// <summary>
/// Recherche de la répartition des affectables. Option o ∈ {0, 1, 2} : mono → phase o ; biphasé → les deux phases autres que o.
/// </summary>
internal static class PhaseSearch
{
    private const double Eps = 1e-9;

    public static PhaseSet SetOf(int o, bool bi) => bi ? PhaseSet.All & ~(PhaseSet)(1 << o) : (PhaseSet)(1 << o);

    private static void Add(double[] load, int o, bool bi, double ib, double sign)
    {
        if (!bi) { load[o] += sign * ib; return; }
        for (int p = 0; p < 3; p++) if (p != o) load[p] += sign * ib;
    }

    internal static double Max(double[] l) => Math.Max(l[0], Math.Max(l[1], l[2]));
    private static double Sq(double[] l) => (l[0] * l[0]) + (l[1] * l[1]) + (l[2] * l[2]);

    /// <summary>Strictement meilleur : max plus petit (au-delà de 1e-9), ou max égal à 1e-9 près et Σ carrés plus petite.</summary>
    internal static bool Better(double m, double s, double bm, double bs) => m < bm - Eps || (m <= bm + Eps && s < bs - Eps);

    /// <summary>Options dans l'ordre glouton (mono : phase la moins chargée d'abord ; bi : exclure la plus chargée d'abord ; égalité → L1 &lt; L2 &lt; L3).</summary>
    private static int[] Options(double[] load, bool bi)
    {
        var order = new[] { 0, 1, 2 };
        Array.Sort(order, (a, b) => { int x = load[a].CompareTo(load[b]); return x != 0 ? x : a.CompareTo(b); });
        if (bi) Array.Reverse(order);
        return order;
    }

    /// <summary>Glouton LPT (ADR-0009 § 7 initial) : point de départ de la recherche locale.</summary>
    public static int[] Lpt(double[] fixedLoad, double[] ib, bool[] bi)
    {
        var load = (double[])fixedLoad.Clone();
        var r = new int[ib.Length];
        for (int i = 0; i < ib.Length; i++)
        {
            r[i] = Options(load, bi[i])[0];
            Add(load, r[i], bi[i], ib[i], 1);
        }
        return r;
    }

    /// <summary>Optimum exact : profondeur d'abord en ordre glouton (première feuille = LPT), élagage par borne, symétries de phases égales.</summary>
    public static int[] Exact(double[] fixedLoad, double[] ib, bool[] bi)
    {
        int n = ib.Length;
        var rest = new double[n + 1];
        for (int i = n - 1; i >= 0; i--) rest[i] = rest[i + 1] + (ib[i] * (bi[i] ? 2 : 1));
        var cur = new int[n];
        int[]? best = null;
        double bestMax = double.PositiveInfinity, bestSq = double.PositiveInfinity;

        void Dfs(int i, double[] load)
        {
            double m = Max(load);
            double bound = Math.Max(m, (load[0] + load[1] + load[2] + rest[i]) / 3);
            if (best != null && bound > bestMax + Eps) return;
            if (i == n)
            {
                double sq = Sq(load);
                if (best == null || Better(m, sq, bestMax, bestSq)) { best = (int[])cur.Clone(); bestMax = m; bestSq = sq; }
                return;
            }
            Span<int> tried = stackalloc int[3];
            int nt = 0;
            foreach (var o in Options(load, bi[i]))
            {
                bool symmetric = false;
                for (int t = 0; t < nt; t++) symmetric |= load[tried[t]] == load[o];   // phases de même charge : sous-arbres symétriques
                if (symmetric) continue;
                tried[nt++] = o;
                var next = (double[])load.Clone();
                Add(next, o, bi[i], ib[i], 1);
                cur[i] = o;
                Dfs(i + 1, next);
            }
        }

        Dfs(0, (double[])fixedLoad.Clone());
        return best!;
    }

    /// <summary>
    /// Recherche locale à partir de <paramref name="start"/> : à chaque pas, meilleur déplacement d'un circuit ou échange de deux
    /// circuits de même nombre de phases, l'un au moins sur la phase la plus chargée ; arrêt sans amélioration stricte.
    /// ponytail: optimum local, au plus n² pas ; étendre l'exact au-delà de 12 affectables si un BE l'exige.
    /// </summary>
    public static int[] Improve(double[] fixedLoad, double[] ib, bool[] bi, int[] start)
    {
        int n = ib.Length;
        var opt = (int[])start.Clone();
        var load = (double[])fixedLoad.Clone();
        for (int i = 0; i < n; i++) Add(load, opt[i], bi[i], ib[i], 1);
        var trial = new double[3];
        for (long step = 0; step < (long)n * n; step++)
        {
            double m = Max(load);
            int hi = load[0] == m ? 0 : load[1] == m ? 1 : 2;
            double bm = m, bs = Sq(load);
            int bestI = -1, bestO = 0, bestJ = -1;
            for (int i = 0; i < n; i++)
            {
                if ((opt[i] == hi) == bi[i]) continue;                   // ne charge pas la phase la plus chargée
                for (int o = 0; o < 3; o++)
                {
                    if (o == opt[i]) continue;
                    Array.Copy(load, trial, 3);
                    Add(trial, opt[i], bi[i], ib[i], -1);
                    Add(trial, o, bi[i], ib[i], 1);
                    double tm = Max(trial), ts = Sq(trial);
                    if (Better(tm, ts, bm, bs)) { bm = tm; bs = ts; bestI = i; bestO = o; bestJ = -1; }
                }
                for (int j = 0; j < n; j++)
                {
                    if (j == i || bi[j] != bi[i] || opt[j] == opt[i]) continue;
                    Array.Copy(load, trial, 3);
                    Add(trial, opt[i], bi[i], ib[i], -1);
                    Add(trial, opt[j], bi[j], ib[j], -1);
                    Add(trial, opt[j], bi[i], ib[i], 1);
                    Add(trial, opt[i], bi[j], ib[j], 1);
                    double tm = Max(trial), ts = Sq(trial);
                    if (Better(tm, ts, bm, bs)) { bm = tm; bs = ts; bestI = i; bestO = opt[j]; bestJ = j; }
                }
            }
            if (bestI < 0) break;
            if (bestJ >= 0)
            {
                Add(load, opt[bestJ], bi[bestJ], ib[bestJ], -1);
                Add(load, opt[bestI], bi[bestJ], ib[bestJ], 1);
                opt[bestJ] = opt[bestI];
            }
            Add(load, opt[bestI], bi[bestI], ib[bestI], -1);
            Add(load, bestO, bi[bestI], ib[bestI], 1);
            opt[bestI] = bestO;
        }
        return opt;
    }
}
