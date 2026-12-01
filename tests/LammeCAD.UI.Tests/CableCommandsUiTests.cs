using FluentAssertions;
using LammeCAD.Application.Cables;
using LammeCAD.Application.Commands;
using LammeCAD.Application.Localization;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.TestSupport;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests;

/// <summary>Spec P13 L3-c : commandes de câbles multiconducteurs au registre (I6, undo exact, refus sans ChangeSet).</summary>
public class CableCommandsUiTests
{
    private static readonly string[] Ids = { "cable.wire.assign", "cable.wire.unassign", "cable.conductors.report", "cable.list.report" };

    private static (MainViewModel Vm, FakeUi Ui, ElectricalScene.Cabling D, Cable W1) Scene(Rig rig, int cores = 5, bool pe = true)
    {
        var ui = new FakeUi();
        var vm = rig.Vm(ui);
        vm.UseCatalog(ElectricalScene.Catalog());
        var d = ElectricalScene.DrawCabling(vm.Doc, vm.Folios[0].FolioId);
        var w1 = vm.CableSvc.Create(new CableSpec("W1", cores, 2.5, pe));
        return (vm, ui, d, w1);
    }

    private static Dictionary<EntityId, string> Snap(MainViewModel vm) => vm.Doc.Entities.ToDictionary(e => e.Id, e => DomainJson.Serialize(e));

    [Fact]
    public void I6_commands_are_registered_with_fr_en_titles_and_no_new_shortcut()
    {
        using var rig = new Rig();
        var reg = rig.Vm().Registry;
        foreach (var id in Ids)
        {
            reg.Find(id).Should().NotBeNull(id);
            reg.Find(id)!.DefaultShortcut.Should().BeNull(id);
            using (Text.Use(Text.French)) Text.Get("cmd." + id).Should().NotBe("cmd." + id);
            using (Text.Use(Text.English)) Text.Get("cmd." + id).Should().NotBe("cmd." + id);
        }
        reg.All.Select(d => CommandRegistry.Normalize(d.DefaultShortcut)).Where(s => s != null).Should().OnlyHaveUniqueItems();
        foreach (var key in new[] { "p13.tx.cable.assign", "p13.tx.cable.unassign" })
        {
            using (Text.Use(Text.French)) Text.Get(key).Should().NotBe(key);
            using (Text.Use(Text.English)) Text.Get(key).Should().NotBe(key);
        }
    }

    [Fact]
    public void Assign_wires_through_the_registry_is_one_undo_step_and_exact()
    {
        using var rig = new Rig();
        var (vm, _, d, w1) = Scene(rig);
        var before = Snap(vm);
        int steps = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("cable.wire.assign", new CableWireAssignArgs(w1.Id, Wires: new[] { d.Wires[2].Id, d.Wires[0].Id })).Should().BeTrue();
        vm.Doc.UndoHistory.Should().HaveCount(steps + 1);
        vm.Doc.UndoName.Should().Be(Text.Get("p13.tx.cable.assign"));
        vm.CableSvc.CoresOf(w1.Id).Select(k => k.Wire).Should().Equal(new EntityId?[] { d.Wires[0].Id, d.Wires[2].Id, null, null, null });
        vm.Doc.Undo();
        Snap(vm).Should().BeEquivalentTo(before);
    }

    [Fact]
    public void Assign_form_picks_the_cable_and_the_whole_potential_option_and_the_selection_gives_the_wires()
    {
        using var rig = new Rig();
        var (vm, ui, d, w1) = Scene(rig);
        vm.ActiveFolio!.Selection.Set(new[] { d.Wires[1].Id, d.Wires[2].Id });
        ui.FormEdit = f => { FakeUi.Fill(f, Text.Get("p13.l3c.f.cable"), "W1"); FakeUi.Fill(f, Text.Get("p13.l3c.f.whole"), Text.Get("p12.yes")); };
        vm.Registry.Execute("cable.wire.assign").Should().BeTrue();
        vm.CableSvc.CoresOf(w1.Id).Count(k => k.Wire != null).Should().Be(2);
        ui.FormEdit = null;                                       // formulaire annulé : rien
        int steps = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("cable.wire.assign");
        vm.Doc.UndoHistory.Should().HaveCount(steps);
    }

    [Fact]
    public void Refusal_is_reported_without_changeset_and_other_cable_conflict_asks_for_confirmation()
    {
        using var rig = new Rig();
        var (vm, ui, d, w1) = Scene(rig, 2, pe: false);
        var all = d.Wires.Select(w => w.Id).ToList();
        int steps = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("cable.wire.assign", new CableWireAssignArgs(w1.Id, Wires: all)).Should().BeTrue();
        vm.Doc.UndoHistory.Should().HaveCount(steps);
        ui.Messages.Should().Contain(m => m.StartsWith("warn:"));

        vm.Registry.Execute("cable.wire.assign", new CableWireAssignArgs(w1.Id, Wires: new[] { d.Wires[1].Id }));
        var w2 = vm.CableSvc.Create(new CableSpec("W2", 2, 2.5, false));
        ui.YesNo = false;                                          // confirmation refusée
        steps = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("cable.wire.assign", new CableWireAssignArgs(w2.Id, Wires: new[] { d.Wires[1].Id }));
        vm.Doc.UndoHistory.Should().HaveCount(steps);
        ui.YesNo = true;                                           // confirmation acceptée : libère l'ancienne âme, une étape
        vm.Registry.Execute("cable.wire.assign", new CableWireAssignArgs(w2.Id, Wires: new[] { d.Wires[1].Id }));
        vm.Doc.UndoHistory.Should().HaveCount(steps + 1);
        vm.CableSvc.CoresOf(w1.Id).Should().OnlyContain(k => k.Wire == null);
        vm.CableSvc.CoresOf(w2.Id)[0].Wire.Should().Be(d.Wires[1].Id);
    }

    [Fact]
    public void Unassign_frees_all_cores_or_the_selected_core_in_one_step()
    {
        using var rig = new Rig();
        var (vm, _, d, w1) = Scene(rig);
        vm.Registry.Execute("cable.wire.assign", new CableWireAssignArgs(w1.Id, Wires: d.Wires.Select(w => w.Id).ToList()));
        var cores = vm.CableSvc.CoresOf(w1.Id);
        var before = Snap(vm);
        int steps = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("cable.wire.unassign", new CableUnassignArgs(w1.Id, new[] { cores[1].Id })).Should().BeTrue();
        vm.Doc.UndoHistory.Should().HaveCount(steps + 1);
        vm.CableSvc.CoresOf(w1.Id).Count(k => k.Wire != null).Should().Be(3);
        vm.Registry.Execute("cable.wire.unassign", new CableUnassignArgs(w1.Id));
        vm.CableSvc.CoresOf(w1.Id).Should().OnlyContain(k => k.Wire == null);
        vm.Doc.Undo();
        vm.Doc.Undo();
        Snap(vm).Should().BeEquivalentTo(before);
    }

    [Fact]
    public void Conductor_report_fills_the_list_logs_it_and_exports_a_csv()
    {
        using var rig = new Rig();
        var (vm, _, d, w1) = Scene(rig, 4, pe: true);
        vm.Registry.Execute("cable.wire.assign", new CableWireAssignArgs(w1.Id, Wires: new[] { d.Wires[0].Id, d.Wires[1].Id }));
        int steps = vm.Doc.UndoHistory.Count;
        var csv = rig.Project("conducteurs.csv");
        vm.Registry.Execute("cable.conductors.report", new ConductorReportArgs(w1.Id, csv)).Should().BeTrue();
        vm.Doc.UndoHistory.Should().HaveCount(steps, "un rapport n'écrit rien dans le projet");
        vm.LastConductorList!.Rows.Should().HaveCount(4);
        vm.LastConductorList.Used.Should().Be(2);
        var text = File.ReadAllText(csv);
        text.Should().Contain("GNYE").And.Contain("PE");
        text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Should().HaveCount(5);
    }

    [Fact]
    public void Cable_list_opens_the_cables_report_template()
    {
        using var rig = new Rig();
        var (vm, ui, _, _) = Scene(rig);
        vm.Registry.Execute("cable.list.report").Should().BeTrue();
        ui.ReportsWindows.Should().Be(1);
        vm.ReportPanel.Definition.Key.Should().Be("cables");
    }
}
