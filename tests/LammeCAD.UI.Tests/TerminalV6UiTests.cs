using FluentAssertions;
using LammeCAD.Application.Localization;
using LammeCAD.Application.Tools;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Terminals;
using LammeCAD.TestSupport;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests;

/// <summary>ADR-0023 : commandes de bornier (emplacements de pont, étages, renumérotation, méthodes, configurations, pose depuis le bornier).</summary>
public class TerminalV6UiTests
{
    private static readonly string[] Ids =
    {
        "terminal.jumper.convert", "terminal.renumber.from", "terminal.levels.naming", "terminal.capacity",
        "terminal.method.edit", "terminal.method.update", "terminal.genconfig", "terminal.place",
    };

    private static (MainViewModel Vm, FakeUi Ui, TerminalStrip X1, IReadOnlyList<Terminal> T) Scene(Rig rig, int n = 4, int levels = 1)
    {
        var ui = new FakeUi();
        var vm = rig.Vm(ui);
        vm.UseCatalog(ElectricalScene.Catalog());
        var x1 = vm.TerminalSvc.CreateStrip("X1");
        var t = vm.TerminalSvc.AddTerminals(x1.Id, n, levels: levels);
        return (vm, ui, x1, t);
    }

    [Fact]
    public void Commands_are_registered_with_fr_en_titles_in_the_strip_menu()
    {
        using var rig = new Rig();
        var reg = rig.Vm().Registry;
        foreach (var id in Ids)
        {
            reg.Find(id).Should().NotBeNull(id);
            reg.Find(id)!.Menu.Should().Be("Borniers/Connecteurs");
            reg.Find(id)!.DefaultShortcut.Should().BeNull(id);
            using (Text.Use(Text.French)) Text.Get("cmd." + id).Should().NotBe("cmd." + id);
            using (Text.Use(Text.English)) Text.Get("cmd." + id).Should().NotBe("cmd." + id);
        }
        foreach (var key in new[] { "t6.order.per", "t6.f.root", "t6.place.click", "t6.slot.title", "t6.gen.saved" })
            using (Text.Use(Text.English)) Text.Get(key).Should().NotBe(key);
    }

    [Fact]
    public void Commands_with_arguments_change_the_project_in_one_step()
    {
        using var rig = new Rig();
        var (vm, _, x1, t) = Scene(rig, levels: 2);
        int steps = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("terminal.levels.naming", new LevelNamingArgs(x1.Id, "A", LevelOrder.AcrossTerminals)).Should().BeTrue();
        vm.Doc.Get<Terminal>(t[1].Id)!.Levels.Select(l => l.Name).Should().Equal("C", "D");
        vm.Registry.Execute("terminal.renumber.from", new RenumberFromArgs(t[2].Id, "50")).Should().BeTrue();
        vm.Doc.Get<Terminal>(t[3].Id)!.Number.Should().Be("51");
        vm.Registry.Execute("terminal.capacity", new TerminalCapacityArgs(t.Select(x => x.Id).ToList(), 2, 2, 4)).Should().BeTrue();
        vm.Registry.Execute("terminal.bridge.add", new BridgeAddArgs(t.Take(2).Select(x => x.Id).ToList(), 1, null, "R2")).Should().BeTrue();
        vm.Doc.Get<Terminal>(t[0].Id)!.Levels[0].BridgeAt("R2").Should().Be("P1");
        vm.Registry.Execute("terminal.jumper.add", new JumperAddArgs(new[] { (t[2].Id, 1), (t[3].Id, 1) })).Should().BeTrue();
        vm.Registry.Execute("terminal.jumper.convert", new StripLabelArgs(x1.Id)).Should().BeTrue();
        vm.Doc.Get<Terminal>(t[2].Id)!.Levels[0].Jumper.Should().BeEmpty();
        vm.Doc.UndoHistory.Count.Should().Be(steps + 6);
    }

    [Fact]
    public void Method_and_generation_forms_save_settings_and_update_applies_them()
    {
        using var rig = new Rig();
        var (vm, ui, x1, _) = Scene(rig, levels: 2);
        ui.FormEdit = f =>
        {
            FakeUi.Fill(f, Text.Get("t6.f.root"), "X");
            FakeUi.Fill(f, Text.Get("t6.f.firstlevel"), "a");
            FakeUi.Fill(f, Text.Get("t6.f.wires"), "3");
        };
        vm.Registry.Execute("terminal.method.edit").Should().BeTrue();
        vm.TerminalSvc.RootDefaults.Should().ContainSingle(d => d.Root == "X" && d.MaxWiresPerSide == 3);

        vm.Registry.Execute("terminal.method.update", x1.Id).Should().BeTrue();
        vm.Doc.All<Terminal>().Should().OnlyContain(t => t.MaxWiresPerSide == 3 && t.Levels[0].Name == "a");

        ui.FormEdit = f => { FakeUi.Fill(f, Text.Get("t6.f.name"), "A4"); FakeUi.Fill(f, Text.Get("t6.f.width"), "210"); };
        vm.Registry.Execute("terminal.genconfig").Should().BeTrue();
        vm.TerminalSvc.DefaultFolioConfig!.Options.Width.Should().Be(210);

        ui.FormEdit = f => FakeUi.Fill(f, Text.Get("t6.f.root"), "x1");
        int steps = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("terminal.method.edit");
        vm.Doc.UndoHistory.Count.Should().Be(steps, "racine invalide : rien n'est écrit");
        ui.Messages.Should().Contain(m => m.StartsWith("form:"));
    }

    [Fact]
    public void Placing_from_the_strip_arms_the_insert_tool_and_links_the_placed_symbol()
    {
        using var rig = new Rig();
        var (vm, ui, x1, t) = Scene(rig, n: 2);
        vm.Registry.Execute("terminal.place", new TerminalPlaceArgs(t[1].Id)).Should().BeTrue();
        var tool = vm.ActiveFolio!.Tool.Should().BeOfType<InsertSymbolTool>().Subject;
        int steps = vm.Doc.UndoHistory.Count;
        tool.PointerDown(new PointerInfo(new Point2(100, 100)));
        vm.Doc.UndoHistory.Count.Should().Be(steps + 1, "pose et lien : une seule étape");
        var link = vm.Doc.Get<Terminal>(t[1].Id)!.Levels[0].Symbol;
        link.Should().NotBeNull();
        vm.Doc.Get<SymbolInstance>(link!.Symbol)!.Tag.Should().Be("X1");
        tool.Completed.Should().BeTrue("une seule pose");
        vm.TerminalSvc.UnplacedLevels(x1.Id).Select(x => x.Terminal.Id).Should().Equal(t[0].Id);
        _ = ui;
    }

    [Fact]
    public void A_second_click_after_a_single_placement_does_nothing()
    {
        using var rig = new Rig();
        var (vm, _, _, t) = Scene(rig, n: 2);
        vm.Registry.Execute("terminal.place", new TerminalPlaceArgs(t[0].Id)).Should().BeTrue();
        var tool = (InsertSymbolTool)vm.ActiveFolio!.Tool;
        vm.ActiveFolio.PointerDown(new Point2(100, 100), System.Windows.Input.ModifierKeys.None);
        vm.ActiveFolio.Tool.Should().NotBeSameAs(tool, "retour à la sélection après la pose unique");
        int steps = vm.Doc.UndoHistory.Count;
        tool.PointerDown(new PointerInfo(new Point2(140, 100)));
        vm.Doc.UndoHistory.Count.Should().Be(steps);
        vm.Doc.All<SymbolInstance>().Should().ContainSingle();
    }
}
