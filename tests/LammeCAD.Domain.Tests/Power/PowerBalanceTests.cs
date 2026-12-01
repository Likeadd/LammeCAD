using FluentAssertions;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Power;
using Xunit;
using static LammeCAD.Domain.Tests.Power.PowerKit;

namespace LammeCAD.Domain.Tests.Power;

public class PowerBalanceTests
{
    private const double Tol = 1e-9;
    private static readonly double Sqrt3 = Math.Sqrt(3);

    [Fact]
    public void Golden_td_circuit_values_follow_the_formulas()
    {
        var (es, td, c) = GoldenTd();
        var r = PowerBalance.Compute(es);
        CircuitPower P(string tag) => r.Circuit(c[tag].Id)!;

        P("C1").DesignCurrent.Should().BeApproximately(1200.0 / 230, Tol);
        P("C3").UsedPower.Should().BeApproximately(1.84, Tol);
        P("C3").DesignCurrent.Should().BeApproximately(8, Tol);
        // valeurs calculées à la main (revue P7, m4), indépendantes des formules du code ; tolérance = arrondi des littéraux
        P("M1").InstalledPower.Should().BeApproximately(8.3333, 1e-4);
        P("M1").UsedPower.Should().BeApproximately(6.25, 1e-9);
        P("M1").ApparentPower.Should().BeApproximately(7.3529, 1e-4);
        P("M1").ReactivePower.Should().BeApproximately(3.8734, 1e-4);
        P("M1").DesignCurrent.Should().BeApproximately(10.613, 1e-3);
        P("M1").Currents.Should().Be(new PhaseValues(P("M1").DesignCurrent, P("M1").DesignCurrent, P("M1").DesignCurrent));
        P("M2").UsedPower.Should().BeApproximately(4.7059, 1e-4);
        P("M2").ApparentPower.Should().BeApproximately(5.8824, 1e-4);
        P("M2").ReactivePower.Should().BeApproximately(3.5294, 1e-4);
        P("M2").DesignCurrent.Should().BeApproximately(8.490, 1e-3);
        P("C12").DesignCurrent.Should().BeApproximately(12.990, 1e-3);
        P("C8").Currents.L1.Should().BeApproximately(3000.0 / 230, Tol);
        P("C1").UnassignedCurrent.Should().BeApproximately(1200.0 / 230, Tol, "pas encore de phase");
        r.Circuits.Select(x => x.Circuit).Should().Equal(new[] { "C1", "C2", "C3", "C4", "C5", "C6", "C7", "C8", "C9", "C12", "M1", "M2" }.Select(t => c[t].Id),
            "ordre canonique : repère naturel");

        var board = r.Board(td.Id)!;
        board.UsedPower.Should().BeApproximately(36.1719, 1e-4);
        board.DemandPower.Should().BeApproximately(28.9375, 1e-4);
        board.ReactivePower.Should().BeApproximately(5.9222, 1e-4);
        board.ApparentPower.Should().BeApproximately(29.537, 1e-3);
        board.PowerFactor.Should().BeApproximately(0.9797, 1e-4);
        r.Issues.Where(i => i.Kind == PowerIssueKind.PhaseUnassigned).Should().HaveCount(7);
        r.Issues.Should().ContainSingle(i => i.Kind == PowerIssueKind.ProvisionalCurrent && i.Subject == td.Id);
        r.Issues.Should().NotContain(i => i.Kind == PowerIssueKind.PhaseImbalance, "pas de déséquilibre annoncé tant que des phases manquent");
    }

    [Fact]
    public void Golden_td_balancing_assigns_expected_phases_and_balances_within_one_percent()
    {
        var (es, td, c) = GoldenTd();
        var plan = PhaseBalancer.Plan(es);
        // charge fixe : tri (≈ 32,09 A par phase) + C8 (L1, 13,04 A) + C9 (L2, 10 A) ; affectables C7 10,87, C6 8,70, C3 8, C4 6,4,
        // C1 5,22, C5 4,8, C2 3,48. Max minimal = tri + 23,91 A (LPT l'atteint aussi : L1 55,01 / L2 56,01 / L3 55,76) ; à max égal,
        // l'optimum exact retient la répartition la plus resserrée (Σ carrés minimale) : L1 + C7 = 56,01, L2 + C3 + C1 = 55,31,
        // L3 + C6 + C4 + C5 + C2 = 55,47 (écarts à la moyenne 55,59 : 0,41 / −0,28 / −0,13 contre 0,41 / −0,58 / 0,17 pour LPT).
        var expected = new Dictionary<string, PhaseSet>
        {
            ["C7"] = PhaseSet.L1, ["C3"] = PhaseSet.L2, ["C1"] = PhaseSet.L2, ["C6"] = PhaseSet.L3,
            ["C4"] = PhaseSet.L3, ["C5"] = PhaseSet.L3, ["C2"] = PhaseSet.L3,
        };
        plan.Changes.Should().HaveCount(7);
        plan.Changes.ToDictionary(ch => es.OfType<Circuit>().Single(x => x.Id == ch.Circuit).Tag, ch => ch.New).Should().Equal(expected);
        plan.Changes.Select(x => x.Circuit.Value).Should().BeInAscendingOrder();

        var after = plan.ApplyTo(es).ToList();
        PhaseBalancer.Plan(after).IsEmpty.Should().BeTrue("idempotent");
        var r = PowerBalance.Compute(after);
        var b = r.Board(td.Id)!;
        double tri = (9000 / (Sqrt3 * 400)) + (7.5 / 0.9 * 0.75 / 0.85 * 1000 / (Sqrt3 * 400)) + (4 / 0.85 / 0.8 * 1000 / (Sqrt3 * 400));
        b.Currents.L1.Should().BeApproximately(0.8 * (tri + (3000.0 / 230) + (2500.0 / 230)), 1e-9);
        b.Currents.L2.Should().BeApproximately(0.8 * (tri + 10 + 8 + (1200.0 / 230)), 1e-9);
        b.Currents.L3.Should().BeApproximately(0.8 * (tri + (2000.0 / 230) + 6.4 + 4.8 + (800.0 / 230)), 1e-9);
        // littéraux calculés à la main : 0,8 × 56,0070 ; 0,8 × 55,3113 ; 0,8 × 55,4679 ; moyenne 44,4763
        b.Currents.L1.Should().BeApproximately(44.806, 1e-3);
        b.Currents.L2.Should().BeApproximately(44.249, 1e-3);
        b.Currents.L3.Should().BeApproximately(44.374, 1e-3);
        b.Imbalance.Should().BeApproximately(0.740, 1e-3, "même max que LPT (revue : 0,74 %)");
        b.UnassignedCurrent.Should().Be(0);
        b.DesignCurrent.Should().Be(b.Currents.Max);
        b.Imbalance.Should().BeApproximately((b.Currents.Max - b.Currents.Average) / b.Currents.Average * 100, 1e-12).And.BeLessThan(1);
        r.Issues.Should().BeEmpty();
    }

    [Fact]
    public void Locked_and_three_phase_circuits_are_never_moved_and_assigned_can_be_kept()
    {
        var (es, _, c) = GoldenTd();
        es[es.IndexOf(c["C1"])] = c["C1"] with { Phases = PhaseSet.L3 };
        var plan = PhaseBalancer.Plan(es);
        plan.Changes.Select(x => x.Circuit).Should().NotContain(new[] { c["C8"].Id, c["C9"].Id, c["M1"].Id, c["M2"].Id, c["C12"].Id });
        var keep = PhaseBalancer.Plan(es, rebalanceAssigned: false);
        keep.Changes.Select(x => x.Circuit).Should().NotContain(c["C1"].Id).And.HaveCount(6);
        PhaseBalancer.Plan(keep.ApplyTo(es), rebalanceAssigned: false).IsEmpty.Should().BeTrue();
    }

    [Fact]
    public void Imbalance_and_overloads_are_reported_with_a_configurable_threshold()
    {
        var td = B("TD", rated: 20);
        var es = new List<Entity> { td, C(td, "A", 4.6, ph: PhaseSet.L1, rating: 16), C(td, "B", 1.15, ph: PhaseSet.L2) };
        // L1 = 20 A, L2 = 5 A, L3 = 0 → moyenne 8,33, déséquilibre 140 %
        var r = PowerBalance.Compute(es);
        r.Board(td.Id)!.Imbalance.Should().BeApproximately((20 - (25.0 / 3)) / (25.0 / 3) * 100, 1e-9);
        r.Issues.Select(i => i.Kind).Should().Equal(PowerIssueKind.CircuitOverload, PowerIssueKind.PhaseImbalance);
        PowerBalance.Compute(es, new PowerOptions(200)).Issues.Select(i => i.Kind).Should().Equal(PowerIssueKind.CircuitOverload);
        var heavy = es.Append(C(td, "D", 2.3, ph: PhaseSet.L1)).ToList();
        PowerBalance.Compute(heavy, new PowerOptions(500)).Issues.Select(i => i.Kind).Should().Contain(PowerIssueKind.BoardOverload);
        FluentActions.Invoking(() => PowerBalance.Compute(es, new PowerOptions(double.NaN))).Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Imposed_current_replaces_the_computed_current()
    {
        var td = B("TD");
        var mono = C(td, "A", 10, pf: 0.8, imposed: 12, ph: PhaseSet.L1);
        var tri = C(td, "T", 10, n: 3, pf: 0.8, imposed: 30);
        var bi = C(td, "B", 4, n: 2, ph: PhaseSet.L1 | PhaseSet.L3);
        var r = PowerBalance.Compute(new Entity[] { td, mono, tri, bi });
        var a = r.Circuit(mono.Id)!;
        a.DesignCurrent.Should().Be(12);
        a.ApparentPower.Should().BeApproximately(12 * 230 / 1000.0, Tol);
        a.UsedPower.Should().BeApproximately(12 * 230 / 1000.0 * 0.8, Tol);
        a.InstalledPower.Should().Be(10, "puissance installée inchangée");
        r.Circuit(tri.Id)!.ApparentPower.Should().BeApproximately(30 * Sqrt3 * 400 / 1000, Tol);
        var b = r.Circuit(bi.Id)!;
        b.DesignCurrent.Should().BeApproximately(4000.0 / 400, Tol, "biphasé : S / U");
        b.Currents.Should().Be(new PhaseValues(10, 0, 10));
    }

    [Fact]
    public void Feeder_takes_the_downstream_board_demand_and_phase_currents()
    {
        var tgbt = B("TGBT", ks: 0.9);
        var q1 = C(tgbt, "Q1", 5, n: 3);                                      // puissance ignorée : alimente TD1
        var td1 = B("TD1", ks: 0.5, supply: q1.Id);
        var a = C(td1, "A", 2.3, ph: PhaseSet.L1);
        var b = C(td1, "B", 4.6, ph: PhaseSet.L2, pf: 0.5);
        var q2 = C(tgbt, "Q2", 2.3, ph: PhaseSet.L3);
        var es = new List<Entity> { q2, b, td1, a, q1, tgbt };
        var r = PowerBalance.Compute(es);
        var d = r.Board(td1.Id)!;
        d.Currents.Should().Be(new PhaseValues(0.5 * 10, 0.5 * 40, 0));
        var f = r.Circuit(q1.Id)!;
        f.FeedsBoards.Should().Equal(td1.Id);
        f.Currents.Should().Be(d.Currents);
        f.DesignCurrent.Should().Be(20);
        f.UsedPower.Should().Be(d.DemandPower);
        f.InstalledPower.Should().Be(d.InstalledPower);
        f.ApparentPower.Should().BeApproximately(Math.Sqrt((d.DemandPower * d.DemandPower) + (d.ReactivePower * d.ReactivePower)), Tol);
        var t = r.Board(tgbt.Id)!;
        t.Currents.Should().Be(new PhaseValues(0.9 * 5, 0.9 * 20, 0.9 * 10));
        r.Issues.Should().ContainSingle(i => i.Kind == PowerIssueKind.FeederLoadIgnored && i.Subject == q1.Id);

        // départ mono d'un sous-tableau : Ib = S / V
        var mono = q1 with { PhaseCount = 1, Phases = PhaseSet.L1, Load = q1.Load with { Power = 0 } };
        var rm = PowerBalance.Compute(es.Select(e => e.Id == q1.Id ? mono : e));
        rm.Circuit(q1.Id)!.DesignCurrent.Should().BeApproximately(d.ApparentPower * 1000 / 230, Tol);
        rm.Circuit(q1.Id)!.Currents.L1.Should().Be(rm.Circuit(q1.Id)!.DesignCurrent);
        rm.Issues.Should().NotContain(i => i.Kind == PowerIssueKind.FeederLoadIgnored);
    }

    [Fact]
    public void Supply_cycles_and_dangling_links_are_reported_not_thrown()
    {
        var x = B("X");
        var y = B("Y");
        var cx = C(x, "CX", 1, ph: PhaseSet.L1);
        var cy = C(y, "CY", 1, ph: PhaseSet.L1);
        var self = B("S");
        var cs = C(self, "CS", 1, ph: PhaseSet.L1);
        var es = new List<Entity>
        {
            x with { SupplyCircuit = cy.Id }, y with { SupplyCircuit = cx.Id }, cx, cy, self with { SupplyCircuit = cs.Id }, cs,
            B("Z", supply: EntityId.New()), C(x, "CX", 1, ph: PhaseSet.L2) with { LoadRef = EntityId.New() },
            new Circuit { Id = EntityId.New(), BoardId = EntityId.New(), Tag = "orphelin" },
            x with { Id = EntityId.New(), Ks = 0 }, cx with { Id = EntityId.New(), PhaseCount = 4 },
        };
        var r = PowerBalance.Compute(es);
        r.Issues.Count(i => i.Kind == PowerIssueKind.SupplyCycle).Should().Be(3);
        r.Issues.Select(i => i.Kind).Should().Contain(new[] { PowerIssueKind.MissingSupplyCircuit, PowerIssueKind.MissingLoadRef, PowerIssueKind.MissingBoard,
            PowerIssueKind.InvalidBoard, PowerIssueKind.InvalidCircuit, PowerIssueKind.DuplicateCircuitTag });
        r.Circuit(cx.Id)!.FeedsBoards.Should().BeEmpty("lien de boucle ignoré");
        r.Circuit(cx.Id)!.DesignCurrent.Should().BeApproximately(1000.0 / 230, Tol);
        r.Boards.Should().HaveCount(4);
    }

    [Fact]
    public void Single_phase_board_counts_unassigned_on_L1_and_flags_mismatches()
    {
        var m = B("M", phases: 1);
        var a = C(m, "A", 2.3);
        var t = C(m, "T", 3, n: 3);
        var r = PowerBalance.Compute(new Entity[] { m, a, t });
        r.Circuit(a.Id)!.Currents.L1.Should().BeApproximately(10, Tol);
        r.Board(m.Id)!.Imbalance.Should().Be(0);
        r.Issues.Should().ContainSingle(i => i.Kind == PowerIssueKind.PhaseMismatch && i.Subject == t.Id);
        PhaseBalancer.Plan(new Entity[] { m, a, t }).Changes.Should().ContainSingle(c => c.Circuit == a.Id && c.New == PhaseSet.L1);
    }

    [Fact]
    public void Natural_order_compares_numbers_by_value()
    {
        var tags = new[] { "C10", "C2", "C1", "D1", "C02", "", "C2a", "C" };
        tags.Order(Comparer<string>.Create(PowerBalance.CompareNatural)).Should().Equal("", "C", "C1", "C2", "C2a", "C02", "C10", "D1");
        PowerBalance.CompareNatural("A", "A").Should().Be(0);
        PowerBalance.CompareNatural(null, "").Should().Be(0);
    }

    [Fact]
    public void Duplicate_ids_throw_and_empty_input_gives_empty_report()
    {
        var td = B("TD");
        FluentActions.Invoking(() => PowerBalance.Compute(new Entity[] { td, td })).Should().Throw<ArgumentException>();
        PowerBalance.Compute(Array.Empty<Entity>()).Should().Be(new PowerReport(default, default, default));
    }

    [Fact]
    public void Unassigned_circuits_count_as_a_majorant_on_every_phase_up_to_the_supply_feeder()
    {
        // sonde P2 de la revue : TGBT → Q1 (tri, In 10 A) → TD (63 A) portant 3 × 9,2 kW mono (40 A) sans phase
        var tgbt = B("TGBT");
        var q1 = C(tgbt, "Q1", 0, n: 3, rating: 10);
        var td = B("TD", rated: 63, supply: q1.Id);
        var es = new List<Entity> { tgbt, q1, td, C(td, "A", 9.2), C(td, "B", 9.2), C(td, "C", 9.2) };
        var r = PowerBalance.Compute(es);
        var d = r.Board(td.Id)!;
        d.Currents.L1.Should().BeApproximately(120, 1e-9);
        d.Currents.L2.Should().BeApproximately(120, 1e-9);
        d.Currents.L3.Should().BeApproximately(120, 1e-9);
        d.DesignCurrent.Should().BeApproximately(120, 1e-9, "pire cas : les trois circuits sur la même phase");
        d.UnassignedCurrent.Should().BeApproximately(120, 1e-9);
        r.Circuit(q1.Id)!.DesignCurrent.Should().BeApproximately(120, 1e-9);
        r.Board(tgbt.Id)!.DesignCurrent.Should().BeApproximately(120, 1e-9);
        r.Issues.Should().Contain(i => i.Kind == PowerIssueKind.BoardOverload && i.Subject == td.Id)
            .And.Contain(i => i.Kind == PowerIssueKind.CircuitOverload && i.Subject == q1.Id)
            .And.Contain(i => i.Kind == PowerIssueKind.ProvisionalCurrent && i.Subject == td.Id)
            .And.Contain(i => i.Kind == PowerIssueKind.ProvisionalCurrent && i.Subject == q1.Id)
            .And.Contain(i => i.Kind == PowerIssueKind.ProvisionalCurrent && i.Subject == tgbt.Id)
            .And.NotContain(i => i.Kind == PowerIssueKind.PhaseImbalance);

        // après équilibrage : 40 A par phase, plus rien de provisoire, Q1 toujours surchargé
        var after = PhaseBalancer.Plan(es).ApplyTo(es).ToList();
        var ra = PowerBalance.Compute(after);
        ra.Board(td.Id)!.Currents.Max.Should().BeApproximately(40, 1e-9);
        ra.Circuit(q1.Id)!.DesignCurrent.Should().BeApproximately(40, 1e-9);
        ra.Issues.Should().NotContain(i => i.Kind == PowerIssueKind.ProvisionalCurrent || i.Kind == PowerIssueKind.BoardOverload)
            .And.Contain(i => i.Kind == PowerIssueKind.CircuitOverload && i.Subject == q1.Id);

        // un seul circuit affecté : pas de fausse alerte de déséquilibre
        var partial = es.Select(e => e is Circuit { Tag: "A" } a ? a with { Phases = PhaseSet.L1 } : e).ToList();
        PowerBalance.Compute(partial).Issues.Should().NotContain(i => i.Kind == PowerIssueKind.PhaseImbalance);
    }

    [Fact]
    public void Feeder_current_is_brought_back_to_the_upstream_voltage_and_mismatches_are_flagged()
    {
        // sonde P1 : TGBT 400/230 V → Q1 (tri, In 20 A) → TD 230/133 V portant 10 kW tri
        var tgbt = B("TGBT");
        var q1 = C(tgbt, "Q1", 0, n: 3, rating: 20);
        var td = B("TD", supply: q1.Id) with { Voltage = 230, PhaseVoltage = 133 };
        var r = PowerBalance.Compute(new Entity[] { tgbt, q1, td, C(td, "H", 10, n: 3) });
        r.Board(td.Id)!.DesignCurrent.Should().BeApproximately(25.102, 1e-3);
        var f = r.Circuit(q1.Id)!;
        f.DesignCurrent.Should().BeApproximately(14.434, 1e-3, "10 000 / (√3 · 400)");
        f.Currents.L1.Should().BeApproximately(14.434, 1e-3);
        f.Currents.L3.Should().BeApproximately(14.434, 1e-3);
        r.Issues.Should().ContainSingle(i => i.Kind == PowerIssueKind.SupplyMismatch && i.Subject == td.Id)
            .And.NotContain(i => i.Kind == PowerIssueKind.CircuitOverload || i.Kind == PowerIssueKind.VoltageMismatch);

        // tableau monophasé 230 V sous départ tri : phase réelle inconnue → 10 000 / 230 sur chaque phase
        var m = B("M", phases: 1, supply: q1.Id);
        var rm = PowerBalance.Compute(new Entity[] { tgbt, q1, m, C(m, "X", 10) });
        rm.Circuit(q1.Id)!.Currents.Should().Match<PhaseValues>(v => Math.Abs(v.L1 - 43.478) < 1e-3 && v.L1 == v.L2 && v.L2 == v.L3);
        rm.Issues.Should().Contain(i => i.Kind == PowerIssueKind.SupplyMismatch && i.Subject == m.Id)
            .And.Contain(i => i.Kind == PowerIssueKind.CircuitOverload && i.Subject == q1.Id);

        // départ mono vers un tableau tri : Ib = S / V amont, incohérence signalée
        var qm = C(tgbt, "QM", 0, ph: PhaseSet.L1);
        var t3 = B("T3", supply: qm.Id);
        var rt = PowerBalance.Compute(new Entity[] { tgbt, qm, t3, C(t3, "H", 30, n: 3) });
        rt.Circuit(qm.Id)!.DesignCurrent.Should().BeApproximately(30000.0 / 230, 1e-9);
        rt.Issues.Should().Contain(i => i.Kind == PowerIssueKind.SupplyMismatch && i.Subject == t3.Id);

        // m2 : U et √3·V incohérents sur un tableau tri
        var bad = B("B") with { PhaseVoltage = 400 };
        PowerBalance.Compute(new Entity[] { bad }).Issues.Should().ContainSingle(i => i.Kind == PowerIssueKind.VoltageMismatch && i.Subject == bad.Id);
        PowerBalance.Compute(new Entity[] { B("OK") }).Issues.Should().BeEmpty("400 / 230 V cohérent à 2 % près");
    }

    private static List<Entity> Ratio(Board td, params double[] amps) =>
        amps.Select((a, i) => (Entity)C(td, $"C{i + 1}", a * 0.23)).Prepend(td).ToList();

    [Fact]
    public void Balancer_reaches_the_optimum_where_greedy_lpt_does_not()
    {
        // sonde P3 : 5-5-4-4-3-3-3 (× 4,6 A) ; LPT → 22,2 %, optimum {5,4} {5,4} {3,3,3} → 0 %
        var td = B("TD");
        var es = Ratio(td, 23, 23, 18.4, 18.4, 13.8, 13.8, 13.8);
        var plan = PhaseBalancer.Plan(es);
        var after = plan.ApplyTo(es).ToList();
        var r = PowerBalance.Compute(after);
        r.Board(td.Id)!.Imbalance.Should().BeLessThan(1e-6);
        r.Board(td.Id)!.Currents.Max.Should().BeApproximately(41.4, 1e-9);
        r.Issues.Should().BeEmpty();
        PhaseBalancer.Plan(after).IsEmpty.Should().BeTrue("idempotent");
        PhaseBalancer.Plan(Enumerable.Reverse(es).ToList()).Should().Be(plan, "invariant par permutation");

        // sonde Q : pire écart aléatoire [30,26,26,17,19,16,19] → optimum 52 / 49 / 52 A
        var q = Ratio(td, 30, 26, 26, 17, 19, 16, 19);
        PowerBalance.Compute(PhaseBalancer.Plan(q).ApplyTo(q)).Board(td.Id)!.Currents.Max.Should().BeApproximately(52, 1e-9);
    }

    [Fact]
    public void Local_search_beyond_the_exact_limit_improves_on_lpt()
    {
        // 14 affectables (> 12) : 5-5-4-4-3-3-3 deux fois ; optimum 82,8 A par phase
        var td = B("TD");
        var es = Ratio(td, 23, 23, 18.4, 18.4, 13.8, 13.8, 13.8, 23, 23, 18.4, 18.4, 13.8, 13.8, 13.8);
        var after = PhaseBalancer.Plan(es).ApplyTo(es).ToList();
        var b = PowerBalance.Compute(after).Board(td.Id)!;
        b.Currents.Max.Should().BeApproximately(82.8, 1e-9);
        PhaseBalancer.Plan(after).IsEmpty.Should().BeTrue();
    }

    [Fact]
    public void Report_lookups_are_indexed_and_reset_by_with()
    {
        var (es, td, c) = GoldenTd();
        var r = PowerBalance.Compute(es);
        r.Circuit(c["C1"].Id)!.Circuit.Should().Be(c["C1"].Id);
        r.Board(td.Id)!.Board.Should().Be(td.Id);
        r.Circuit(EntityId.New()).Should().BeNull();
        var empty = r with { Circuits = default, Boards = default };
        empty.Circuit(c["C1"].Id).Should().BeNull("index remis à zéro par with");
        empty.Board(td.Id).Should().BeNull();
        r.Should().Be(PowerBalance.Compute(es), "l'index ne participe pas à l'égalité");
        r.GetHashCode().Should().Be(PowerBalance.Compute(es).GetHashCode());
        var (boards, circuits, issues) = r;
        new PowerReport(boards, circuits, issues).Should().Be(r);
    }
}
