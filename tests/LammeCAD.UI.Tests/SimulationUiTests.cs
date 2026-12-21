using System.Windows.Input;
using FluentAssertions;
using LammeCAD.Application.Tools;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Symbols;
using Xunit;

namespace LammeCAD.UI.Tests;

/// <summary>Mode Simulation (Ctrl+F6) : clic sur un bouton, bobine et voyant colorés, document intact, arrêt à la moindre modification.</summary>
public class SimulationUiTests
{
    private static SymbolDefinition Two(string key, SymbolRole role, string a, string b) => new()
    {
        Key = key, Name = key, Category = "test", Role = role,
        Primitives = ValueList.Of(new SymbolPrimitive { Kind = PrimitiveKind.Rect, Points = ValueList.Of(new Point2(-3, -4), new Point2(3, 4)) }),
        ConnectionPoints = ValueList.Of(new ConnectionPoint { Id = a, Label = a, Position = new Point2(0, -5) }, new ConnectionPoint { Id = b, Label = b, Position = new Point2(0, 5) }),
    };

    [Fact]
    public void Clicking_a_push_button_energises_the_coil_lights_the_lamp_and_never_touches_the_document()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        vm.UseCatalog(new InMemorySymbolCatalog(new[]
        {
            Two("iec.ctrl.pb_no", SymbolRole.ContactNo, "13", "14"), Two("no", SymbolRole.ContactNo, "13", "14"),
            Two("coil", SymbolRole.Coil, "A1", "A2"), Two("lamp", SymbolRole.Indicator, "X1", "X2"),
        }));
        var folio = new Folio { Id = EntityId.New(), Number = 1, Name = "F1" };
        EntityId f = folio.Id;
        Wire W(params (double X, double Y)[] p) => new() { Id = EntityId.New(), FolioId = f, Points = p.Select(q => new Point2(q.X, q.Y)).ToValueList() };
        var s1 = new SymbolInstance { Id = EntityId.New(), FolioId = f, SymbolKey = "iec.ctrl.pb_no", Tag = "S1", Position = new Point2(50, 75) };
        var km1 = new SymbolInstance { Id = EntityId.New(), FolioId = f, SymbolKey = "coil", Tag = "KM1", Position = new Point2(50, 95) };
        var no = new SymbolInstance { Id = EntityId.New(), FolioId = f, SymbolKey = "no", Tag = "KM1", Position = new Point2(90, 75) };
        var h1 = new SymbolInstance { Id = EntityId.New(), FolioId = f, SymbolKey = "lamp", Tag = "H1", Position = new Point2(90, 95) };
        vm.Doc.Load(new List<Entity>
        {
            new ProjectInfo { Id = EntityId.New(), Name = "SIM" }, folio,
            W((30, 60), (150, 60)) with { Number = "L", NumberLocked = true }, W((30, 120), (150, 120)) with { Number = "N", NumberLocked = true },
            s1, km1, no, h1,
            W((50, 60), (50, 70)), W((50, 80), (50, 90)), W((50, 100), (50, 120)),
            W((90, 60), (90, 70)), W((90, 80), (90, 90)), W((90, 100), (90, 120)),
        });
        int undo = vm.Doc.UndoHistory.Count;

        vm.Registry.ShortcutOf("sim.toggle").Should().Be("Ctrl+F6");
        vm.Registry.Execute("sim.toggle").Should().BeTrue();
        vm.IsSimulating.Should().BeTrue();
        vm.ActiveFolio!.Tool.Should().BeOfType<SimulateTool>();
        vm.Options.Simulation.Should().NotBeNull();
        vm.Options.Simulation!.Powered.Should().BeEmpty();

        vm.ActiveFolio.PointerDown(new Point2(50, 75), ModifierKeys.None);
        vm.Simulation!.State.EnergizedDevices.Should().Equal("KM1");
        vm.Options.Simulation!.Powered.Should().Contain(new[] { km1.Id, h1.Id });
        vm.Options.Simulation.Actuated.Should().Contain(s1.Id);
        vm.Options.Simulation.LiveWires.Should().NotBeEmpty();
        vm.ActiveFolio.PointerUp(new Point2(50, 75), ModifierKeys.None);
        vm.Simulation!.State.EnergizedDevices.Should().BeEmpty("bouton à rappel, pas d'auto-maintien");

        vm.Doc.UndoHistory.Count.Should().Be(undo, "la simulation n'écrit rien");
        vm.IsModified.Should().BeFalse();

        using (var tx = vm.Doc.Begin("déplacer"))
        {
            tx.Update(h1 with { Position = new Point2(91, 95) });
            tx.Commit();
        }
        vm.IsSimulating.Should().BeFalse("toute modification arrête la simulation");
        vm.Options.Simulation.Should().BeNull();
        vm.ActiveFolio.Tool.Should().BeOfType<SelectTool>();
    }
}
