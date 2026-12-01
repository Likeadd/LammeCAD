using FluentAssertions;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Plc;
using LammeCAD.Application.Potentials;
using LammeCAD.Application.Reports;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Plc;
using LammeCAD.TestSupport;
using Xunit;

namespace LammeCAD.Application.Tests;

/// <summary>Spec P13 L3-d : plans d'automate appliqués en une transaction (D3, D4, D5, D7).</summary>
public class PlcCommandsTests
{
    private sealed class Rig
    {
        public ProjectDocument Doc { get; } = ProjectDocument.CreateNew("T");
        public PlcService Svc { get; }
        public PlcDevice Plc { get; }
        public IoModule Di { get; }
        public IoModule Do { get; }
        public IoModule Di2 { get; }

        public Rig()
        {
            var catalog = ElectricalScene.Catalog();
            Svc = new PlcService(Doc, catalog, new PotentialService(Doc, catalog), PlcTemplateLibrary.Generic());
            var file = Svc.Library.Files[0];
            Plc = Svc.CreatePlc("A1", file);
            Di = Svc.AddModule(Plc.Id, file.Find("gen.di16")!);
            Do = Svc.AddModule(Plc.Id, file.Find("gen.do16")!);
            Di2 = Svc.AddModule(Plc.Id, file.Find("gen.di16")!);
            Svc.AutoAddress();
        }

        public Dictionary<EntityId, string> Snap() => Doc.Entities.ToDictionary(e => e.Id, e => DomainJson.Serialize(e));

        public void OneStep(Action action)
        {
            var before = Snap();
            int steps = Doc.UndoHistory.Count;
            action();
            Doc.UndoHistory.Count.Should().Be(steps + 1, "une seule étape d'annulation");
            var after = Snap();
            after.Should().NotEqual(before);
            Doc.Undo();
            Snap().Should().BeEquivalentTo(before, "undo = état initial");
            Doc.Redo();
            Snap().Should().BeEquivalentTo(after);
        }

        public void NoStep(Action action)
        {
            int steps = Doc.UndoHistory.Count;
            var before = Snap();
            action();
            Doc.UndoHistory.Count.Should().Be(steps);
            Snap().Should().BeEquivalentTo(before);
        }
    }

    [Fact]
    public void D4_move_module_is_one_step_and_undo_restores_exactly_and_addresses_are_not_rewritten()
    {
        var r = new Rig();
        var addresses = r.Doc.All<IoPoint>().ToDictionary(p => p.Id, p => p.Address);
        var plan = r.Svc.PlanMoveModule(r.Di.Id, 0, 7);
        plan.Issues.Should().Contain(i => i.Detail.Contains("adresse périmée", StringComparison.Ordinal));
        r.OneStep(() => r.Svc.Apply(plan, "Déplacer la carte").Should().Be(1));
        r.Doc.All<IoPoint>().ToDictionary(p => p.Id, p => p.Address).Should().BeEquivalentTo(addresses);
        r.Doc.Get<IoModule>(r.Di.Id)!.Slot.Should().Be(7);
        r.Svc.AutoAddress().Should().BeGreaterThan(0, "l'adressage automatique reste une action séparée");
    }

    [Fact]
    public void D4_occupied_slot_and_stale_plans_are_refused_without_writing()
    {
        var r = new Rig();
        r.NoStep(() => r.Svc.Invoking(s => s.Apply(s.PlanMoveModule(r.Di.Id, 0, r.Do.Slot), "x")).Should().Throw<InvalidOperationException>());
        var stale = r.Svc.PlanMoveModule(r.Di.Id, 0, 9);
        using (var tx = r.Doc.Begin("autre")) { tx.Update(r.Doc.Get<IoModule>(r.Di.Id)! with { Tag = "K" }); tx.Commit(); }
        r.NoStep(() => r.Svc.Invoking(s => s.Apply(stale, "x")).Should().Throw<StalePlanException>());
        r.NoStep(() => r.Svc.Apply(r.Svc.PlanMoveModule(r.Di.Id, 0, r.Di.Slot), "x").Should().Be(0));
    }

    [Fact]
    public void D3_manual_address_is_locked_refused_when_locked_elsewhere_and_released_when_empty()
    {
        var r = new Rig();
        var pts = r.Svc.PointsOf(r.Di.Id);
        r.OneStep(() => r.Svc.Apply(r.Svc.PlanEditPoint(pts[0].Id, "S1", "départ", "%IX9.9"), "Modifier la voie"));
        var p0 = r.Doc.Get<IoPoint>(pts[0].Id)!;
        (p0.Address, p0.AddressLocked, p0.Signal, p0.Comment).Should().Be(("%IX9.9", true, "S1", "départ"));
        r.NoStep(() => r.Svc.Invoking(s => s.Apply(s.PlanEditPoint(pts[1].Id, "", "", "%IX9.9"), "x")).Should().Throw<InvalidOperationException>());
        r.Svc.AutoAddress();
        r.Doc.Get<IoPoint>(pts[0].Id)!.Address.Should().Be("%IX9.9", "une adresse verrouillée n'est jamais écrasée");
        r.OneStep(() => r.Svc.Apply(r.Svc.PlanEditPoint(pts[0].Id, "S1", "départ", ""), "Modifier la voie"));
        r.Doc.Get<IoPoint>(pts[0].Id)!.AddressLocked.Should().BeFalse();
        r.Svc.AutoAddress();
        r.Doc.Get<IoPoint>(pts[0].Id)!.Address.Should().Be("%IX0.0", "verrou levé : recalculée par l'adressage automatique");
    }

    [Fact]
    public void D5_assigning_an_output_channel_to_an_input_symbol_is_refused_and_force_applies_it()
    {
        var r = new Rig();
        var sym = ElectricalScene.DrawPlcInputs(r.Doc, r.Doc.Folios.First().Id, 2);
        var dout = r.Svc.PointsOf(r.Do.Id)[0];
        r.NoStep(() => r.Svc.Invoking(s => s.Apply(s.PlanAssignPoint(dout.Id, new SymbolLink(sym[0].Id), false), "x")).Should().Throw<InvalidOperationException>());
        var forced = r.Svc.PlanAssignPoint(dout.Id, new SymbolLink(sym[0].Id), true);
        forced.Issues.Should().Contain(i => i.Kind == PlcIssueKind.TypeMismatch);
        r.OneStep(() => r.Svc.Apply(forced, "Affecter une entrée/sortie").Should().Be(1));
        var din = r.Svc.PointsOf(r.Di.Id)[0];
        r.OneStep(() => r.Svc.Apply(r.Svc.PlanAssignPoint(din.Id, new SymbolLink(sym[1].Id), false), "Affecter une entrée/sortie"));
        r.NoStep(() => r.Svc.Invoking(s => s.Apply(s.PlanAssignPoint(r.Svc.PointsOf(r.Di.Id)[1].Id, new SymbolLink(sym[1].Id), true), "x")).Should().Throw<InvalidOperationException>());
    }

    [Fact]
    public void Address_map_comes_from_the_document_and_has_no_side_effect()
    {
        var r = new Rig();
        var before = r.Snap();
        int steps = r.Doc.UndoHistory.Count;
        var map = r.Svc.BuildAddressMap();
        map.Rows.Select(x => (x.ModuleLabel, x.Zone, x.FirstAddress, x.LastAddress)).Should().Equal(
            ("0.1", IoZone.Input, "%IX0.0", "%IX1.7"), ("0.3", IoZone.Input, "%IX2.0", "%IX3.7"), ("0.2", IoZone.Output, "%QX0.0", "%QX1.7"));
        r.Doc.UndoHistory.Count.Should().Be(steps);
        r.Snap().Should().BeEquivalentTo(before);
    }
}
