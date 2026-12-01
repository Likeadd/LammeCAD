using FluentAssertions;
using LammeCAD.Application.Cables;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Plc;
using LammeCAD.Application.Potentials;
using LammeCAD.Application.Reports;
using LammeCAD.Application.Terminals;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Plc;
using LammeCAD.Domain.Terminals;
using LammeCAD.TestSupport;
using Xunit;

namespace LammeCAD.Application.Tests;

/// <summary>Revue P13 L3-a/c/d, M2 : un plan calculé n'est applicable que sur la révision du document où il a été calculé.</summary>
public class L3ReviewFixesTests
{
    [Fact]
    public void M2_terminal_plan_is_stale_when_another_entity_changed_since_the_computation()
    {
        var doc = ProjectDocument.CreateNew("T");
        var cat = ElectricalScene.Catalog();
        var svc = new TerminalService(doc, cat, new PotentialService(doc, cat));
        var x1 = svc.CreateStrip("X1");
        var t = svc.AddTerminals(x1.Id, 6);
        var first = svc.PlanBridge(new[] { t[2].Id, t[3].Id }, 1);                 // étendue 3-4
        var second = svc.PlanBridge(new[] { t[1].Id, t[4].Id }, 1);                // étendue 2-5 : chevauche le premier
        svc.Apply(second, "Ajouter un pont");
        int steps = doc.UndoHistory.Count;
        svc.Invoking(s => s.Apply(first, "Ajouter un pont")).Should().Throw<StalePlanException>();
        doc.UndoHistory.Count.Should().Be(steps);
    }

    [Fact]
    public void M2_cable_plan_is_stale_when_the_same_wire_was_given_to_another_cable()
    {
        var doc = ProjectDocument.CreateNew("T");
        var cat = ElectricalScene.Catalog();
        var svc = new CableService(doc, cat, new PotentialService(doc, cat));
        var draw = ElectricalScene.DrawCabling(doc, doc.Folios.First().Id);
        var a = svc.Create(new CableSpec("W1", 2, 2.5, false));
        var b = svc.Create(new CableSpec("W2", 2, 2.5, false));
        var planA = svc.PlanAssign(a.Id, new[] { draw.Wires[1].Id }, false);
        var planB = svc.PlanAssign(b.Id, new[] { draw.Wires[1].Id }, false);
        svc.Apply(planA);
        int steps = doc.UndoHistory.Count;
        svc.Invoking(s => s.Apply(planB)).Should().Throw<StalePlanException>();
        doc.UndoHistory.Count.Should().Be(steps);
        svc.CoresOf(b.Id).Should().OnlyContain(k => k.Wire == null);
    }

    [Fact]
    public void M2_plc_plan_is_stale_when_another_point_locked_the_same_address()
    {
        var doc = ProjectDocument.CreateNew("T");
        var cat = ElectricalScene.Catalog();
        var svc = new PlcService(doc, cat, new PotentialService(doc, cat), PlcTemplateLibrary.Generic());
        var file = svc.Library.Files[0];
        var plc = svc.CreatePlc("A1", file);
        var di = svc.AddModule(plc.Id, file.Find("gen.di16")!);
        svc.AutoAddress();
        var pts = svc.PointsOf(di.Id);
        var p0 = svc.PlanEditPoint(pts[0].Id, "", "", "%IX9.9");
        var p1 = svc.PlanEditPoint(pts[1].Id, "", "", "%IX9.9");
        svc.Apply(p0, "Modifier la voie");
        int steps = doc.UndoHistory.Count;
        svc.Invoking(s => s.Apply(p1, "Modifier la voie")).Should().Throw<StalePlanException>();
        doc.UndoHistory.Count.Should().Be(steps);
        doc.Get<IoPoint>(pts[1].Id)!.AddressLocked.Should().BeFalse();
    }
}
