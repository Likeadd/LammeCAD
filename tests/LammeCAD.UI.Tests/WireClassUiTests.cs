using FluentAssertions;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using Xunit;

namespace LammeCAD.UI.Tests;

/// <summary>Classes de conducteurs : classe courante de l'outil Fil (Alt+1…8), affectation au potentiel complet, contrôle des potentiels mélangés.</summary>
public class WireClassUiTests
{
    private static Wire W(EntityId folio, params (double X, double Y)[] p) =>
        new() { Id = EntityId.New(), FolioId = folio, Points = p.Select(q => new Point2(q.X, q.Y)).ToValueList() };

    [Fact]
    public void Alt_keys_choose_the_class_of_the_wire_tool_and_a_selection_gets_the_class_on_its_whole_potential()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        var folio = vm.ActiveFolio!;

        vm.Registry.CommandFor("Alt+2").Should().Be("wire.class.control-ac");
        vm.Registry.CommandFor("Alt+0").Should().Be("wire.class.auto");
        vm.Registry.Execute("wire.class.control-ac").Should().BeTrue();
        vm.CurrentWireClass.Should().Be("control-ac");
        folio.Context.CurrentWireClass.Should().Be("control-ac", "l'outil Fil trace en commande AC");

        // deux fils raccordés (même potentiel) et un fil isolé
        var a = W(folio.FolioId, (10, 10), (10, 40));
        var b = W(folio.FolioId, (10, 40), (50, 40));
        var c = W(folio.FolioId, (100, 10), (100, 40));
        using (var tx = vm.Doc.Begin("fils")) { tx.Add(a); tx.Add(b); tx.Add(c); tx.Commit(); }
        vm.Potentials.Recompute();

        folio.Selection.Set(new[] { a.Id });
        vm.Registry.Execute("wire.class.control-dc").Should().BeTrue();
        vm.Doc.Get<Wire>(a.Id)!.Class.Should().Be("control-dc");
        vm.Doc.Get<Wire>(b.Id)!.Class.Should().Be("control-dc", "tout le potentiel prend la classe");
        vm.Doc.Get<Wire>(c.Id)!.Class.Should().BeEmpty("autre potentiel inchangé");
        vm.Doc.Get<Wire>(a.Id)!.Color.Should().Be("BU", "couleur de conducteur proposée par la classe");
        vm.Doc.UndoName.Should().NotBeNull();
        vm.Doc.Undo();
        vm.Doc.Get<Wire>(b.Id)!.Class.Should().BeEmpty("une seule étape d'annulation");

        // potentiel mélangé : signalé
        using (var tx = vm.Doc.Begin("mélange")) { tx.Update(vm.Doc.Get<Wire>(a.Id)! with { Class = "control-ac" }); tx.Update(vm.Doc.Get<Wire>(b.Id)! with { Class = "control-dc" }); tx.Commit(); }
        vm.Potentials.Recompute();
        vm.CheckWireClasses().Should().ContainSingle();

        folio.Selection.Set(Array.Empty<EntityId>());
        vm.Registry.Execute("wire.class.auto");
        vm.CurrentWireClass.Should().BeEmpty("sans sélection : la classe courante redevient automatique");
    }
}
