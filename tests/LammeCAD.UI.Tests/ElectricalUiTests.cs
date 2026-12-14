using FluentAssertions;
using LammeCAD.Application.Cables;
using LammeCAD.Application.Plc;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Plc;
using LammeCAD.Domain.Terminals;
using LammeCAD.TestSupport;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests;

public class ElectricalUiTests
{
    private static MainViewModel Vm(Rig rig, FakeUi? ui = null)
    {
        var vm = rig.Vm(ui);
        vm.UseCatalog(ElectricalScene.Catalog());
        return vm;
    }

    private static Dictionary<EntityId, string> Snap(MainViewModel vm) => vm.Doc.Entities.ToDictionary(e => e.Id, e => DomainJson.Serialize(e));

    /// <summary>Exécute une commande du registre : une étape d'annulation, annulation exacte, rétablissement exact.</summary>
    private static void Step(MainViewModel vm, string command, object? p = null)
    {
        var before = Snap(vm);
        int steps = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute(command, p).Should().BeTrue(command);
        vm.Doc.UndoHistory.Count.Should().Be(steps + 1, $"{command} : une seule étape d'annulation");
        var after = Snap(vm);
        after.Should().NotEqual(before);
        vm.Doc.Undo();
        Snap(vm).Should().BeEquivalentTo(before, $"{command} : annulation");
        vm.Doc.Redo();
        Snap(vm).Should().BeEquivalentTo(after, $"{command} : rétablissement");
    }

    private static List<Terminal> Ordered(MainViewModel vm, EntityId strip) => TerminalNumbering.Ordered(vm.Doc.Entities.ToList(), strip).ToList();

    [Fact]
    public void Acceptance_P5_strip_cable_plc_through_the_registry_with_full_undo_redo()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = Vm(rig, ui);
        var folio = vm.Folios[0].FolioId;
        var d = ElectricalScene.DrawCabling(vm.Doc, folio);

        // bornier X1, 6 bornes numérotées, pont sur les bornes 1-2-3
        Step(vm, "terminal.strip.new", "X1");
        var x1 = vm.Doc.All<TerminalStrip>().Single();
        Step(vm, "terminal.add", new AddTerminalsArgs(6));
        var t = Ordered(vm, x1.Id);
        t.Select(x => x.Number).Should().Equal("1", "2", "3", "4", "5", "6");
        Step(vm, "terminal.bridge", new BridgeArgs(t.Take(3).Select(x => x.Id).ToList(), "B1"));
        Ordered(vm, x1.Id).Take(3).Should().OnlyContain(x => x.Levels[0].Bridge == "B1");

        // X2 : 4 bornes, liées aux symboles du dessin (X1 : 4 premières bornes)
        Step(vm, "terminal.strip.new", new NewStripArgs("X2"));
        var x2 = vm.Doc.All<TerminalStrip>().Single(s => s.Tag == "X2");
        Step(vm, "terminal.add", new AddTerminalsArgs(4, x2.Id));
        Step(vm, "terminal.assign-symbols", new AssignSymbolsArgs(t.Take(4).Select(x => x.Id).ToList(), d.Top.Select(s => s.Id).ToList()));
        Step(vm, "terminal.assign-symbols", new AssignSymbolsArgs(Ordered(vm, x2.Id).Select(x => x.Id).ToList(), d.Bottom.Select(s => s.Id).ToList()));

        // câble W1 4G2,5 : 4 âmes GNYE BN BK GY affectées à 4 fils
        Step(vm, "cable.new", new NewCableArgs(new CableSpec("W1", 4, 2.5, true), "", x1.Id, x2.Id));
        var w1 = vm.Doc.All<Cable>().Single();
        vm.CableSvc.CoresOf(w1.Id).Select(k => k.Color).Should().Equal("GNYE", "BN", "BK", "GY");
        Step(vm, "cable.assign-cores", new AssignCoresArgs(w1.Id, d.Wires.Select(w => w.Id).ToList()));
        vm.Registry.Execute("cable.check").Should().BeTrue();
        vm.ElectricalIssues.Where(i => i.Origin == ElectricalIssueRow.CableOrigin).Should().BeEmpty();

        // une âme manquante : l'anomalie apparaît, puis disparaît à l'annulation
        var core4 = vm.CableSvc.CoresOf(w1.Id)[3];
        vm.CableSvc.SetWire(core4.Id, null);
        vm.Registry.Execute("cable.check");
        vm.ElectricalIssues.Should().ContainSingle(i => i.Origin == ElectricalIssueRow.CableOrigin && i.SubjectId == core4.Id && i.KindText == "Âme non affectée");
        vm.Doc.Undo();
        vm.Registry.Execute("cable.check");
        vm.ElectricalIssues.Where(i => i.Origin == ElectricalIssueRow.CableOrigin).Should().BeEmpty();

        // folio de bornier
        Step(vm, "terminal.strip.generate", x1.Id);
        vm.Doc.Folios.Count(f => f.Kind == FolioKind.Terminal).Should().Be(1);
        var snap = Snap(vm);
        vm.Registry.Execute("terminal.strip.generate", x1.Id).Should().BeTrue();
        Snap(vm).Should().BeEquivalentTo(snap, "régénération idempotente");
        // vue schéma : folio à jour affiché, rien n'est écrit
        int undo = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("terminal.diagram.view", x1.Id).Should().BeTrue();
        vm.Doc.UndoHistory.Count.Should().Be(undo);
        vm.ActiveFolio!.FolioId.Should().Be(vm.Doc.Folios.Single(f => f.Kind == FolioKind.Terminal).Id);
        vm.Results.Last().Should().Contain("X1");
        // vue schéma de X2 jamais générée : son folio est créé puis affiché (une étape)
        vm.Registry.Execute("terminal.diagram.view", x2.Id).Should().BeTrue();
        vm.Doc.UndoHistory.Count.Should().Be(undo + 1);
        vm.Doc.Folios.Count(f => f.Kind == FolioKind.Terminal).Should().Be(2);
        vm.Doc.Undo();

        // liste de raccordement en tableau
        vm.Registry.Execute("report.connections");
        vm.ConnectionRows.Should().Contain(r => r.Kind == "Bornier" && r.List == "X1" && r.Side == "B" && r.To.StartsWith("X2:") && r.Cable == "W1");

        // automate : carte 16 DI, 4 entrées affectées, adressage, folio d'E/S
        Step(vm, "plc.new", "A1");
        var plc = vm.Doc.All<PlcDevice>().Single();
        vm.PlcSvc.AddModule(plc.Id, vm.PlcTemplates.Files[0].Find("gen.di16")!);
        var pts = vm.PlcSvc.PointsOf(vm.Doc.All<IoModule>().Single().Id);
        var inputs = ElectricalScene.DrawPlcInputs(vm.Doc, folio);
        Step(vm, "plc.assign-symbols", new AssignSymbolsArgs(pts.Take(4).Select(p => p.Id).ToList(), inputs.Select(s => s.Id).ToList()));
        Step(vm, "plc.address.auto");
        var addressed = vm.PlcSvc.PointsOf(vm.Doc.All<IoModule>().Single().Id);
        addressed[0].Address.Should().Be("%IX0.0");
        addressed[15].Address.Should().Be("%IX1.7");
        vm.ElectricalIssues.Count(i => i.Origin == ElectricalIssueRow.PlcOrigin && i.KindText == "Voie non affectée").Should().Be(12);
        Step(vm, "plc.io.generate", plc.Id);
        vm.Doc.Folios.Count(f => f.Kind == FolioKind.Plc).Should().BeGreaterThan(0);
        var snap2 = Snap(vm);
        vm.Registry.Execute("plc.io.generate", plc.Id);
        Snap(vm).Should().BeEquivalentTo(snap2);

        // tout annuler jusqu'à l'état initial puis tout rétablir
        var final = Snap(vm);
        while (vm.Doc.CanUndo) vm.Doc.Undo();
        vm.Doc.Entities.Any(e => e is TerminalStrip or Terminal or Cable or CableCore or PlcDevice or IoModule or IoPoint).Should().BeFalse();
        vm.Doc.Folios.Should().HaveCount(1);
        while (vm.Doc.CanRedo) vm.Doc.Redo();
        Snap(vm).Should().BeEquivalentTo(final);
        ui.Messages.Should().BeEmpty();
    }

    [Fact]
    public void Wizard_command_applies_the_plc_in_one_step_and_cancel_writes_nothing()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = Vm(rig, ui);
        ui.WizardEdit = w => false;
        int steps = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("plc.io.wizard").Should().BeTrue();
        vm.Doc.UndoHistory.Count.Should().Be(steps);

        ui.WizardEdit = w =>
        {
            w.PlcTag = "A5";
            w.Cards.Add(new WizardCard(w.Template!.Find("gen.di16")!, 1));
            return true;
        };
        Step(vm, "plc.io.wizard");
        vm.Doc.All<PlcDevice>().Single().Tag.Should().Be("A5");
        vm.Doc.All<IoPoint>().Should().HaveCount(16).And.OnlyContain(p => p.Address.Length > 0);
        vm.Trees.Plcs.Should().ContainSingle().Which.Children.Should().ContainSingle();
    }

    [Fact]
    public void Properties_panel_edits_logical_objects_by_transaction_and_refuses_invalid_values()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        vm.Registry.Execute("terminal.strip.new", "X1");
        vm.Registry.Execute("terminal.add", new AddTerminalsArgs(2));
        var t = vm.Doc.All<Terminal>().OrderBy(x => x.Order).ToList();
        vm.SelectLogical(t[0].Id);
        vm.Properties.Header.Should().Be("X1:1");

        int steps = vm.Doc.UndoHistory.Count;
        Row(vm, "Niveau 1 : pont").Text = "PX";
        vm.Doc.Get<Terminal>(t[0].Id)!.Levels[0].Bridge.Should().Be("PX");
        Row(vm, "Niveaux").Text = "3";
        vm.Doc.Get<Terminal>(t[0].Id)!.Levels.Count.Should().Be(3);
        vm.Properties.Rows.Select(r => r.Name).Should().Contain("Niveau 3 : nom");
        Row(vm, "Niveau 2 : nom").Text = "B2";
        Row(vm, "Numéro").Text = "7";
        vm.Doc.Get<Terminal>(t[0].Id)!.Number.Should().Be("7");
        vm.Doc.UndoHistory.Count.Should().Be(steps + 4, "une transaction par modification");

        Row(vm, "Niveaux").Text = "17";
        vm.Doc.Get<Terminal>(t[0].Id)!.Levels.Count.Should().Be(3, "valeur refusée, rien d'écrit");
        vm.Doc.UndoHistory.Count.Should().Be(steps + 4);
        vm.Doc.Undo();
        vm.Doc.Get<Terminal>(t[0].Id)!.Number.Should().Be("1");

        // couleur et commentaire d'âme / voie
        vm.Registry.Execute("cable.new", "W1 3G1,5");
        var core = vm.Doc.All<CableCore>().OrderBy(k => k.Index).First();
        vm.SelectLogical(core.Id);
        Row(vm, "Color").Text = "BU";
        vm.Doc.Get<CableCore>(core.Id)!.Color.Should().Be("BU");
        Row(vm, "Fil").ReadOnly.Should().BeTrue();

        vm.Registry.Execute("plc.new", "A1");
        var plc = vm.Doc.All<PlcDevice>().Single();
        var mod = vm.PlcSvc.AddModule(plc.Id, vm.PlcTemplates.Files[0].Find("gen.di16")!);
        var pt = vm.PlcSvc.PointsOf(mod.Id)[2];
        vm.SelectLogical(pt.Id);
        Row(vm, "Comment").Text = "Bouton marche";
        Row(vm, "Address").Text = "%IX9.9";
        Row(vm, "AddressLocked").Text = "true";
        var edited = vm.Doc.Get<IoPoint>(pt.Id)!;
        (edited.Comment, edited.Address, edited.AddressLocked).Should().Be(("Bouton marche", "%IX9.9", true));
    }

    private static PropertyRow Row(MainViewModel vm, string name) => vm.Properties.Rows.Single(r => r.Name == name);

    [Fact]
    public void Trees_follow_the_document_and_double_click_navigates_to_the_drawing()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        var folio = vm.Folios[0];
        var d = ElectricalScene.DrawCabling(vm.Doc, folio.FolioId, 2);
        vm.Registry.Execute("terminal.strip.new", "X1");
        vm.Registry.Execute("terminal.add", new AddTerminalsArgs(2));
        vm.Trees.Strips.Should().ContainSingle().Which.Children.Should().HaveCount(2);
        vm.Trees.Strips[0].Children[0].Text.Should().Contain("non dessinée");
        var t = Ordered(vm, vm.Doc.All<TerminalStrip>().Single().Id);
        vm.Trees.Navigate(vm.Trees.Strips[0].Children[0]).Should().BeFalse("borne non dessinée");

        vm.Registry.Execute("terminal.assign-symbols", new AssignSymbolsArgs(t.Select(x => x.Id).ToList(), d.Top.Select(s => s.Id).ToList()));
        vm.Trees.Strips[0].Children[0].Text.Should().NotContain("non dessinée");
        vm.Trees.Navigate(vm.Trees.Strips[0].Children[1]).Should().BeTrue();
        vm.ActiveFolio!.Selection.Ids.Should().Equal(d.Top[1].Id);

        // suppression de la sélection de dessin : le panneau repasse au dessin
        vm.ActiveFolio.Selection.Clear();
        vm.Properties.Header.Should().Be("Folio");

        vm.Registry.Execute("terminal.strip.delete").Should().BeTrue();
        vm.Trees.Strips.Should().BeEmpty();
        vm.Doc.Undo();
        vm.Trees.Strips.Should().HaveCount(1);
    }

    [Fact]
    public void Terminal_issues_are_listed_and_navigation_handles_drawn_and_undrawn_subjects()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        var d = ElectricalScene.DrawCabling(vm.Doc, vm.Folios[0].FolioId, 2);
        vm.Registry.Execute("terminal.strip.new", "X1");
        vm.Registry.Execute("terminal.add", new AddTerminalsArgs(2));
        var t = Ordered(vm, vm.Doc.All<TerminalStrip>().Single().Id);
        vm.Registry.Execute("terminal.assign-symbols", new AssignSymbolsArgs(new[] { t[0].Id }, new[] { d.Top[0].Id }));
        using (var tx = vm.Doc.Begin("numéro en double"))
        {
            foreach (var x in t) tx.Update(vm.Doc.Get<Terminal>(x.Id)! with { Number = "1", NumberLocked = true });
            tx.Commit();
        }
        vm.Registry.Execute("terminal.number.auto", true);
        var rows = vm.ElectricalIssues.Where(i => i.Origin == ElectricalIssueRow.TerminalOrigin && i.KindText == "Numéro de borne en double").ToList();
        rows.Should().HaveCount(2);
        vm.NavigateTo(rows.Single(r => r.Target != null)).Should().BeTrue();
        vm.ActiveFolio!.Selection.Ids.Should().Equal(d.Top[0].Id);
        vm.NavigateTo(rows.Single(r => r.Target == null)).Should().BeTrue("objet non dessiné : sélection logique");
        vm.SelectedLogical.Should().Be(rows.Single(r => r.Target == null).SubjectId);
        vm.Registry.Execute("terminal.strip.delete").Should().BeTrue();
        vm.NavigateTo(rows.Single(r => r.Target == null)).Should().BeFalse("anomalie périmée");
    }

    [Fact]
    public void Commands_are_in_the_three_p5_menus_and_refuse_bad_input_with_a_message()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = Vm(rig, ui);
        foreach (var id in new[] { "terminal.strip.new", "terminal.add", "terminal.number.auto", "terminal.bridge", "terminal.strip.generate", "terminal.diagram.view", "cable.new",
                     "cable.assign-cores", "cable.check", "plc.new", "plc.io.wizard", "plc.address.auto", "plc.io.generate", "report.connections" })
            vm.Registry.Find(id).Should().NotBeNull(id);
        vm.Registry.All.Select(c => c.Menu).Distinct().Should().Contain(new[] { "Borniers/Connecteurs", "Fils/Câbles", "Automates" });
        vm.Registry.CanExecute("terminal.add").Should().BeFalse("aucun bornier");

        vm.Registry.Execute("terminal.strip.new", "X1");
        vm.Registry.Execute("terminal.strip.new", "X1");
        ui.Messages.Should().ContainSingle().Which.Should().Contain("existe déjà");
        vm.Registry.Execute("terminal.add", new AddTerminalsArgs(0));
        ui.Messages.Should().HaveCount(2);
        ui.Prompt = "n'importe quoi";
        vm.Registry.Execute("cable.new");
        ui.Messages.Should().HaveCount(3);
        ui.Prompt = "W9 2x1,5";
        vm.Registry.Execute("cable.new");
        vm.Doc.All<Cable>().Single().Tag.Should().Be("W9");
        vm.Doc.All<CableCore>().Should().HaveCount(2);
    }

    [Fact]
    public void Connection_report_and_issues_reset_with_a_new_document()
    {
        using var rig = new Rig();
        var ui = new FakeUi { YesNoCancel = false };
        var vm = Vm(rig, ui);
        vm.Registry.Execute("terminal.strip.new", "X1");
        vm.Registry.Execute("terminal.add", new AddTerminalsArgs(2));
        vm.Registry.Execute("report.connections");
        vm.ConnectionRows.Should().HaveCount(2, "un niveau sans cible = une ligne");
        vm.ConnectionSummary.Should().Be("Raccordement (2)");
        vm.Registry.Execute("file.new");
        vm.ConnectionRows.Should().BeEmpty();
        vm.Trees.Strips.Should().BeEmpty();
        vm.TerminalSvc.Strips.Should().BeEmpty();
    }
}
