using FluentAssertions;
using LammeCAD.Application.Cables;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Localization;
using LammeCAD.Application.Potentials;
using LammeCAD.Application.Reports;
using LammeCAD.Domain;
using LammeCAD.Domain.Cables;
using LammeCAD.Domain.Entities;
using LammeCAD.TestSupport;
using Xunit;

namespace LammeCAD.Application.Tests;

/// <summary>Spec P13 L3-c : affectation de fils aux âmes (transactions, undo, refus sans ChangeSet, idempotence, I2) et listes.</summary>
public class CableAssignmentServiceTests
{
    private sealed class Env
    {
        public ProjectDocument Doc { get; } = ProjectDocument.CreateNew("T");
        public CableService Cables { get; }
        public ElectricalScene.Cabling Draw { get; }

        public Env()
        {
            var cat = ElectricalScene.Catalog();
            Cables = new CableService(Doc, cat, new PotentialService(Doc, cat));
            Draw = ElectricalScene.DrawCabling(Doc, Doc.Folios.First().Id);   // fils 0 (PE), 1, 2, 3 : un potentiel chacun
        }

        public Dictionary<EntityId, string> Snap() => Doc.Entities.ToDictionary(e => e.Id, e => DomainJson.Serialize(e));
        public Dictionary<EntityId, string> WireSnap() => Doc.Entities.OfType<Wire>().ToDictionary(e => e.Id, e => DomainJson.Serialize(e));
    }

    [Fact]
    public void C1_pe_on_core_1_others_in_order_in_one_undo_step_and_wires_are_untouched()
    {
        var t = new Env();
        var cable = t.Cables.Create(new CableSpec("W1", 5, 2.5, true));
        var cores = t.Cables.CoresOf(cable.Id);
        var wiresBefore = t.WireSnap();
        var before = t.Snap();
        int steps = t.Doc.UndoHistory.Count;
        var plan = t.Cables.PlanAssign(cable.Id, new[] { t.Draw.Wires[2].Id, t.Draw.Wires[0].Id, t.Draw.Wires[1].Id }, false);
        t.Cables.Apply(plan).Should().Be(3);
        t.Doc.UndoHistory.Should().HaveCount(steps + 1);
        t.Doc.UndoName.Should().Be(Text.Get("p13.tx.cable.assign"));
        t.Cables.CoresOf(cable.Id).Select(k => k.Wire).Should().Equal(new EntityId?[] { t.Draw.Wires[0].Id, t.Draw.Wires[1].Id, t.Draw.Wires[2].Id, null, null });
        t.WireSnap().Should().BeEquivalentTo(wiresBefore, "C8 : aucun fil (couleur, numéro) n'est écrit");
        t.Cables.Check().Should().NotContain(i => i.Kind == CableIssueKind.ProtectiveColorMisuse || i.Kind == CableIssueKind.ProtectiveCoreMissing);
        t.Doc.Undo();
        t.Snap().Should().BeEquivalentTo(before);
        t.Doc.Redo();
        t.Cables.CoresOf(cable.Id).Count(k => k.Wire != null).Should().Be(3);
        _ = cores;
    }

    [Fact]
    public void C2_refusal_writes_nothing_and_raises_with_the_counts()
    {
        var t = new Env();
        var cable = t.Cables.Create(new CableSpec("W1", 2, 2.5, false));
        int steps = t.Doc.UndoHistory.Count;
        var plan = t.Cables.PlanAssign(cable.Id, t.Draw.Wires.Select(w => w.Id).ToList(), false);
        plan.Refusals.Should().NotBeEmpty();
        var act = () => t.Cables.Apply(plan);
        act.Should().Throw<InvalidOperationException>().WithMessage("*4*2*");
        t.Doc.UndoHistory.Should().HaveCount(steps);
        t.Cables.CoresOf(cable.Id).Should().OnlyContain(k => k.Wire == null);
    }

    [Fact]
    public void C4_confirmed_release_frees_the_old_core_in_the_same_transaction()
    {
        var t = new Env();
        var a = t.Cables.Create(new CableSpec("W1", 2, 2.5, false));
        var b = t.Cables.Create(new CableSpec("W2", 2, 2.5, false));
        t.Cables.Apply(t.Cables.PlanAssign(a.Id, new[] { t.Draw.Wires[1].Id }, false));
        var refused = t.Cables.PlanAssign(b.Id, new[] { t.Draw.Wires[1].Id }, false);
        refused.NeedsConfirmation.Should().BeTrue();
        int steps = t.Doc.UndoHistory.Count;
        t.Cables.Apply(t.Cables.PlanAssign(b.Id, new[] { t.Draw.Wires[1].Id }, false, releaseOtherCables: true)).Should().Be(2);
        t.Doc.UndoHistory.Should().HaveCount(steps + 1);
        t.Cables.CoresOf(a.Id).Should().OnlyContain(k => k.Wire == null);
        t.Cables.CoresOf(b.Id)[0].Wire.Should().Be(t.Draw.Wires[1].Id);
        t.Doc.Undo();
        t.Cables.CoresOf(a.Id)[0].Wire.Should().Be(t.Draw.Wires[1].Id);
        t.Cables.CoresOf(b.Id).Should().OnlyContain(k => k.Wire == null);
    }

    [Fact]
    public void C5_replaying_gives_an_empty_plan_and_no_transaction()
    {
        var t = new Env();
        var cable = t.Cables.Create(new CableSpec("W1", 5, 2.5, true));
        var ids = t.Draw.Wires.Select(w => w.Id).ToList();
        t.Cables.Apply(t.Cables.PlanAssign(cable.Id, ids, false));
        int steps = t.Doc.UndoHistory.Count;
        var again = t.Cables.PlanAssign(cable.Id, ids, false);
        again.Changes.Should().BeEmpty();
        again.Refusals.Should().BeEmpty();
        t.Cables.Apply(again).Should().Be(0);
        t.Doc.UndoHistory.Should().HaveCount(steps);
    }

    [Fact]
    public void A_plan_computed_before_a_change_is_refused_as_stale()
    {
        var t = new Env();
        var cable = t.Cables.Create(new CableSpec("W1", 4, 2.5, false));
        var plan = t.Cables.PlanAssign(cable.Id, new[] { t.Draw.Wires[1].Id }, false);
        t.Cables.SetWire(plan.Changes[0].Core, t.Draw.Wires[2].Id);
        int steps = t.Doc.UndoHistory.Count;
        var act = () => t.Cables.Apply(plan);
        act.Should().Throw<StalePlanException>();
        t.Doc.UndoHistory.Should().HaveCount(steps);
    }

    [Fact]
    public void Unassign_releases_the_cores_in_one_step_and_is_idempotent()
    {
        var t = new Env();
        var cable = t.Cables.Create(new CableSpec("W1", 4, 2.5, true));
        t.Cables.Apply(t.Cables.PlanAssign(cable.Id, new[] { t.Draw.Wires[0].Id, t.Draw.Wires[1].Id }, false));
        var cores = t.Cables.CoresOf(cable.Id).Select(k => k.Id).ToList();
        var before = t.Snap();
        t.Cables.Unassign(cable.Id, cores).Should().Be(2);
        t.Doc.UndoName.Should().Be(Text.Get("p13.tx.cable.unassign"));
        t.Cables.CoresOf(cable.Id).Should().OnlyContain(k => k.Wire == null);
        int steps = t.Doc.UndoHistory.Count;
        t.Cables.Unassign(cable.Id, cores).Should().Be(0);
        t.Doc.UndoHistory.Should().HaveCount(steps);
        t.Doc.Undo();
        t.Snap().Should().BeEquivalentTo(before);
        var act = () => t.Cables.Unassign(cable.Id, new[] { EntityId.New() });
        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void AssignWires_keeps_its_original_behaviour()
    {
        var t = new Env();
        var cable = t.Cables.Create(new CableSpec("W1", 2, 2.5, false));
        t.Cables.AssignWires(cable.Id, t.Draw.Wires.Select(w => w.Id).ToList()).Should().Be(2);
        t.Cables.CoresOf(cable.Id).Select(k => k.Wire).Should().Equal(new EntityId?[] { t.Draw.Wires[0].Id, t.Draw.Wires[1].Id });
        t.Doc.UndoName.Should().Be("Affecter les âmes aux fils");
    }

    [Fact]
    public void Conductor_list_and_cable_list_reflect_the_assignment()
    {
        var t = new Env();
        var cable = t.Cables.Create(new CableSpec("W1", 4, 2.5, true), "H07RN-F", length: 12.5);
        t.Cables.Apply(t.Cables.PlanAssign(cable.Id, new[] { t.Draw.Wires[0].Id, t.Draw.Wires[1].Id }, false));
        var list = t.Cables.BuildConductorList(cable.Id);
        (list.Used, list.Spare, list.Missing.Count).Should().Be((2, 2, 0));
        list.Rows[0].Potential.Should().Be("PE");
        t.Cables.BuildCableList().Should().ContainSingle().Which.Should().Equal("W1", "4G2,5", "H07RN-F", "", "", "12.5", "2/4");
        CableService.CableListColumns.Should().HaveCount(7);
        var act = () => t.Cables.BuildConductorList(EntityId.New());
        act.Should().Throw<InvalidOperationException>();
    }
}
