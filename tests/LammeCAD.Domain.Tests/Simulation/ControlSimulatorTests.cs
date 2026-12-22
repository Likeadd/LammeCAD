using FluentAssertions;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Simulation;
using LammeCAD.Domain.Symbols;
using Xunit;

namespace LammeCAD.Domain.Tests.Simulation;

/// <summary>
/// Simulation de la commande, golden : marche/arrêt avec auto-maintien, verrouillage mutuel, oscillation, court-circuit, moteur côté puissance.
/// Chaque schéma est vertical : rail L (y = 0) en haut, rail N (y = 100) en bas, branches en x = 0, 20, 40…
/// </summary>
public class ControlSimulatorTests
{
    private static readonly EntityId Folio = EntityId.New();

    private static SymbolDefinition Two(string key, SymbolRole role, string a, string b) => new()
    {
        Key = key, Role = role,
        Primitives = ValueList.Of(new SymbolPrimitive { Kind = PrimitiveKind.Rect, Points = ValueList.Of(new Point2(-2, -2), new Point2(2, 2)) }),
        ConnectionPoints = ValueList.Of(new ConnectionPoint { Id = a, Label = a, Position = new Point2(0, -5) }, new ConnectionPoint { Id = b, Label = b, Position = new Point2(0, 5) }),
    };

    internal static readonly InMemorySymbolCatalog Catalog = new(new[]
    {
        Two("pb_no", SymbolRole.ContactNo, "13", "14"),
        Two("pb_nc", SymbolRole.ContactNc, "11", "12"),
        Two("no", SymbolRole.ContactNo, "13", "14"),
        Two("nc", SymbolRole.ContactNc, "21", "22"),
        Two("no_timed", SymbolRole.ContactNo, "17", "18"),
        Two("coil", SymbolRole.Coil, "A1", "A2"),
        Two("coil_delay_on", SymbolRole.Coil, "A1", "A2"),
        Two("lamp", SymbolRole.Indicator, "X1", "X2"),
        Two("pole", SymbolRole.PowerContact, "1", "2"),
        Two("breaker", SymbolRole.Protection, "1", "2"),
        Two("motor", SymbolRole.Motor, "U", "V"),
    });

    internal static SymbolInstance S(string key, string tag, double x, double y) =>
        new() { Id = EntityId.New(), FolioId = Folio, SymbolKey = key, Tag = tag, Position = new Point2(x, y) };

    internal static Wire W(params (double X, double Y)[] pts) => new() { Id = EntityId.New(), FolioId = Folio, Points = pts.Select(p => new Point2(p.X, p.Y)).ToValueList() };

    internal static Wire Rail(string number, double y, double x0 = -10, double x1 = 200) =>
        new() { Id = EntityId.New(), FolioId = Folio, Points = ValueList.Of(new Point2(x0, y), new Point2(x1, y)), Number = number, NumberLocked = true };

    internal static (ControlSimulator Sim, List<FolioEntity> All) Build(params FolioEntity[] es)
    {
        var all = new List<FolioEntity>(es);
        var pot = new PotentialEngine(Catalog).Compute(all);
        return (new ControlSimulator(all, Catalog, pot), all);
    }

    /// <summary>Branche verticale en x : éléments empilés de y = 10 à 90 (pas 20), reliés par des fils, du rail L au rail N.</summary>
    internal static List<FolioEntity> Branch(double x, params (string Key, string Tag)[] items)
    {
        var list = new List<FolioEntity>();
        double y = 0;
        for (int i = 0; i < items.Length; i++)
        {
            double cy = 15 + i * 20;
            list.Add(W((x, y), (x, cy - 5)));
            list.Add(S(items[i].Key, items[i].Tag, x, cy));
            y = cy + 5;
        }
        list.Add(W((x, y), (x, 100)));
        return list;
    }

    private static HashSet<string> Set(params string[] s) => new(s, StringComparer.Ordinal);

    [Fact]
    public void Start_stop_with_self_hold()
    {
        // L — S0 (NF) — S1 (NO) — KM1 bobine — N ; KM1 13-14 en parallèle de S1 ; voyant H1 par un NO de KM1
        var es = new List<FolioEntity> { Rail("L", 0), Rail("N", 100) };
        es.AddRange(Branch(0, ("pb_nc", "S0"), ("pb_no", "S1"), ("coil", "KM1")));
        // auto-maintien : KM1 13-14 entre (0,30) et (0,50), décalé en x = 10
        es.Add(W((0, 30), (10, 30), (10, 35)));
        es.Add(S("no", "KM1", 10, 40));
        es.Add(W((10, 45), (10, 50), (0, 50)));
        es.AddRange(Branch(40, ("no", "KM1"), ("lamp", "H1")));
        var (sim, all) = Build(es.ToArray());

        sim.ManualDevices.Keys.Should().BeEquivalentTo("S0", "S1");
        sim.Solve(Set()).EnergizedDevices.Should().BeEmpty();
        var on = sim.Solve(Set("S1"));
        on.EnergizedDevices.Should().Equal("KM1");
        on.PoweredSymbols.Should().Contain(all.OfType<SymbolInstance>().Single(s => s.Tag == "H1").Id, "le contact du même repère suit la bobine");
        on.Oscillating.Should().BeFalse();

        sim.Solve(Set()).EnergizedDevices.Should().BeEmpty("sans état de départ, le solveur part du repos");
        sim.Solve(Set("S1", "S0")).EnergizedDevices.Should().BeEmpty("S0 actionné coupe la branche");
    }

    [Fact]
    public void Self_hold_survives_release_when_started_from_the_energized_state()
    {
        var es = new List<FolioEntity> { Rail("L", 0), Rail("N", 100) };
        es.AddRange(Branch(0, ("pb_nc", "S0"), ("pb_no", "S1"), ("coil", "KM1")));
        es.Add(W((0, 30), (10, 30), (10, 35)));
        es.Add(S("no", "KM1", 10, 40));
        es.Add(W((10, 45), (10, 50), (0, 50)));
        var (sim, _) = Build(es.ToArray());
        sim.Solve(Set(), null, Set("KM1")).EnergizedDevices.Should().Equal("KM1");
        sim.Solve(Set("S0"), null, Set("KM1")).EnergizedDevices.Should().BeEmpty();
    }

    [Fact]
    public void Interlock_prevents_both_contactors()
    {
        var es = new List<FolioEntity> { Rail("L", 0), Rail("N", 100) };
        es.AddRange(Branch(0, ("pb_no", "S1"), ("nc", "KM2"), ("coil", "KM1")));
        es.AddRange(Branch(40, ("pb_no", "S2"), ("nc", "KM1"), ("coil", "KM2")));
        var (sim, _) = Build(es.ToArray());
        sim.Solve(Set("S1")).EnergizedDevices.Should().Equal("KM1");
        sim.Solve(Set("S1", "S2"), null, Set("KM1")).EnergizedDevices.Should().Equal(new[] { "KM1" }, "le NF de KM1 bloque KM2");
        sim.Solve(Set("S2"), null, Set("KM1")).EnergizedDevices.Should().Equal(new[] { "KM2" }, "KM1 retombe, son NF se referme, KM2 monte");
    }

    [Fact]
    public void A_relay_cutting_its_own_coil_oscillates()
    {
        var es = new List<FolioEntity> { Rail("L", 0), Rail("N", 100) };
        es.AddRange(Branch(0, ("nc", "KA1"), ("coil", "KA1")));
        var (sim, _) = Build(es.ToArray());
        var st = sim.Solve(Set());
        st.Oscillating.Should().BeTrue();
    }

    [Fact]
    public void Closing_a_switch_between_phase_and_neutral_is_a_short_circuit()
    {
        var es = new List<FolioEntity> { Rail("L", 0), Rail("N", 100) };
        es.AddRange(Branch(0, ("pb_no", "S9")));
        var (sim, _) = Build(es.ToArray());
        sim.Solve(Set()).Shorts.Should().BeEmpty();
        var st = sim.Solve(Set("S9"));
        st.Shorts.Should().ContainSingle().Which.Names.Should().Equal("L", "N");
        st.LiveWires.Should().BeEmpty("potentiel en défaut : pas affiché sous tension");
    }

    [Fact]
    public void Motor_runs_only_behind_an_armed_breaker_and_a_closed_contactor()
    {
        var es = new List<FolioEntity> { Rail("L1", 0), Rail("L2", 100) };
        es.AddRange(Branch(0, ("breaker", "Q1"), ("pole", "KM1"), ("motor", "M1")));
        es.AddRange(Branch(60, ("pb_no", "S1"), ("coil", "KM1")));
        var (sim, all) = Build(es.ToArray());
        var m1 = all.OfType<SymbolInstance>().Single(s => s.Tag == "M1").Id;
        sim.Solve(Set()).PoweredSymbols.Should().NotContain(m1);
        sim.Solve(Set("S1")).PoweredSymbols.Should().Contain(m1, "deux phases sur le moteur, contacteur fermé");
    }

    [Fact]
    public void Contact_numbering_gives_switch_kinds()
    {
        var co = new SymbolDefinition
        {
            Key = "co", Role = SymbolRole.ContactCo,
            ConnectionPoints = ValueList.Of(new ConnectionPoint { Id = "11", Label = "11" }, new ConnectionPoint { Id = "12", Label = "12" }, new ConnectionPoint { Id = "14", Label = "14" }),
        };
        ControlSimulator.Paths(co).Should().BeEquivalentTo(new[]
        {
            new SwitchPath("11", "12", SwitchKind.NormallyClosed, false), new SwitchPath("11", "14", SwitchKind.NormallyOpen, false),
        });
        ControlSimulator.Paths(Catalog.Find("no_timed")!).Should().ContainSingle().Which.Should().Be(new SwitchPath("17", "18", SwitchKind.NormallyOpen, true));
        ControlSimulator.Paths(Catalog.Find("breaker")!).Should().ContainSingle().Which.Kind.Should().Be(SwitchKind.Always);
    }

    private static SymbolDefinition Def(string key, SymbolRole role, params string[] pins) => new()
    {
        Key = key, Role = role,
        Primitives = ValueList.Of(new SymbolPrimitive { Kind = PrimitiveKind.Rect, Points = ValueList.Of(new Point2(-2, -2), new Point2(2, 2)) }),
        ConnectionPoints = pins.Select((p, i) => new ConnectionPoint { Id = p, Label = p, Position = new Point2(i * 10, 0), Type = p == "PE" ? PinType.Earth : PinType.Any }).ToValueList(),
    };

    private static string PathsOf(SymbolDefinition d) => string.Join(" ", ControlSimulator.Paths(d).Select(p => $"{p.PinA}-{p.PinB}:{p.Kind}"));

    [Fact]
    public void Poles_follow_terminal_names_and_shunt_devices_do_not_conduct()
    {
        PathsOf(Def("ansi.breaker", SymbolRole.Protection, "L1", "L2", "L3", "T1", "T2", "T3")).Should().Be("L1-T1:Always L2-T2:Always L3-T3:Always");
        PathsOf(Def("ansi.breaker4", SymbolRole.Protection, "L1", "L2", "L3", "N", "T1", "T2", "T3", "NT")).Should().EndWith("N-NT:Always");
        PathsOf(Def("starter", SymbolRole.PowerContact, "L1", "L2", "L3", "T1", "T2", "T3", "A1", "A2")).Should().Be("L1-T1:NormallyOpen L2-T2:NormallyOpen L3-T3:NormallyOpen");
        PathsOf(Def("iec.breaker", SymbolRole.Protection, "1", "2", "3", "4", "5", "6")).Should().Be("1-2:Always 3-4:Always 5-6:Always");
        PathsOf(Def("surge_arrester3p", SymbolRole.Protection, "L1", "L2", "L3", "PE")).Should().BeEmpty();
        PathsOf(Def("shunt_release", SymbolRole.Protection, "C1", "C2")).Should().BeEmpty();
        PathsOf(Def("changeover", SymbolRole.Protection, "I", "II", "O")).Should().Be("I-O:Always", "les deux sources ne sont jamais réunies");
        ControlSimulator.Paths(Def("overload", SymbolRole.Protection, "95", "96", "97", "98")).Should().Equal(
            new SwitchPath("95", "96", SwitchKind.NormallyClosed, false), new SwitchPath("97", "98", SwitchKind.NormallyOpen, false));
    }

    [Theory]
    [InlineData(3, true)]
    [InlineData(2, false)]
    public void Three_phase_motor_behind_an_ansi_breaker_needs_its_three_phases(int phases, bool runs)
    {
        var catalog = new InMemorySymbolCatalog(new[]
        {
            Def("ansi.breaker", SymbolRole.Protection, "L1", "L2", "L3", "T1", "T2", "T3"),
            Def("motor3", SymbolRole.Motor, "U", "V", "W"),
        });
        var motor = S("motor3", "M1", 30, 50);
        var es = new List<FolioEntity> { S("ansi.breaker", "Q1", 0, 0), motor };
        for (int i = 0; i < 3; i++)
        {
            if (i < phases) es.Add(new Wire { Id = EntityId.New(), FolioId = Folio, Points = ValueList.Of(new Point2(i * 10, -20), new Point2(i * 10, 0)), Number = "L" + (i + 1), NumberLocked = true });
            es.Add(W((30 + i * 10, 0), (30 + i * 10, 50)));
        }
        var st = new ControlSimulator(es, catalog, new PotentialEngine(catalog).Compute(es)).Solve(Set());
        st.Shorts.Should().BeEmpty("les pôles du disjoncteur ne relient pas les phases entre elles");
        st.PoweredSymbols.Contains(motor.Id).Should().Be(runs);
    }
}
