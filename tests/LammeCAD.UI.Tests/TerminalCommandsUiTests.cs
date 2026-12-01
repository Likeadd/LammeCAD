using FluentAssertions;
using LammeCAD.Application.Commands;
using LammeCAD.Application.Localization;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Terminals;
using LammeCAD.TestSupport;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests;

/// <summary>Spec P13 L3-a : commandes de borniers au registre (I1, I6, undo exact, refus sans ChangeSet).</summary>
public class TerminalCommandsUiTests
{
    private static readonly string[] Ids =
    {
        "terminal.bridge.add", "terminal.bridge.remove", "terminal.jumper.add", "terminal.jumper.remove", "terminal.reorder", "terminal.strip.report", "terminal.check",
    };

    private static (MainViewModel Vm, FakeUi Ui, TerminalStrip X1, IReadOnlyList<Terminal> T) Scene(Rig rig, int n = 5)
    {
        var ui = new FakeUi();
        var vm = rig.Vm(ui);
        vm.UseCatalog(ElectricalScene.Catalog());
        var x1 = vm.TerminalSvc.CreateStrip("X1");
        var t = vm.TerminalSvc.AddTerminals(x1.Id, n);
        return (vm, ui, x1, t);
    }

    private static Dictionary<EntityId, string> Snap(MainViewModel vm) => vm.Doc.Entities.ToDictionary(e => e.Id, e => DomainJson.Serialize(e));

    /// <summary>Une commande = une étape d'annulation nommée, annulation exacte, rétablissement exact.</summary>
    private static void Step(MainViewModel vm, string command, object? p, string undoName)
    {
        var before = Snap(vm);
        int steps = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute(command, p).Should().BeTrue(command);
        vm.Doc.UndoHistory.Count.Should().Be(steps + 1, $"{command} : une seule étape");
        vm.Doc.UndoName.Should().Be(undoName);
        var after = Snap(vm);
        after.Should().NotEqual(before);
        vm.Doc.Undo();
        Snap(vm).Should().BeEquivalentTo(before, $"{command} : annulation");
        vm.Doc.Redo();
        Snap(vm).Should().BeEquivalentTo(after, $"{command} : rétablissement");
    }

    [Fact]
    public void I6_commands_have_fr_en_titles_and_no_default_shortcut_and_live_in_the_strip_menu()
    {
        using var rig = new Rig();
        var reg = rig.Vm().Registry;
        foreach (var id in Ids)
        {
            reg.Find(id).Should().NotBeNull(id);
            reg.Find(id)!.DefaultShortcut.Should().BeNull(id);
            reg.Find(id)!.Menu.Should().Be("Borniers/Connecteurs");
            using (Text.Use(Text.French)) Text.Get("cmd." + id).Should().NotBe("cmd." + id);
            using (Text.Use(Text.English)) Text.Get("cmd." + id).Should().NotBe("cmd." + id);
        }
        reg.All.Select(d => CommandRegistry.Normalize(d.DefaultShortcut)).Where(s => s != null).Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public void Bridge_add_and_remove_are_single_named_exact_undo_steps()
    {
        using var rig = new Rig();
        var (vm, _, x1, t) = Scene(rig);
        Step(vm, "terminal.bridge.add", new BridgeAddArgs(t.Take(3).Select(x => x.Id).ToList()), "Ajouter un pont");
        vm.Doc.All<Terminal>().Count(x => x.Levels[0].Bridge == "P1").Should().Be(3);
        Step(vm, "terminal.bridge.remove", new StripLabelArgs(x1.Id, "P1"), "Retirer le pont");
        vm.Doc.All<Terminal>().Should().OnlyContain(x => x.Levels[0].Bridge == "");
    }

    [Fact]
    public void Refused_bridge_reports_the_reason_and_writes_no_change_set()
    {
        using var rig = new Rig();
        var (vm, ui, _, t) = Scene(rig);
        vm.Registry.Execute("terminal.bridge.add", new BridgeAddArgs(new[] { t[0].Id, t[2].Id }));
        int steps = vm.Doc.UndoHistory.Count;
        var before = Snap(vm);
        vm.Registry.Execute("terminal.bridge.add", new BridgeAddArgs(new[] { t[1].Id, t[3].Id })).Should().BeTrue();
        ui.Messages.Should().Contain(m => m.StartsWith("warn:") && m.Contains("chevauche"));
        vm.Doc.UndoHistory.Count.Should().Be(steps);
        Snap(vm).Should().BeEquivalentTo(before);
        // sans sélection exploitable : refus avec message
        vm.Registry.Execute("terminal.bridge.add");
        vm.Doc.UndoHistory.Count.Should().Be(steps);
        ui.Messages.Should().HaveCount(2);
    }

    [Fact]
    public void Jumper_add_and_remove_are_single_named_exact_undo_steps()
    {
        using var rig = new Rig();
        var (vm, _, x1, t) = Scene(rig);
        Step(vm, "terminal.jumper.add", new JumperAddArgs(new[] { (t[0].Id, 1), (t[3].Id, 1) }), "Ajouter un cavalier");
        vm.Doc.All<Terminal>().SelectMany(x => x.Levels).Count(l => l.Jumper == "C1").Should().Be(2);
        Step(vm, "terminal.jumper.remove", new StripLabelArgs(x1.Id, "C1"), "Retirer le cavalier");
    }

    [Fact]
    public void Reorder_is_one_step_and_a_bridge_breaking_move_is_refused_with_the_bridges_listed()
    {
        using var rig = new Rig();
        var (vm, ui, x1, t) = Scene(rig);
        Step(vm, "terminal.reorder", new ReorderArgs(x1.Id, new[] { t[4].Id }, 0), "Réordonner les bornes");
        vm.Doc.All<Terminal>().Select(x => x.Order).Order().Should().Equal(10, 20, 30, 40, 50);

        vm.Registry.Execute("terminal.bridge.add", new BridgeAddArgs(new[] { t[0].Id, t[1].Id }));
        vm.Registry.Execute("terminal.bridge.add", new BridgeAddArgs(new[] { t[2].Id, t[3].Id }));
        int steps = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("terminal.reorder", new ReorderArgs(x1.Id, new[] { t[2].Id }, 2));
        vm.Doc.UndoHistory.Count.Should().Be(steps, "refus : aucun ChangeSet");
        ui.Messages.Last().Should().Contain("rompt le pont");
        Step(vm, "terminal.reorder", new ReorderArgs(x1.Id, new[] { t[2].Id }, 2, DropBrokenBridges: true), "Réordonner les bornes");
    }

    [Fact]
    public void Scoped_auto_numbering_with_a_strip_argument_leaves_the_other_strip_alone()
    {
        using var rig = new Rig();
        var (vm, _, x1, _) = Scene(rig, 2);
        var x2 = vm.TerminalSvc.CreateStrip("X2");
        vm.TerminalSvc.AddTerminals(x2.Id, 2);
        using (var tx = vm.Doc.Begin("scramble"))
        {
            foreach (var t in vm.Doc.All<Terminal>().ToList()) tx.Update(t with { Number = "Z" });
            tx.Commit();
        }
        vm.Registry.Execute("terminal.number.auto", new AutoNumberArgs(true, x2.Id)).Should().BeTrue();
        vm.Doc.All<Terminal>().Where(t => t.StripId == x1.Id).Should().OnlyContain(t => t.Number == "Z");
        vm.Doc.All<Terminal>().Where(t => t.StripId == x2.Id).Select(t => t.Number).Should().BeEquivalentTo("1", "2");
        vm.Registry.Execute("terminal.number.auto", true);
        vm.Doc.All<Terminal>().Where(t => t.StripId == x1.Id).Select(t => t.Number).Should().BeEquivalentTo("1", "2");
    }

    [Fact]
    public void Strip_report_and_check_write_no_change_set_and_the_report_exports_to_csv()
    {
        using var rig = new Rig();
        var (vm, ui, x1, _) = Scene(rig, 3);
        using var dir = new TempFolder();
        var path = Path.Combine(dir.Path, "x1.csv");
        int steps = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("terminal.strip.report", new StripReportArgs(x1.Id, path)).Should().BeTrue();
        vm.LastStripReport!.Rows.Should().HaveCount(3);
        File.ReadAllText(path).Should().Contain("X1:1");
        vm.Registry.Execute("terminal.check").Should().BeTrue();
        ui.Messages.Should().BeEmpty();
        vm.Doc.UndoHistory.Count.Should().Be(steps);
    }

    private sealed class TempFolder : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "lammecad-l3a-" + Guid.NewGuid().ToString("N"));
        public TempFolder() => Directory.CreateDirectory(Path);
        public void Dispose() { try { Directory.Delete(Path, true); } catch (IOException) { } }
    }
}
