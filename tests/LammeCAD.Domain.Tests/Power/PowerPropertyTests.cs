using FsCheck;
using FsCheck.Xunit;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Power;
using static LammeCAD.Domain.Tests.Power.PowerKit;
using Random = System.Random;

namespace LammeCAD.Domain.Tests.Power;

/// <summary>Propriétés FsCheck : tout l'aléa découle de la graine (rejouer avec <c>new Random(graine)</c>).</summary>
public class PowerPropertyTests
{
    private static List<Entity> Shuffle(List<Entity> es, Random r) => es.OrderBy(_ => r.Next()).ToList();

    [Property(MaxTest = 200)]
    public Property Balance_plan_and_table_are_deterministic_and_order_independent(DoNotSize<int> graine)
    {
        var r = new Random(graine.Item);
        var es = Scenario(r);
        var report = PowerBalance.Compute(es);
        var plan = PhaseBalancer.Plan(es);
        var table = CircuitTable.Build(es);
        bool ok = true;
        foreach (var perm in new[] { es, Shuffle(es, r), es.AsEnumerable().Reverse().ToList() })
            ok &= report == PowerBalance.Compute(perm) && plan == PhaseBalancer.Plan(perm) && table == CircuitTable.Build(perm);
        return ok.Label($"graine {graine.Item}");
    }

    [Property(MaxTest = 200)]
    public Property Phase_sums_match_circuit_contributions_and_results_are_finite(DoNotSize<int> graine)
    {
        var r = new Random(graine.Item);
        var es = Scenario(r);
        var rep = PowerBalance.Compute(es);
        var errs = new List<string>();
        foreach (var b in rep.Boards)
        {
            var cs = rep.Circuits.Where(c => c.Board == b.Board).ToList();
            double expected = cs.Sum(c => c.Currents.Total + c.UnassignedCurrent);
            double got = (b.Currents.Total + b.UnassignedCurrent) / b.Ks;
            if (Math.Abs(expected - got) > 1e-6 * Math.Max(1, expected)) errs.Add($"courants {b.Board} : {got} ≠ {expected}");
            if (Math.Abs((b.DemandPower / b.Ks) - cs.Sum(c => c.UsedPower)) > 1e-6 * Math.Max(1, b.UsedPower)) errs.Add("puissance");
            if (b.DesignCurrent != b.Currents.Max) errs.Add("Ib tableau");
        }
        foreach (var c in rep.Circuits)
            if (!new[] { c.InstalledPower, c.UsedPower, c.ReactivePower, c.ApparentPower, c.DesignCurrent, c.Currents.Total, c.UnassignedCurrent }.All(double.IsFinite))
                errs.Add($"non fini {c.Circuit}");
        return (errs.Count == 0).Label($"graine {graine.Item} : {string.Join(", ", errs)}");
    }

    [Property(MaxTest = 200)]
    public Property Balancing_is_idempotent_keeps_locks_and_assigns_everything(DoNotSize<int> graine)
    {
        var r = new Random(graine.Item);
        var es = Scenario(r);
        bool all = r.Next(2) == 0;
        var after = PhaseBalancer.Plan(es, all).ApplyTo(es).ToList();
        var errs = new List<string>();
        if (!PhaseBalancer.Plan(after, all).IsEmpty) errs.Add("non idempotent");
        var before = es.OfType<Circuit>().ToDictionary(c => c.Id);
        var boards = after.OfType<Board>().ToDictionary(b => b.Id);
        foreach (var c in after.OfType<Circuit>())
        {
            var b0 = before[c.Id];
            if ((b0.PhasesLocked || b0.PhaseCount == 3) && c.Phases != b0.Phases) errs.Add("verrou ou tri déplacé");
            if (!all && b0.Phases != PhaseSet.None && c.Phases != b0.Phases) errs.Add("affectation existante déplacée");
            if (c.Error() != null && b0.Error() == null) errs.Add("circuit rendu invalide");
        }
        var rep = PowerBalance.Compute(after);
        foreach (var i in rep.Issues.Where(i => i.Kind == PowerIssueKind.PhaseUnassigned)) errs.Add($"non affecté {i.Subject}");
        return (errs.Count == 0).Label($"graine {graine.Item} : {string.Join(", ", errs)}");
    }

    /// <summary>Tableau tri : charge fixe (tri, verrouillés) et <paramref name="n"/> affectables mono/bi de 0,5 à 8 kW.</summary>
    private static (List<Entity> Es, Board Td) Board(Random r, int n)
    {
        var td = B("TD");
        var es = new List<Entity> { td };
        for (int i = 0; i < r.Next(0, 3); i++) es.Add(C(td, $"T{i}", r.Next(1, 20), n: 3));
        for (int i = 0; i < r.Next(0, 3); i++) es.Add(C(td, $"V{i}", r.Next(1, 8), ph: new[] { PhaseSet.L1, PhaseSet.L2, PhaseSet.L3 }[r.Next(3)], locked: true));
        for (int i = 0; i < n; i++) es.Add(C(td, $"C{i}", 0.5 + (r.Next(16) / 2.0), n: r.Next(4) == 0 ? 2 : 1));
        return (es, td);
    }

    /// <summary>Max des phases après équilibrage, et optimum par énumération exhaustive des 3ⁿ répartitions (ou LPT pur).</summary>
    private static (double Got, double Exhaustive, double Lpt) Compare(List<Entity> es, Board td, bool exhaustive)
    {
        var got = PowerBalance.Compute(PhaseBalancer.Plan(es).ApplyTo(es)).Board(td.Id)!.Currents.Max;
        var rep = PowerBalance.Compute(es);
        var fixedLoad = new double[3];
        var items = new List<(double Ib, bool Bi)>();
        foreach (var c in es.OfType<Circuit>())
        {
            var p = rep.Circuit(c.Id)!;
            if (c.PhaseCount == 3 || c.PhasesLocked) { fixedLoad[0] += p.Currents.L1; fixedLoad[1] += p.Currents.L2; fixedLoad[2] += p.Currents.L3; }
            else items.Add((p.DesignCurrent, c.PhaseCount == 2));
        }
        static void Put(double[] l, int o, (double Ib, bool Bi) it) { for (int p = 0; p < 3; p++) if (it.Bi ? p != o : p == o) l[p] += it.Ib; }
        double best = double.PositiveInfinity;
        if (exhaustive)
        {
            int total = (int)Math.Pow(3, items.Count);
            for (int code = 0; code < total; code++)
            {
                var l = (double[])fixedLoad.Clone();
                for (int i = 0, x = code; i < items.Count; i++, x /= 3) Put(l, x % 3, items[i]);
                best = Math.Min(best, l.Max());
            }
        }
        var g = (double[])fixedLoad.Clone();
        foreach (var it in items.OrderByDescending(x => x.Ib))
        {
            var order = new[] { 0, 1, 2 }.OrderBy(p => g[p]).ThenBy(p => p).ToArray();
            Put(g, it.Bi ? order[2] : order[0], it);
        }
        return (got, best, g.Max());
    }

    [Property(MaxTest = 100)]
    public Property Balancer_matches_the_exhaustive_optimum_up_to_10_circuits(DoNotSize<int> graine)
    {
        var r = new Random(graine.Item);
        var (es, td) = Board(r, r.Next(1, 11));
        var (got, opt, _) = Compare(es, td, exhaustive: true);
        return (got <= opt + 1e-9).Label($"graine {graine.Item} : {got} > optimum {opt}");
    }

    [Property(MaxTest = 50)]
    public Property Local_search_beyond_12_circuits_is_never_worse_than_lpt(DoNotSize<int> graine)
    {
        var r = new Random(graine.Item);
        var (es, td) = Board(r, r.Next(13, 40));
        var (got, _, lpt) = Compare(es, td, exhaustive: false);
        return (got <= lpt + 1e-9).Label($"graine {graine.Item} : {got} > LPT {lpt}");
    }
}
