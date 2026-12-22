using FluentAssertions;
using LammeCAD.Application.Localization;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Exchange.Dxf;
using LammeCAD.Domain.Geometry;
using LammeCAD.UI.ViewModels;
using Xunit;
using static LammeCAD.TestSupport.DxfKit;

namespace LammeCAD.UI.Tests;

/// <summary>Spec P15 L5-c § 5.4 : commande <c>file.import.dxf</c>, sans fenêtre (doublure de l'écran).</summary>
public class DxfImportUiTests
{
    private static string Write(Rig rig, string name, byte[] data)
    {
        var p = Path.Combine(rig.Root, name);
        System.IO.File.WriteAllBytes(p, data);
        return p;
    }

    private static string Sample() => File(Header("AC1015", 4), LayerTable(("Murs", 1, 0)), "", Line("Murs", 0, 0, 10, 0), Circle("Murs", 5, 5, 2), TextEnt("0", 1, 1, 2.5, "K1"), Ent("SPLINE", Pair(8, "0")));

    [Fact]
    public void Command_is_in_the_file_menu_with_titles_in_both_languages_and_no_default_shortcut()
    {
        using var rig = new Rig();
        var d = rig.Vm().Registry.Find("file.import.dxf");
        d.Should().NotBeNull();
        (d!.Menu, d.Module, d.DefaultShortcut).Should().Be(("Fichier", "F-14", (string?)null));
        Text.Get("cmd.file.import.dxf", Text.English).Should().Be("Import DXF or DWG drawing…");
        Text.Get("cmd.file.import.dxf", Text.French).Should().Be("Importer un dessin DXF ou DWG…");
    }

    [Fact]
    public void With_options_the_import_is_one_undo_step_and_the_result_is_logged()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = rig.Vm(ui);
        var path = Write(rig, "plan.dxf", Bytes(Sample()));
        int steps = vm.Doc.UndoHistory.Count, count = vm.Doc.Count;

        vm.Registry.Execute("file.import.dxf", new DxfImportArgs(path, new DxfImportOptions(null))).Should().BeTrue();

        vm.Doc.UndoHistory.Count.Should().Be(steps + 1);
        vm.Doc.Folios.Should().HaveCount(2);
        vm.Doc.All<GraphicShape>().Should().HaveCount(2);
        vm.Doc.All<TextItem>().Should().HaveCount(1);
        vm.Results.Should().Contain(r => r.Contains("plan.dxf") && r.Contains("2 forme(s)") && r.Contains("1 texte(s)"));
        vm.Results.Should().Contain(r => r.Contains("SPLINE"));
        ui.Messages.Should().BeEmpty();
        vm.Doc.Undo();
        vm.Doc.Count.Should().Be(count);
    }

    [Fact]
    public void Without_options_the_preview_window_opens_and_nothing_is_written()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = rig.Vm(ui);
        var path = Write(rig, "plan.dxf", Bytes(Sample()));
        int count = vm.Doc.Count;
        vm.Registry.Execute("file.import.dxf", new DxfImportArgs(path));
        ui.DxfImportWindows.Should().Equal(path);
        vm.Doc.Count.Should().Be(count);
        vm.Doc.UndoHistory.Should().BeEmpty();
    }

    [Fact]
    public void Without_parameter_the_file_picker_is_used_and_a_cancel_does_nothing()
    {
        using var rig = new Rig();
        var ui = new FakeUi { OpenFile = null };
        var vm = rig.Vm(ui);
        vm.Registry.Execute("file.import.dxf");
        ui.DxfImportWindows.Should().BeEmpty();
        var path = Write(rig, "plan.dxf", Bytes(Sample()));
        ui.OpenFile = path;
        vm.Registry.Execute("file.import.dxf");
        ui.DxfImportWindows.Should().Equal(path);
    }

    [Fact]
    public void Refused_files_show_a_message_and_leave_the_document_alone()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = rig.Vm(ui);
        int count = vm.Doc.Count;
        var opts = new DxfImportOptions(null);
        vm.Registry.Execute("file.import.dxf", new DxfImportArgs(Write(rig, "bin.dxf", Bytes("AutoCAD Binary DXF\r\n\u001a\0").Concat(new byte[20]).ToArray()), opts));
        vm.Registry.Execute("file.import.dxf", new DxfImportArgs(Write(rig, "x.dwg", Bytes("AC1027").Concat(new byte[300]).ToArray()), opts));
        vm.Registry.Execute("file.import.dxf", new DxfImportArgs(Write(rig, "nan.dxf", Bytes(Simple(Ent("LINE", Pair(8, "0"), Pair(10, "NaN"))))), opts));
        vm.Registry.Execute("file.import.dxf", new DxfImportArgs(Write(rig, "empty.dxf", Bytes(Simple(Ent("SPLINE", Pair(8, "0"))))), opts));
        vm.Registry.Execute("file.import.dxf", new DxfImportArgs(Path.Combine(rig.Root, "absent.dxf"), opts));
        ui.Messages.Should().HaveCount(5).And.OnlyContain(m => m.StartsWith("warn: ", StringComparison.Ordinal));
        ui.Messages[0].Should().Contain("DXF ASCII");
        ui.Messages[1].Should().Contain("DWG");
        ui.Messages[2].Should().Contain("ligne");
        vm.Doc.Count.Should().Be(count);
        vm.Doc.UndoHistory.Should().BeEmpty();
    }

    [Fact]
    public void Importing_into_the_active_folio_with_scale_placement_keeps_the_existing_folio_count()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        var path = Write(rig, "plan.dxf", Bytes(Sample()));
        vm.Registry.Execute("file.import.dxf", new DxfImportArgs(path, new DxfImportOptions(vm.ActiveFolio!.FolioId, DxfPlacement.Scale, 1, new Point2(0, 100))));
        vm.Doc.Folios.Should().HaveCount(1);
        vm.Doc.EntitiesOf(vm.ActiveFolio.FolioId).Should().HaveCount(3);
    }
}
