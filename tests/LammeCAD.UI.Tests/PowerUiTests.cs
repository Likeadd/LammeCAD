using ClosedXML.Excel;
using FluentAssertions;
using LammeCAD.Application.Localization;
using LammeCAD.Application.Power;
using LammeCAD.Domain;
using LammeCAD.Domain.Calc;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Power;
using LammeCAD.TestSupport;
using LammeCAD.UI.ViewModels;
using Xunit;
using ProtectionKind = LammeCAD.Domain.Entities.ProtectionKind;

namespace LammeCAD.UI.Tests;

/// <summary>P7 : commandes du registre, une étape d'annulation, bandeau d'avertissement, anomalies filtrées, formulaires, exports.</summary>
public class PowerUiTests
{
    private static readonly string[] Commands =
    {
        "power.boards", "power.board.new", "power.board.edit", "power.board.delete", "power.circuit.new", "power.circuit.edit", "power.circuit.delete",
        "power.balance", "power.network.settings", "power.calc", "sld.generate", "sld.synoptic.generate", "power.export",
    };

    private static MainViewModel Vm(Rig rig, FakeUi? ui = null)
    {
        var vm = rig.Vm(ui);
        vm.UseCatalog(ElectricalScene.Catalog());
        return vm;
    }

    private static Dictionary<EntityId, string> Snap(MainViewModel vm) => vm.Doc.Entities.ToDictionary(e => e.Id, e => DomainJson.Serialize(e));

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

    private static Circuit Template(string tag, double kw, int n = 1, PhaseSet ph = PhaseSet.None, double rating = 16) => new()
    {
        Id = EntityId.New(), BoardId = EntityId.New(), Tag = tag, PhaseCount = n, Phases = ph, Load = new CircuitLoad { Power = kw },
        Protection = new CircuitProtection { Kind = ProtectionKind.CircuitBreaker, Rating = rating, Curve = "C", BreakingCapacity = 6 },
        Cable = new CircuitCable { Reference = "R2V", CrossSection = 2.5, Length = 20, InstallationMethod = "B1" },
    };

    [Fact]
    public void All_power_commands_are_registered_with_a_menu_and_a_module()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        foreach (var id in Commands) vm.Registry.Find(id).Should().NotBeNull(id);
        vm.Registry.Find("power.calc")!.Module.Should().Be("F-11");
        vm.Registry.Find("sld.generate")!.Menu.Should().Be("Tableaux et circuits");
    }

    [Fact]
    public void Acceptance_P7_board_circuits_balance_calc_single_line_with_banner_and_full_undo_redo()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = Vm(rig, ui);
        vm.CalcBannerVisible.Should().BeFalse("aucun résultat de calcul affiché");

        Step(vm, "power.board.new", "TD1");
        var td = vm.Doc.All<Board>().Single();
        for (int i = 1; i <= 6; i++) Step(vm, "power.circuit.new", new NewCircuitArgs(Template($"C{i}", i)));
        vm.Doc.All<Circuit>().Should().OnlyContain(c => c.BoardId == td.Id);

        ui.YesNo = false;
        int steps = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("power.balance").Should().BeTrue();
        vm.Doc.UndoHistory.Count.Should().Be(steps, "aperçu refusé : rien n'est appliqué");
        ui.Questions.Should().BeGreaterThan(0);
        ui.YesNo = true;
        Step(vm, "power.balance");
        vm.PowerSvc.PlanPhases().IsEmpty.Should().BeTrue();

        // calcul : bandeau permanent, résultats à jour
        vm.Registry.Execute("power.calc").Should().BeTrue();
        ui.PowerWindows.Should().Be(1);
        vm.Power.HasFreshCalc.Should().BeTrue();
        vm.CalcBannerVisible.Should().BeTrue();
        vm.CalcBannerText.Should().Contain(CalcConstants.CalcDisclaimer);
        vm.Results.Should().Contain(r => r.Contains(CalcConstants.CalcDisclaimer, StringComparison.Ordinal));
        vm.Power.Circuits.Should().HaveCount(6);
        vm.Power.Circuits.Select(r => r.Cells[14]).Should().OnlyContain(v => v.Length > 0 && !v.Contains("conforme à la norme", StringComparison.OrdinalIgnoreCase));

        // détail d'un circuit : valeur, verdict, raisons, hypothèses « (défaut) » visibles
        vm.Power.SelectedCircuit = vm.Doc.All<Circuit>().First().Id;
        vm.Power.CalcLines.Should().NotBeEmpty().And.OnlyContain(l => l.Name.Length > 0 && l.Verdict.Length > 0 && l.Reasons.Length > 0);
        vm.Power.Assumptions.Should().Contain(a => a.IsDefault);

        // une modification périme les résultats : plus de résultat affiché (et plus de bandeau sans folio d'unifilaire)
        vm.Registry.Execute("power.circuit.edit", new EditCircuitArgs(vm.Doc.All<Circuit>().First() with { Designation = "modifié" })).Should().BeTrue();
        vm.Power.HasFreshCalc.Should().BeFalse();
        vm.Power.Status.Should().Contain("obsolète");
        vm.CalcBannerVisible.Should().BeFalse();
        vm.Power.CalcLines.Should().BeEmpty();

        // unifilaire : une étape, idempotent, bandeau affiché sur le folio d'unifilaire
        Step(vm, "sld.generate");
        int generatedSteps = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("sld.generate").Should().BeTrue();
        vm.Doc.UndoHistory.Count.Should().Be(generatedSteps, "régénération idempotente");
        var page = vm.Folios.Single(f => vm.Doc.Get<Folio>(f.FolioId)!.Kind == FolioKind.SingleLine);
        vm.ActiveFolio = page;
        vm.CalcBannerVisible.Should().BeTrue("un unifilaire affiche des valeurs de calcul");
        vm.ActiveFolio = vm.Folios.First(f => f != page);
        vm.CalcBannerVisible.Should().BeFalse();

        // suppression du tableau : circuits et pages en une étape
        ui.YesNo = true;
        Step(vm, "power.board.delete");
        vm.Doc.All<Folio>().Should().NotContain(f => f.Kind == FolioKind.SingleLine);
    }

    [Fact]
    public void Generated_layers_are_excluded_from_potential_and_tag_issues_without_double_counting()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        vm.Registry.Execute("power.board.new", "TD1").Should().BeTrue();
        vm.Registry.Execute("power.circuit.new", new NewCircuitArgs(Template("C1", 2))).Should().BeTrue();
        vm.Registry.Execute("sld.generate").Should().BeTrue();
        var page = vm.Doc.Folios.Single(f => f.Kind == FolioKind.SingleLine);
        vm.Potentials.Result.Issues.Should().Contain(i => i.FolioId == page.Id, "le moteur de potentiels signale bien ces symboles (catalogue de test sans symboles sld)");
        vm.Issues.Should().NotContain(i => i.FolioId == page.Id);
        vm.TagIssues.Should().BeEmpty();
    }

    [Fact]
    public void Synoptic_command_is_disabled_without_board_then_one_undo_step_and_idempotent_with_a_bilingual_label()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        vm.Registry.CanExecute("sld.synoptic.generate").Should().BeFalse("aucun tableau");
        vm.Registry.Execute("power.board.new", "TD1").Should().BeTrue();
        vm.Registry.CanExecute("sld.synoptic.generate").Should().BeTrue();
        Step(vm, "sld.synoptic.generate");
        vm.Doc.Folios.Should().ContainSingle(f => f.Kind == FolioKind.Synoptic);
        int steps = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("sld.synoptic.generate").Should().BeTrue();
        vm.Doc.UndoHistory.Count.Should().Be(steps, "régénération idempotente");
        vm.Registry.Find("sld.synoptic.generate")!.Menu.Should().Be("Tableaux et circuits");
        using (Text.Use(Text.French)) Text.Get("cmd.sld.synoptic.generate").Should().NotBe("cmd.sld.synoptic.generate");
        using (Text.Use(Text.English)) Text.Get("cmd.sld.synoptic.generate").Should().NotBe("cmd.sld.synoptic.generate");
    }

    [Fact]
    public void Forms_convert_french_numbers_and_refuse_invalid_input_with_a_french_message_and_write_nothing()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = Vm(rig, ui);
        ui.FormEdit = f => { FakeUi.Fill(f, "Repère", "TD1"); FakeUi.Fill(f, "Coefficient", "0,8"); FakeUi.Fill(f, "Courant assigné", "63"); };
        Step(vm, "power.board.new");
        vm.Doc.All<Board>().Single().Should().BeEquivalentTo(new { Tag = "TD1", Ks = 0.8, RatedCurrent = 63.0 });

        ui.FormEdit = f => { FakeUi.Fill(f, "Repère", "C1"); FakeUi.Fill(f, "Section", "abc"); };
        int steps = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("power.circuit.new").Should().BeTrue();
        vm.Doc.UndoHistory.Count.Should().Be(steps);
        ui.Messages.Should().Contain(m => m.StartsWith("form: « Section »", StringComparison.Ordinal));

        ui.FormEdit = f => { FakeUi.Fill(f, "Repère", "C1"); FakeUi.Fill(f, "Puissance", "2,3"); FakeUi.Fill(f, "Section", "2,5"); FakeUi.Fill(f, "Longueur", "35,5"); FakeUi.Fill(f, "Mode de pose", "b1"); FakeUi.Fill(f, "Phases affectées", "L1+L3"); FakeUi.Fill(f, "Nombre de phases", "2"); };
        Step(vm, "power.circuit.new");
        vm.Doc.All<Circuit>().Single().Should().BeEquivalentTo(new { Tag = "C1", PhaseCount = 2, Phases = PhaseSet.L1 | PhaseSet.L3 });
        var c = vm.Doc.All<Circuit>().Single();
        c.Load.Power.Should().Be(2.3);
        c.Cable.Length.Should().Be(35.5);
        c.Cable.InstallationMethod.Should().Be("b1");

        // refus métier du service (repère en double) : message en français, pas d'exception
        FluentActions.Invoking(() => vm.Registry.Execute("power.board.new", "TD1")).Should().NotThrow();
        ui.Messages.Should().Contain(m => m.Contains("existe déjà", StringComparison.Ordinal));
        vm.Doc.All<Board>().Should().ContainSingle();

        // formulaire annulé : aucun changement
        ui.FormEdit = null;
        steps = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("power.board.edit").Should().BeTrue();
        vm.Doc.UndoHistory.Count.Should().Be(steps);
    }

    [Fact]
    public void Calc_settings_drive_the_calculation_and_provisional_current_is_flagged()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        vm.Registry.Execute("power.board.new", "TGBT").Should().BeTrue();
        var tgbt = vm.Doc.All<Board>().Single();
        vm.Registry.Execute("power.circuit.new", new NewCircuitArgs(Template("Q1", 0, 3) with { BoardId = tgbt.Id })).Should().BeTrue();
        var q1 = vm.Doc.All<Circuit>().Single();
        vm.Registry.Execute("power.board.new", new NewBoardArgs(new Board { Id = EntityId.New(), Tag = "TD1", SupplyCircuit = q1.Id })).Should().BeTrue();
        var td = vm.Doc.All<Board>().Single(b => b.Tag == "TD1");
        vm.Registry.Execute("power.circuit.new", new NewCircuitArgs(Template("C1", 5) with { BoardId = td.Id })).Should().BeTrue();

        vm.Registry.Execute("power.network.settings", new CalcSettings { NetworkShortCircuitPowerMva = 50 }).Should().BeTrue();
        vm.Registry.Execute("power.calc").Should().BeTrue();
        vm.Power.ProvisionalCurrent.Should().BeTrue();
        vm.Power.Issues.Should().Contain(i => i.IsProvisional && i.KindText.Contains("provisoire", StringComparison.Ordinal));
        vm.Power.Boards.Should().Contain(b => b.Note.Contains("provisoire", StringComparison.Ordinal));
        vm.Power.Calculations!.Single(c => c.Tag == "C1").Lines.Single(l => l.Name == "Court-circuit et pouvoir de coupure").Value.Should().Contain("Ik3max");
        vm.Results.Should().Contain(r => r.Contains("provisoire", StringComparison.Ordinal));

        vm.Registry.Execute("power.network.settings", new CalcSettings()).Should().BeTrue();
        vm.Power.HasFreshCalc.Should().BeFalse("les données de réseau ont changé");
    }

    [Fact]
    public void Network_settings_form_writes_to_the_document_one_undo_step_and_invalidates_stale_calc()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = Vm(rig, ui);
        vm.Registry.Execute("power.board.new", "TGBT").Should().BeTrue();
        vm.Registry.Execute("power.circuit.new", new NewCircuitArgs(Template("Q1", 3, 3, PhaseSet.All))).Should().BeTrue();
        vm.Registry.Execute("power.calc", false).Should().BeTrue();
        vm.Power.HasFreshCalc.Should().BeTrue();
        vm.CalcSettings.Should().Be(new CalcSettings(), "aucun réglage dans un nouveau projet");

        ui.FormEdit = f => FakeUi.Fill(f, "Puissance de court-circuit", "50");
        Step(vm, "power.network.settings");
        vm.CalcSettings.NetworkShortCircuitPowerMva.Should().Be(50);
        vm.Doc.Get<NetworkSettings>(NetworkSettings.SingletonId)!.NetworkShortCircuitPowerMva.Should().Be(50);
        vm.Power.HasFreshCalc.Should().BeFalse("les données de réseau ont changé");

        vm.Registry.Execute("power.calc", false).Should().BeTrue();
        vm.Power.Calculations!.Single().Lines.Single(l => l.Name == "Court-circuit et pouvoir de coupure").Value.Should().Contain("Ik3max");
        vm.Doc.Undo();
        vm.Power.HasFreshCalc.Should().BeFalse("l'annulation change aussi les données de réseau");

        ui.FormEdit = f => FakeUi.Fill(f, "Puissance de court-circuit", "abc");
        int steps = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("power.network.settings");
        vm.Doc.UndoHistory.Count.Should().Be(steps, "saisie invalide : rien n'est écrit");
        vm.CalcSettings.NetworkShortCircuitPowerMva.Should().BeNull();
    }

    [Fact]
    public void Export_writes_excel_and_pdf_with_the_disclaimer_and_reports_refused_paths_without_crashing()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = Vm(rig, ui);
        vm.Registry.Execute("power.board.new", "TD1").Should().BeTrue();
        vm.Registry.Execute("power.circuit.new", new NewCircuitArgs(Template("C1", 2))).Should().BeTrue();

        var xlsx = rig.Project("bilan.xlsx");
        vm.Registry.Execute("power.export", xlsx).Should().BeTrue();
        using (var wb = new XLWorkbook(xlsx)) wb.Worksheet(1).Cell(2, 1).GetString().Should().Be(CalcConstants.CalcDisclaimer);
        var pdf = rig.Project("bilan.pdf");
        vm.Registry.Execute("power.export", pdf).Should().BeTrue();
        File.ReadAllBytes(pdf).Take(4).Should().Equal((byte)'%', (byte)'P', (byte)'D', (byte)'F');

        FluentActions.Invoking(() => vm.Registry.Execute("power.export", Path.Combine(xlsx, "x.xlsx"))).Should().NotThrow();
        ui.Messages.Should().Contain(m => m.StartsWith("warn:", StringComparison.Ordinal));
    }

    [Fact]
    public void Preview_text_lists_changes_and_imbalance_and_issue_labels_are_all_translated()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        vm.Registry.Execute("power.board.new", "TD1").Should().BeTrue();
        for (int i = 1; i <= 4; i++) vm.Registry.Execute("power.circuit.new", new NewCircuitArgs(Template($"C{i}", i * 2))).Should().BeTrue();
        var text = MainViewModel.BalancePreviewText(vm.PowerSvc.Preview(vm.PowerSvc.PlanPhases()));
        text.Should().Contain("circuit(s) changeront de phase").And.Contain("TD1/C1").And.Contain("Déséquilibre par tableau");
        foreach (var k in Enum.GetValues<PowerIssueKind>()) PowerIssueRow.Label(k).Should().NotBe(k.ToString(), $"{k} doit avoir un libellé français");
        new AssumptionRow("Limite 5 % (défaut)").IsDefault.Should().BeTrue();
        new AssumptionRow("Un = 400 V").IsDefault.Should().BeFalse();
    }
}
