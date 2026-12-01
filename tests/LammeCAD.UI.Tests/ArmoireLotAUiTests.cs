using FluentAssertions;
using LammeCAD.Application.Localization;
using LammeCAD.Domain.Entities;
using LammeCAD.UI.ViewModels;
using Xunit;
using static LammeCAD.TestSupport.LayoutKit;

namespace LammeCAD.UI.Tests;

/// <summary>Lot A armoire : commande « Dimensions d'une porte » (titre fr/en, bouton de la fenêtre d'implantation, une étape d'annulation, refus journalisé).</summary>
public class ArmoireLotAUiTests
{
    private static MainViewModel Vm(Rig rig)
    {
        var vm = rig.Vm(new FakeUi());
        vm.UseCatalog(SymbolCatalog());
        vm.Registry.Execute("layout.panel.place", new NewEnclosureArgs(Cabinet() with { Doors = 2 })).Should().BeTrue();
        return vm;
    }

    [Fact]
    public void The_door_size_command_has_a_title_in_both_languages_and_a_button()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        vm.Registry.Find("layout.door.size").Should().NotBeNull();
        Text.Has("cmd.layout.door.size", Text.English).Should().BeTrue();
        Text.Has("cmd.layout.door.size", Text.French).Should().BeTrue();
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "src/LammeCAD.UI/LayoutWindow.cs"))) dir = dir.Parent;
        File.ReadAllText(Path.Combine(dir!.FullName, "src/LammeCAD.UI/LayoutWindow.cs")).Should().Contain("\"layout.door.size\"");
    }

    [Fact]
    public void The_door_size_command_writes_one_undo_step_and_refuses_a_missing_door()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        var enc = vm.Doc.All<Enclosure>().Single();
        int steps = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("layout.door.size", new DoorSizeArgs(enc.Id, 2, 300, 800)).Should().BeTrue();
        vm.Doc.UndoHistory.Count.Should().Be(steps + 1);
        vm.Doc.Get<Enclosure>(enc.Id)!.DoorSize(2).Should().Be((300, 800));
        vm.Registry.Execute("layout.door.size", new DoorSizeArgs(enc.Id, 3, 300, 800));   // refus journalisé par Guard
        vm.Doc.UndoHistory.Count.Should().Be(steps + 1);
    }
}
