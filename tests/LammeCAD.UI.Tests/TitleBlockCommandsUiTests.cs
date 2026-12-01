using System.Text;
using FluentAssertions;
using LammeCAD.Application.Localization;
using LammeCAD.Domain;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests;

public class TitleBlockCommandsUiTests
{
    private static readonly string[] Commands = { "titleblock.insert", "titleblock.import", "titleblock.export", "titleblock.delete", "titleblock.variables" };

    private static TitleBlockTemplate Custom(string id = "perso") => new(id, 100, 20, 10, 10,
        ValueList.Of(new Rect2(0, 10, 100, 0)),
        ValueList.Of(new TitleBlockCell(new Rect2(2, 8, 0, 0), "Lieu : ", "var.Lieu", 3, false, TextAnchor.BottomLeft, 20)));

    private static (MainViewModel Vm, FakeUi Ui) Project(Rig rig)
    {
        var ui = new FakeUi();
        var vm = rig.Vm(ui);
        using (var tx = vm.Doc.Begin("folios")) { tx.Add(new Folio { Id = EntityId.New(), Name = "Folio 2", Number = 2 }); tx.Commit(); }
        return (vm, ui);
    }

    private static string Write(Rig rig, string name, byte[] bytes)
    {
        var p = Path.Combine(rig.Root, name);
        File.WriteAllBytes(p, bytes);
        return p;
    }

    [Fact]
    public void Commands_are_registered_with_french_and_english_titles()
    {
        using var rig = new Rig();
        var (vm, _) = Project(rig);
        foreach (var id in Commands.Append("titleblock.settings")) vm.Registry.Find(id).Should().NotBeNull(id);
        foreach (var id in Commands) { Text.Get("cmd." + id).Should().NotBe("cmd." + id, id); }
    }

    [Fact]
    public void Import_assign_variables_export_delete_cycle_through_commands()
    {
        using var rig = new Rig();
        var (vm, ui) = Project(rig);
        var file = Write(rig, "perso.vtb", TitleBlocks.Encode(Custom()));
        vm.Registry.Execute("titleblock.import", file).Should().BeTrue();
        vm.PrintSvc.Definitions.Should().ContainSingle(d => d.Template.Id == "perso");

        var f1 = vm.Doc.Folios.First(); var f2 = vm.Doc.Folios.Last();
        vm.Registry.Execute("titleblock.insert", new TitleBlockAssignArgs("perso", new[] { f2.Id }));
        vm.Doc.Get<Folio>(f2.Id)!.Properties[TitleBlocks.FolioSettingTemplate].Should().Be("perso");
        vm.Registry.Execute("titleblock.variables", new TitleBlockVariablesArgs(null, new Dictionary<string, string> { ["Lieu"] = "Lyon" }));
        vm.Doc.Info!.Settings["var.Lieu"].Should().Be("Lyon");

        var export = Path.Combine(rig.Root, "out.vtb");
        vm.Registry.Execute("titleblock.export", new TitleBlockExportArgs("perso", export));
        TitleBlocks.TryDecode(File.ReadAllBytes(export)).Value.Should().Be(Custom());
        Directory.GetFiles(rig.Root, "out.vtb.*.tmp").Should().BeEmpty();

        // suppression refusée tant que le folio 2 l'utilise
        vm.Registry.Execute("titleblock.delete", "perso");
        vm.PrintSvc.Definitions.Should().HaveCount(1);
        ui.Messages.Should().Contain(m => m.StartsWith("warn:") && m.Contains("Folio 2"));
        vm.Registry.Execute("titleblock.insert", new TitleBlockAssignArgs("", new[] { f2.Id }));
        vm.Registry.Execute("titleblock.delete", "perso");
        vm.PrintSvc.Definitions.Should().BeEmpty();
        vm.Doc.Undo();
        vm.PrintSvc.Definitions.Should().HaveCount(1);
        f1.Should().NotBeNull();
    }

    [Fact]
    public void Import_of_hostile_files_is_refused_with_a_message_and_no_change()
    {
        using var rig = new Rig();
        var (vm, ui) = Project(rig);
        int rev = vm.Doc.Revision;
        vm.Registry.Execute("titleblock.import", Write(rig, "big.vtb", new byte[TitleBlocks.MaxBytes + 1]));
        vm.Registry.Execute("titleblock.import", Write(rig, "bad.vtb", Encoding.UTF8.GetBytes("{\"format\":\"lammecad.titleblock\",\"version\":3,\"template\":{}}")));
        vm.Registry.Execute("titleblock.import", Write(rig, "std.vtb", TitleBlocks.Encode(Custom("standard"))));
        vm.Registry.Execute("titleblock.import", Path.Combine(rig.Root, "absent.vtb"));
        vm.Doc.Revision.Should().Be(rev);
        ui.Messages.Count(m => m.StartsWith("warn:")).Should().Be(4);
    }

    [Fact]
    public void Dialogs_drive_assign_variables_export_and_delete()
    {
        using var rig = new Rig();
        var (vm, ui) = Project(rig);
        vm.Registry.Execute("titleblock.import", Write(rig, "perso.vtb", TitleBlocks.Encode(Custom())));
        ui.FormEdit = f =>
        {
            FakeUi.Fill(f, Text.Get("p14.l4b.f.template"), "perso");
            FakeUi.Fill(f, Text.Get("p14.l4b.f.scope"), Text.Get("p14.l4b.scope.all"));
        };
        vm.Registry.Execute("titleblock.insert");
        vm.Doc.Folios.Should().OnlyContain(f => f.Properties[TitleBlocks.FolioSettingTemplate] == "perso");

        ui.FormEdit = f =>
        {
            FakeUi.Fill(f, Text.Get("p14.l4b.f.varscope"), Text.Get("p14.l4b.scope.active"));
            FakeUi.Fill(f, Text.Get("p14.l4b.f.varname"), "Lieu");
            FakeUi.Fill(f, Text.Get("p14.l4b.f.varvalue"), "Paris");
        };
        int n = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("titleblock.variables");
        vm.Doc.UndoHistory.Count.Should().Be(n + 1);
        vm.Doc.Get<Folio>(vm.ActiveFolio!.FolioId)!.Properties["var.Lieu"].Should().Be("Paris");

        ui.FormEdit = f => FakeUi.Fill(f, Text.Get("p14.l4b.f.varname"), "a b");      // refus : formulaire maintenu, rien d'écrit
        n = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("titleblock.variables");
        vm.Doc.UndoHistory.Count.Should().Be(n);

        ui.FormEdit = f => FakeUi.Fill(f, Text.Get("p14.l4b.f.template"), "extended");
        ui.SaveFile = Path.Combine(rig.Root, "ext.vtb");
        vm.Registry.Execute("titleblock.export");
        File.Exists(ui.SaveFile).Should().BeTrue();

        ui.FormEdit = null;                                                           // annulation : rien ne change
        n = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("titleblock.delete");
        vm.PrintSvc.Definitions.Should().HaveCount(1);
        vm.Doc.UndoHistory.Count.Should().Be(n);
    }
}
