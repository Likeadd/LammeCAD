using FluentAssertions;
using LammeCAD.Application.Commands;
using LammeCAD.Application.Localization;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Plc;
using LammeCAD.TestSupport;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests;

/// <summary>Spec P13 L3-d : commandes d'automate au registre (I6), une transaction chacune, annulation exacte (D7).</summary>
public class PlcCommandsUiTests
{
    private static readonly string[] Ids =
    {
        "plc.module.add", "plc.module.move", "plc.module.remove", "plc.io.assign", "plc.io.edit", "plc.io.list.report", "plc.address.report", "plc.io.check",
    };

    private static (MainViewModel Vm, FakeUi Ui, PlcDevice Plc) Setup(Rig rig)
    {
        var ui = new FakeUi();
        var vm = rig.Vm(ui);
        vm.UseCatalog(ElectricalScene.Catalog());
        var plc = vm.PlcSvc.CreatePlc("A1", vm.PlcTemplates.Files[0]);
        return (vm, ui, plc);
    }

    private static string Snap(MainViewModel vm) => string.Join("\n", vm.Doc.Entities.OrderBy(e => e.Id.Value).Select(e => DomainJson.Serialize(e)));

    [Fact]
    public void I6_plc_commands_are_registered_with_fr_en_titles_and_no_default_shortcut()
    {
        using var rig = new Rig();
        var reg = rig.Vm().Registry;
        foreach (var id in Ids)
        {
            var def = reg.Find(id);
            def.Should().NotBeNull(id);
            def!.DefaultShortcut.Should().BeNull(id);
            using (Text.Use(Text.French)) Text.Get("cmd." + id).Should().NotBe("cmd." + id);
            using (Text.Use(Text.English)) Text.Get("cmd." + id).Should().NotBe("cmd." + id);
        }
    }

    [Fact]
    public void Module_add_move_remove_each_one_transaction_and_undo_restores()
    {
        using var rig = new Rig();
        var (vm, ui, plc) = Setup(rig);
        string before = Snap(vm);
        vm.Registry.Execute("plc.module.add", new PlcModuleAddArgs(plc.Id, "gen.di16"));
        vm.Doc.UndoHistory.Count.Should().Be(2);   // création de l'automate + carte
        var di = vm.PlcSvc.ModulesOf(plc.Id).Single();
        di.Slot.Should().Be(1);
        vm.Doc.Undo();
        Snap(vm).Should().Be(before);
        vm.Doc.Redo();

        vm.Registry.Execute("plc.module.add", new PlcModuleAddArgs(plc.Id, "gen.do16"));
        vm.Registry.Execute("plc.module.add", new PlcModuleAddArgs(plc.Id, "gen.do16", 0, 1));   // occupé
        ui.Messages.Should().Contain(m => m.StartsWith("warn:", StringComparison.Ordinal));
        vm.PlcSvc.ModulesOf(plc.Id).Should().HaveCount(2);

        int steps = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("plc.module.move", new PlcModuleMoveArgs(di.Id, 0, 2));            // occupé : refus
        vm.Doc.UndoHistory.Count.Should().Be(steps);
        string s1 = Snap(vm);
        vm.Registry.Execute("plc.module.move", new PlcModuleMoveArgs(di.Id, 0, 5));
        vm.Doc.UndoHistory.Count.Should().Be(steps + 1);
        vm.Doc.UndoName.Should().Be(Text.Get("p13.l3d.module.move.tx"));
        vm.Doc.Undo();
        Snap(vm).Should().Be(s1);

        vm.Registry.Execute("plc.module.remove", di.Id);
        vm.PlcSvc.ModulesOf(plc.Id).Should().HaveCount(1);
        vm.Doc.Undo();
        Snap(vm).Should().Be(s1);
    }

    [Fact]
    public void Io_assign_asks_before_forcing_and_edit_locks_the_address()
    {
        using var rig = new Rig();
        var (vm, ui, plc) = Setup(rig);
        var dout = vm.PlcSvc.AddModule(plc.Id, vm.PlcTemplates.Files[0].Find("gen.do16")!);
        var sym = ElectricalScene.DrawPlcInputs(vm.Doc, vm.Doc.Folios.First().Id, 1)[0];
        var point = vm.PlcSvc.PointsOf(dout.Id)[0];

        ui.YesNo = false;
        string before = Snap(vm);
        vm.Registry.Execute("plc.io.assign", new PlcAssignArgs(point.Id, sym.Id));
        Snap(vm).Should().Be(before, "forçage refusé par l'utilisateur");
        ui.YesNo = true;
        vm.Registry.Execute("plc.io.assign", new PlcAssignArgs(point.Id, sym.Id));
        vm.Doc.Get<IoPoint>(point.Id)!.Symbol.Should().Be(new SymbolLink(sym.Id));
        vm.ElectricalIssues.Should().Contain(r => r.KindText == ElectricalIssueRow.Label(nameof(PlcIssueKind.TypeMismatch)));
        vm.Doc.Undo();
        Snap(vm).Should().Be(before);

        vm.Registry.Execute("plc.io.edit", new PlcPointEditArgs(point.Id, "Y1", "vanne", "%QX3.3"));
        var p = vm.Doc.Get<IoPoint>(point.Id)!;
        (p.Address, p.AddressLocked, p.Signal).Should().Be(("%QX3.3", true, "Y1"));
        vm.Registry.Execute("plc.io.edit", new PlcPointEditArgs(vm.PlcSvc.PointsOf(dout.Id)[1].Id, "", "", "%QX3.3"));   // verrouillée ailleurs
        vm.Doc.Get<IoPoint>(vm.PlcSvc.PointsOf(dout.Id)[1].Id)!.AddressLocked.Should().BeFalse();
        vm.Registry.Execute("plc.io.edit", new PlcPointEditArgs(point.Id, "Y1", "vanne", null));
        vm.Doc.Get<IoPoint>(point.Id)!.AddressLocked.Should().BeFalse();
    }

    [Fact]
    public void Reports_and_check_write_nothing_and_export_when_a_path_is_given()
    {
        using var rig = new Rig();
        var (vm, _, plc) = Setup(rig);
        vm.PlcSvc.AddModule(plc.Id, vm.PlcTemplates.Files[0].Find("gen.di16")!);
        vm.PlcSvc.AutoAddress();
        string before = Snap(vm);
        int steps = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("plc.io.list.report");
        vm.LastIoTable!.Rows.Should().HaveCount(16);
        vm.Registry.Execute("plc.address.report");
        vm.LastAddressMap!.Rows.Should().ContainSingle().Which.LastAddress.Should().Be("%IX1.7");
        var csv = Path.Combine(rig.Root, "adr.csv");
        vm.Registry.Execute("plc.address.report", csv);
        File.ReadAllText(csv).Should().Contain("%IX0.0");
        vm.Registry.Execute("plc.io.check");
        vm.ElectricalIssues.Should().Contain(r => r.KindText == ElectricalIssueRow.Label(nameof(PlcIssueKind.Unassigned)));
        vm.Doc.UndoHistory.Count.Should().Be(steps);
        Snap(vm).Should().Be(before);
    }
}
