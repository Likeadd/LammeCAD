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

/// <summary>Spec P13 L3-b : commandes de connecteurs au registre (I1, I6, undo exact, refus sans ChangeSet, symétrie).</summary>
public class ConnectorCommandsUiTests
{
    private static readonly string[] Ids =
    {
        "connector.create", "connector.pin.assign", "connector.mate", "connector.unmate", "connector.connections.report",
    };

    private static (MainViewModel Vm, FakeUi Ui) Scene(Rig rig)
    {
        var ui = new FakeUi();
        var vm = rig.Vm(ui);
        vm.UseCatalog(ElectricalScene.Catalog());
        return (vm, ui);
    }

    private static Dictionary<EntityId, string> Snap(MainViewModel vm) => vm.Doc.Entities.ToDictionary(e => e.Id, e => DomainJson.Serialize(e));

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

    private static TerminalStrip Create(MainViewModel vm, string tag, ConnectorGender g, int pins = 2)
    {
        vm.Registry.Execute("connector.create", new ConnectorCreateArgs(tag, g, pins)).Should().BeTrue();
        return vm.Doc.All<TerminalStrip>().Single(s => s.Tag == tag);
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
    public void Create_is_one_named_exact_undo_step_and_through_the_form_too()
    {
        using var rig = new Rig();
        var (vm, ui) = Scene(rig);
        Step(vm, "connector.create", new ConnectorCreateArgs("X10", ConnectorGender.Male, 3), "Nouveau connecteur");
        vm.Doc.All<Terminal>().Count(t => t.StripId == vm.Doc.All<TerminalStrip>().Single().Id).Should().Be(3);

        ui.FormEdit = fields =>
        {
            FakeUi.Fill(fields, Text.Get("p13.l3b.f.tag"), "X11");
            FakeUi.Fill(fields, Text.Get("p13.l3b.f.pins"), "2");
            FakeUi.Fill(fields, Text.Get("p13.l3b.f.first"), "A");
        };
        vm.Registry.Execute("connector.create").Should().BeTrue();
        var x11 = vm.Doc.All<TerminalStrip>().Single(s => s.Tag == "X11");
        TerminalNumbering.Ordered(vm.Doc.Entities.ToList(), x11.Id).Select(t => t.Number).Should().Equal("A", "B");
    }

    [Fact]
    public void Create_with_a_used_tag_warns_and_writes_no_change_set()
    {
        using var rig = new Rig();
        var (vm, ui) = Scene(rig);
        Create(vm, "X10", ConnectorGender.None);
        int steps = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("connector.create", new ConnectorCreateArgs("X10", ConnectorGender.None, 2)).Should().BeTrue();
        ui.Messages.Should().Contain(m => m.StartsWith("warn:") && m.Contains("existe déjà"));
        vm.Doc.UndoHistory.Count.Should().Be(steps);
    }

    [Fact]
    public void Mate_and_unmate_are_single_named_exact_undo_steps_and_keep_the_symmetry()
    {
        using var rig = new Rig();
        var (vm, _) = Scene(rig);
        var a = Create(vm, "X10", ConnectorGender.Male);
        var b = Create(vm, "X11", ConnectorGender.Female);
        var c = Create(vm, "X12", ConnectorGender.Female);
        Step(vm, "connector.mate", new ConnectorMateArgs(a.Id, b.Id), "Apparier les connecteurs");
        vm.Doc.Get<TerminalStrip>(a.Id)!.MateId.Should().Be(b.Id);
        vm.Doc.Get<TerminalStrip>(b.Id)!.MateId.Should().Be(a.Id);
        // B2 : apparier ailleurs libère l'ancien partenaire dans la même étape
        Step(vm, "connector.mate", new ConnectorMateArgs(a.Id, c.Id), "Apparier les connecteurs");
        vm.Doc.Get<TerminalStrip>(b.Id)!.MateId.Should().BeNull();
        Step(vm, "connector.unmate", c.Id, "Désapparier les connecteurs");
        vm.Doc.All<TerminalStrip>().Should().OnlyContain(s => s.MateId == null);
    }

    [Fact]
    public void Refused_mate_reports_the_reason_and_writes_no_change_set()
    {
        using var rig = new Rig();
        var (vm, ui) = Scene(rig);
        var a = Create(vm, "X10", ConnectorGender.Male);
        var b = Create(vm, "X11", ConnectorGender.Male);
        int steps = vm.Doc.UndoHistory.Count;
        var before = Snap(vm);
        vm.Registry.Execute("connector.mate", new ConnectorMateArgs(a.Id, b.Id)).Should().BeTrue();
        ui.Messages.Should().ContainSingle(m => m.StartsWith("warn:") && m.Contains("genre"));
        vm.Doc.UndoHistory.Count.Should().Be(steps);
        Snap(vm).Should().BeEquivalentTo(before);
        // sans sélection exploitable : refus avec message
        vm.SelectLogical(null);
        vm.Registry.Execute("connector.unmate");
        vm.Doc.UndoHistory.Count.Should().Be(steps);
        ui.Messages.Should().HaveCount(2);
    }

    [Fact]
    public void Mate_through_the_form_picks_the_partner_by_tag_from_the_selected_connector()
    {
        using var rig = new Rig();
        var (vm, ui) = Scene(rig);
        var a = Create(vm, "X10", ConnectorGender.Male);
        var b = Create(vm, "X11", ConnectorGender.Female);
        vm.SelectLogical(a.Id);
        ui.FormEdit = fields => FakeUi.Fill(fields, Text.Get("p13.l3b.f.partner"), "X11");
        vm.Registry.Execute("connector.mate").Should().BeTrue();
        vm.Doc.Get<TerminalStrip>(a.Id)!.MateId.Should().Be(b.Id);
        vm.Doc.Get<TerminalStrip>(b.Id)!.MateId.Should().Be(a.Id);
    }

    [Fact]
    public void Pin_assign_links_level_one_in_one_exact_step_and_refuses_a_non_connector_pin()
    {
        using var rig = new Rig();
        var (vm, ui) = Scene(rig);
        var c = Create(vm, "X10", ConnectorGender.Male);
        var pin = TerminalNumbering.Ordered(vm.Doc.Entities.ToList(), c.Id)[0];
        var folio = vm.Doc.All<Folio>().First();
        var sym = new SymbolInstance { Id = EntityId.New(), FolioId = folio.Id, SymbolKey = ElectricalScene.Term };
        using (var tx = vm.Doc.Begin("scène")) { tx.Add(sym); tx.Commit(); }
        Step(vm, "connector.pin.assign", new ConnectorPinAssignArgs(pin.Id, sym.Id), "Affecter la broche du connecteur");
        vm.Doc.Get<Terminal>(pin.Id)!.Levels[0].Symbol.Should().Be(new SymbolLink(sym.Id));

        var block = vm.TerminalSvc.CreateStrip("X1");
        var bt = vm.TerminalSvc.AddTerminals(block.Id, 1)[0];
        int steps = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("connector.pin.assign", new ConnectorPinAssignArgs(bt.Id, sym.Id)).Should().BeTrue();
        ui.Messages.Should().Contain(m => m.StartsWith("warn:") && m.Contains("connecteur"));
        vm.Doc.UndoHistory.Count.Should().Be(steps);
    }

    [Fact]
    public void Connection_list_writes_no_change_set_and_exports_to_csv()
    {
        using var rig = new Rig();
        var (vm, ui) = Scene(rig);
        var a = Create(vm, "X10", ConnectorGender.Male, 2);
        var b = Create(vm, "X11", ConnectorGender.Female, 2);
        vm.Registry.Execute("connector.mate", new ConnectorMateArgs(a.Id, b.Id));
        var path = Path.Combine(Path.GetTempPath(), "lammecad-l3b-" + Guid.NewGuid().ToString("N") + ".csv");
        try
        {
            int steps = vm.Doc.UndoHistory.Count;
            vm.Registry.Execute("connector.connections.report", new ConnectorReportArgs(path)).Should().BeTrue();
            vm.LastConnectorList!.Pairs.Should().ContainSingle();
            File.ReadAllText(path).Should().Contain("X10").And.Contain("X11");
            vm.Registry.Execute("connector.connections.report").Should().BeTrue();
            ui.Messages.Should().BeEmpty();
            vm.Doc.UndoHistory.Count.Should().Be(steps);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Review_m5_pin_assign_shows_the_connector_issues()
    {
        using var rig = new Rig();
        var (vm, _) = Scene(rig);
        var a = Create(vm, "X10", ConnectorGender.Male);
        var b = Create(vm, "X11", ConnectorGender.Female);
        vm.Registry.Execute("connector.mate", new ConnectorMateArgs(a.Id, b.Id));
        vm.TerminalSvc.RemoveStrip(b.Id);
        var pin = TerminalNumbering.Ordered(vm.Doc.Entities.ToList(), a.Id)[0];
        var sym = new SymbolInstance { Id = EntityId.New(), FolioId = vm.Doc.All<Folio>().First().Id, SymbolKey = ElectricalScene.Term };
        using (var tx = vm.Doc.Begin("scène")) { tx.Add(sym); tx.Commit(); }
        vm.Registry.Execute("connector.pin.assign", new ConnectorPinAssignArgs(pin.Id, sym.Id)).Should().BeTrue();
        vm.ElectricalIssues.Should().Contain(i => i.Origin == ElectricalIssueRow.ConnectorOrigin && i.Subject == "X10");
    }

    [Fact]
    public void A_dangling_mate_after_deleting_a_connector_shows_in_the_connector_issues()
    {
        using var rig = new Rig();
        var (vm, _) = Scene(rig);
        var a = Create(vm, "X10", ConnectorGender.Male);
        var b = Create(vm, "X11", ConnectorGender.Female);
        vm.Registry.Execute("connector.mate", new ConnectorMateArgs(a.Id, b.Id));
        vm.TerminalSvc.RemoveStrip(b.Id);
        vm.Registry.Execute("connector.connections.report").Should().BeTrue();
        vm.ElectricalIssues.Should().Contain(i => i.Origin == ElectricalIssueRow.ConnectorOrigin && i.Subject == "X10");
    }
}
