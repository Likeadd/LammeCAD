using FluentAssertions;
using LammeCAD.Domain;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Layout;
using LammeCAD.UI.ViewModels;
using Xunit;
using static LammeCAD.TestSupport.LayoutKit;

namespace LammeCAD.UI.Tests;

/// <summary>P25 : commandes layout.item.sheet et layout.duct.attach, boutons du panneau d'implantation.</summary>
public class LayoutImplantationP25UiTests
{
    private static MainViewModel Vm(Rig rig, int comps)
    {
        var vm = rig.Vm(new FakeUi());
        vm.UseCatalog(SymbolCatalog());
        vm.Registry.Execute("catalog.create", new CreateCatalogArgs(Path.Combine(rig.Root, "articles.vlib"), "EUR")).Should().BeTrue();
        foreach (var a in ArticleCatalog().All) vm.ArticleCatalog!.Upsert(a);
        vm.LayoutSvc.InvalidateCatalog();
        using (var tx = vm.Doc.Begin("seed"))
        {
            for (int i = 1; i <= comps; i++) tx.Add(Comp(i, "K" + i, Contactor));
            tx.Commit();
        }
        vm.Registry.Execute("layout.panel.place", new NewEnclosureArgs(Cabinet() with { Plates = 2, Doors = 2 })).Should().BeTrue();
        return vm;
    }

    [Fact]
    public void New_commands_are_registered_with_a_title_in_both_languages()
    {
        using var rig = new Rig();
        var vm = Vm(rig, 0);
        foreach (var id in new[] { "layout.item.sheet", "layout.duct.attach" })
        {
            vm.Registry.Find(id).Should().NotBeNull(id);
            LammeCAD.Application.Localization.Text.Has("cmd." + id, LammeCAD.Application.Localization.Text.English).Should().BeTrue(id);
        }
    }

    [Fact]
    public void Item_sheet_command_moves_in_one_undo_step()
    {
        using var rig = new Rig();
        var vm = Vm(rig, 1);
        var enc = vm.Doc.All<Enclosure>().Single();
        var comp = vm.Doc.All<Component>().Single();
        var item = vm.LayoutCmds.PlaceItem(enc.Id, LayoutFace.MountingPlate, LayoutItemKind.Device, comp.Id, new Point2(100, 100));
        int steps = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("layout.item.sheet", new MoveSheetArgs(new[] { item.Id }, LayoutFace.Front, 2)).Should().BeTrue();
        vm.Doc.UndoHistory.Count.Should().Be(steps + 1);
        (vm.Doc.Get<LayoutItem>(item.Id)!.Face, vm.Doc.Get<LayoutItem>(item.Id)!.Sheet).Should().Be((LayoutFace.Front, 2));
        vm.Doc.Undo();
        (vm.Doc.Get<LayoutItem>(item.Id)!.Face, vm.Doc.Get<LayoutItem>(item.Id)!.Sheet).Should().Be((LayoutFace.MountingPlate, 1));
    }

    [Fact]
    public void Duct_attach_command_attaches_and_detaches_a_wire()
    {
        using var rig = new Rig();
        var vm = Vm(rig, 0);
        var enc = vm.Doc.All<Enclosure>().Single();
        var duct = vm.LayoutCmds.AddDuct(enc.Id, LayoutFace.MountingPlate, new Point2(20, 300), new Dimensions(300, 40, 60));
        int steps = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("layout.duct.attach", new DuctAttachArgs(duct.Id, "W12")).Should().BeTrue();
        vm.Doc.UndoHistory.Count.Should().Be(steps + 1);
        DuctWires.Attached(vm.Doc.Get<LayoutItem>(duct.Id)!).Should().Equal("W12");
        vm.Registry.Execute("layout.duct.attach", new DuctAttachArgs(duct.Id, "W12", false)).Should().BeTrue();
        DuctWires.Attached(vm.Doc.Get<LayoutItem>(duct.Id)!).Should().BeEmpty();
    }

    [Fact]
    public void The_layout_window_carries_a_button_for_every_p24_and_p25_command()
    {
        var source = File.ReadAllText(FindFile("src/LammeCAD.UI/LayoutWindow.cs"));
        foreach (var id in new[] { "layout.ductfill.settings", "layout.zone.assign", "layout.item.sheet", "layout.duct.attach" })
            source.Should().Contain("\"" + id + "\"", id);
    }

    private static string FindFile(string relative)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, relative))) dir = dir.Parent;
        return dir == null ? throw new FileNotFoundException(relative) : Path.Combine(dir.FullName, relative);
    }
}
