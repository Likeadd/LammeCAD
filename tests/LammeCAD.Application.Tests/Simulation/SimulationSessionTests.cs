using FluentAssertions;
using LammeCAD.Application.Simulation;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Symbols;
using Xunit;

namespace LammeCAD.Application.Tests.Simulation;

/// <summary>Séance de simulation : bouton à rappel, auto-maintien, temporisation travail, contacts sur un autre folio.</summary>
public class SimulationSessionTests
{
    private static readonly EntityId F1 = EntityId.New(), F2 = EntityId.New();

    private static SymbolDefinition Two(string key, SymbolRole role, string a, string b) => new()
    {
        Key = key, Role = role,
        Primitives = ValueList.Of(new SymbolPrimitive { Kind = PrimitiveKind.Rect, Points = ValueList.Of(new Point2(-2, -2), new Point2(2, 2)) }),
        ConnectionPoints = ValueList.Of(new ConnectionPoint { Id = a, Label = a, Position = new Point2(0, -5) }, new ConnectionPoint { Id = b, Label = b, Position = new Point2(0, 5) }),
    };

    private static readonly InMemorySymbolCatalog Catalog = new(new[]
    {
        Two("iec.ctrl.pb_no", SymbolRole.ContactNo, "13", "14"),
        Two("iec.ctrl.pb_nc", SymbolRole.ContactNc, "11", "12"),
        Two("iec.ctrl.switch_1p", SymbolRole.ContactNo, "1", "2"),
        Two("no", SymbolRole.ContactNo, "13", "14"),
        Two("no_timed", SymbolRole.ContactNo, "17", "18"),
        Two("iec.relay.coil_aux", SymbolRole.Coil, "A1", "A2"),
        Two("iec.relay.coil_delay_on", SymbolRole.Coil, "A1", "A2"),
        Two("iec.relay.coil_delay_both", SymbolRole.Coil, "A1", "A2"),
        Two("iec.relay.coil_impulse", SymbolRole.Coil, "A1", "A2"),
        Two("iec.relay.coil_latching", SymbolRole.Coil, "A1", "A2"),
        Two("lamp", SymbolRole.Indicator, "X1", "X2"),
    });

    private static SymbolInstance S(EntityId folio, string key, string tag, double x, double y, ValueMap? attrs = null) =>
        new() { Id = EntityId.New(), FolioId = folio, SymbolKey = key, Tag = tag, Position = new Point2(x, y), Attributes = attrs ?? ValueMap.Empty };

    private static Wire W(EntityId folio, params (double X, double Y)[] pts) => new() { Id = EntityId.New(), FolioId = folio, Points = pts.Select(p => new Point2(p.X, p.Y)).ToValueList() };

    private static Wire Rail(EntityId folio, string number, double y) =>
        new() { Id = EntityId.New(), FolioId = folio, Points = ValueList.Of(new Point2(-10, y), new Point2(200, y)), Number = number, NumberLocked = true };

    private static List<FolioEntity> Branch(EntityId folio, double x, params SymbolInstance[] items)
    {
        var list = new List<FolioEntity>();
        double y = 0;
        for (int i = 0; i < items.Length; i++)
        {
            double cy = 15 + i * 20;
            list.Add(W(folio, (x, y), (x, cy - 5)));
            list.Add(items[i] with { FolioId = folio, Position = new Point2(x, cy) });
            y = cy + 5;
        }
        list.Add(W(folio, (x, y), (x, 100)));
        return list;
    }

    private static SimulationSession Session(List<FolioEntity> es) =>
        new(es, Catalog, new PotentialEngine(Catalog).Compute(es));

    [Theory]
    [InlineData("iec.relay.coil_impulse")]
    [InlineData("iec.relay.coil_latching")]
    public void Impulse_relay_keeps_its_contacts_after_the_pulse_and_flips_at_the_next_one(string coil)
    {
        var s1 = S(F1, "iec.ctrl.pb_no", "S1", 0, 0);
        var e1 = S(F1, "lamp", "E1", 0, 0);
        var es = new List<FolioEntity> { Rail(F1, "L", 0), Rail(F1, "N", 100) };
        es.AddRange(Branch(F1, 0, s1, S(F1, coil, "K1", 0, 0)));
        es.AddRange(Branch(F1, 40, S(F1, "no", "K1", 0, 0), e1));
        var sim = Session(es);
        void Pulse() { sim.Press(s1.Id); sim.Release(s1.Id); }

        sim.State.PoweredSymbols.Should().NotContain(e1.Id);
        Pulse();
        sim.State.EnergizedDevices.Should().BeEmpty("la bobine est retombée");
        sim.State.PoweredSymbols.Should().Contain(e1.Id, "les contacts gardent leur état");
        sim.State.ActuatedDevices.Should().Contain("K1");
        sim.TimerPending.Should().BeFalse();
        sim.Advance(60);
        sim.State.PoweredSymbols.Should().Contain(e1.Id);
        Pulse();
        sim.State.PoweredSymbols.Should().NotContain(e1.Id);
        sim.Press(s1.Id);
        sim.State.PoweredSymbols.Should().Contain(e1.Id, "bascule dès l'appui");
        sim.Reset();
        sim.State.PoweredSymbols.Should().NotContain(e1.Id);
    }

    [Fact]
    public void Relay_delayed_both_ways_waits_on_pull_in_and_on_drop_out()
    {
        var s1 = S(F1, "iec.ctrl.switch_1p", "S1", 0, 0);
        var h1 = S(F1, "lamp", "H1", 0, 0);
        var es = new List<FolioEntity> { Rail(F1, "L", 0), Rail(F1, "N", 100) };
        es.AddRange(Branch(F1, 0, s1, S(F1, "iec.relay.coil_delay_both", "KT1", 0, 0, ValueMap.Empty.With("delay", "2"))));
        es.AddRange(Branch(F1, 40, S(F1, "no_timed", "KT1", 0, 0), h1));
        var sim = Session(es);
        bool Lit() => sim.State.PoweredSymbols.Contains(h1.Id);

        sim.Press(s1.Id);
        sim.Advance(1);
        Lit().Should().BeFalse();
        sim.TimerPending.Should().BeTrue();
        sim.Advance(1);
        Lit().Should().BeTrue();
        sim.Press(s1.Id);
        sim.Advance(1);
        Lit().Should().BeTrue();
        sim.Advance(1);
        Lit().Should().BeFalse();
        sim.TimerPending.Should().BeFalse();
    }

    [Fact]
    public void Push_button_starts_self_hold_on_release_and_stop_button_drops_it_contacts_on_another_folio_follow()
    {
        var s0 = S(F1, "iec.ctrl.pb_nc", "S0", 0, 0);
        var s1 = S(F1, "iec.ctrl.pb_no", "S1", 0, 0);
        var es = new List<FolioEntity> { Rail(F1, "L", 0), Rail(F1, "N", 100), Rail(F2, "L", 0), Rail(F2, "N", 100) };
        es.AddRange(Branch(F1, 0, s0, s1, S(F1, "iec.relay.coil_aux", "KM1", 0, 0)));
        es.Add(W(F1, (0, 30), (10, 30), (10, 35)));
        es.Add(S(F1, "no", "KM1", 10, 40));
        es.Add(W(F1, (10, 45), (10, 50), (0, 50)));
        var h1 = S(F2, "lamp", "H1", 0, 0);
        es.AddRange(Branch(F2, 0, S(F2, "no", "KM1", 0, 0), h1));
        var sim = Session(es);
        int changes = 0;
        sim.Changed += () => changes++;

        sim.IsMomentaryDevice("S1").Should().BeTrue();
        sim.Press(s1.Id).Should().BeTrue();
        sim.State.EnergizedDevices.Should().Contain("KM1");
        sim.Release(s1.Id);
        sim.State.EnergizedDevices.Should().Contain("KM1", "auto-maintien");
        sim.State.PoweredSymbols.Should().Contain(h1.Id, "le voyant du folio 2 suit KM1");
        sim.Press(s0.Id);
        sim.State.EnergizedDevices.Should().BeEmpty();
        sim.Release(s0.Id);
        sim.State.EnergizedDevices.Should().BeEmpty("l'arrêt relâché ne redémarre pas");
        changes.Should().BeGreaterThan(0);
        sim.Press(EntityId.New()).Should().BeFalse();
    }

    [Fact]
    public void On_delay_timer_closes_its_timed_contact_after_the_delay_and_reset_returns_to_rest()
    {
        var q = S(F1, "iec.ctrl.switch_1p", "SA1", 0, 0);
        var h2 = S(F1, "lamp", "H2", 0, 0);
        var es = new List<FolioEntity> { Rail(F1, "L", 0), Rail(F1, "N", 100) };
        es.AddRange(Branch(F1, 0, q, S(F1, "iec.relay.coil_delay_on", "KT1", 0, 0, ValueMap.Empty.With("delay", "2 s"))));
        es.AddRange(Branch(F1, 40, S(F1, "no_timed", "KT1", 0, 0), h2));
        var sim = Session(es);

        sim.IsMomentaryDevice("SA1").Should().BeFalse("interrupteur à accrochage");
        sim.Press(q.Id);
        sim.State.EnergizedDevices.Should().Contain("KT1");
        sim.TimerPending.Should().BeTrue();
        sim.Advance(1.5);
        sim.State.PoweredSymbols.Should().NotContain(h2.Id);
        sim.Advance(0.5);
        sim.State.PoweredSymbols.Should().Contain(h2.Id);
        sim.TimerPending.Should().BeFalse();
        sim.Press(q.Id);   // bascule : ouvert
        sim.State.PoweredSymbols.Should().NotContain(h2.Id, "temporisation travail : le contact revient dès la désexcitation");
        sim.Press(q.Id);
        sim.Reset();
        sim.State.EnergizedDevices.Should().BeEmpty();
        sim.Time.Should().Be(0);
    }

    [Theory]
    [InlineData("iec.ctrl.pb_no", true)]
    [InlineData("iec.ctrl.estop", false)]
    [InlineData("iec.ctrl.sel2_hold", false)]
    [InlineData("iec.ctrl.sel2_return", true)]
    [InlineData("iec.ctrl.switch_1p", false)]
    [InlineData("iec.sens.prox_inductive_3w_pnp", false)]
    public void Momentary_devices(string key, bool momentary) => SimulationSession.IsMomentary(key).Should().Be(momentary);
}
