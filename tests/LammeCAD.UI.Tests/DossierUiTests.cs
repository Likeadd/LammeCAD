using FluentAssertions;
using LammeCAD.Application.Dossier;
using LammeCAD.Application.Navigation;
using LammeCAD.Domain;
using LammeCAD.Domain.Dossier;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Projects;
using LammeCAD.Domain.Reports;
using LammeCAD.TestSupport;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests;

/// <summary>P23 : gestion des folios (insérer, dupliquer, déplacer, section, numéro), « Générer le dossier », numérotation des propriétés, explorateur par section.</summary>
public class DossierUiTests
{
    private static MainViewModel Scene(Rig rig, FakeUi ui)
    {
        var vm = rig.Vm(ui);
        vm.UseCatalog(ElectricalScene.Catalog());
        var strip = new TerminalStrip { Id = EntityId.New(), Tag = "X1" };
        using var tx = vm.Doc.Begin("seed");
        tx.Add(strip);
        for (int i = 1; i <= 5; i++) tx.Add(new Terminal { Id = EntityId.New(), StripId = strip.Id, Number = i.ToString() });
        tx.Add(new Cable { Id = EntityId.New(), Tag = "W1", Type = "H07RN-F", CoreCount = 3, CrossSection = 1.5 });
        tx.Commit();
        return vm;
    }

    private static Dictionary<EntityId, string> Snap(MainViewModel vm) => vm.Doc.Entities.ToDictionary(e => e.Id, e => DomainJson.Serialize(e));

    private static IEnumerable<ExplorerNode> Flatten(ExplorerNode n) => new[] { n }.Concat(n.Children.SelectMany(Flatten));

    [Fact]
    public void Commands_are_registered_with_menus_rail_tiles_and_explorer_actions()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        foreach (var id in new[] { "folio.insert.before", "folio.insert.after", "folio.duplicate", "folio.move.up", "folio.move.down", "folio.section.set", "folio.number.set" })
        {
            vm.Registry.Find(id).Should().NotBeNull(id);
            ExplorerActions.For(ExplorerKind.Folio).Should().Contain(id);
        }
        foreach (var id in new[] { "report.dossier.generate", "report.dossier.update" })
        {
            vm.Registry.Find(id)!.Menu.Should().Be("Rapports");
            RailCatalog.Find("reports")!.TileCommands.Should().Contain(id);
        }
        vm.Registry.CanExecute("report.dossier.update").Should().BeFalse("rien à mettre à jour avant la première génération");
    }

    [Fact]
    public void Insert_duplicate_and_move_are_single_undo_steps_on_the_active_folio()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = rig.Vm(ui);
        var first = vm.Doc.Folios.First().Id;
        var before = Snap(vm);
        int steps = vm.Doc.UndoHistory.Count;

        vm.Registry.Execute("folio.insert.after").Should().BeTrue();
        vm.Doc.UndoHistory.Count.Should().Be(steps + 1);
        vm.Doc.Folios.Select(f => f.Number).Should().Equal(1, 2);
        vm.ActiveFolio!.FolioId.Should().NotBe(first, "le nouveau folio devient actif");

        vm.Registry.Execute("folio.insert.before", first).Should().BeTrue();
        vm.Doc.Folios.Select(f => f.Number).Should().Equal(1, 2, 3);
        vm.Doc.Folios.First().Id.Should().NotBe(first);

        vm.Registry.Execute("folio.duplicate", first).Should().BeTrue();
        vm.Doc.Folios.Should().HaveCount(4);
        vm.Doc.Folios.Select(f => f.Number).Should().Equal(1, 2, 3, 4);

        vm.Registry.Execute("folio.move.down", first).Should().BeTrue();
        vm.Doc.Folios.Select(f => f.Number).Should().OnlyHaveUniqueItems();
        vm.Registry.Execute("folio.move.up", vm.Doc.Folios.First().Id).Should().BeTrue();
        vm.Results.Should().Contain(r => r.Contains("déjà en bout de liste"));

        while (vm.Doc.CanUndo) vm.Doc.Undo();
        Snap(vm).Should().BeEquivalentTo(before);
    }

    [Fact]
    public void Section_and_number_commands_apply_parameters_and_prompts_and_report_refusals()
    {
        using var rig = new Rig();
        var ui = new FakeUi { Prompt = "Schémas de Puissance" };
        var vm = rig.Vm(ui);
        var id = vm.Doc.Folios.First().Id;

        vm.Registry.Execute("folio.section.set").Should().BeTrue();
        FolioSections.Of(vm.Doc.Get<Folio>(id)!).Should().Be("Schémas de Puissance");

        ui.Prompt = "Implantation";
        vm.Registry.Execute("folio.section.set", new FolioSectionArgs(id, "Nomenclature")).Should().BeTrue();
        FolioSections.Of(vm.Doc.Get<Folio>(id)!).Should().Be(FolioSections.Bom, "le nom localisé d'une section intégrée donne sa clé");
        vm.Registry.Execute("folio.section.set", new FolioSectionArgs(id, "")).Should().BeTrue();
        FolioSections.Of(vm.Doc.Get<Folio>(id)!).Should().Be(FolioSections.Schematic);

        ui.FormEdit = fields => { fields[0].Text = "2bis"; fields[1].Text = ""; };
        vm.Registry.Execute("folio.number.set").Should().BeTrue();
        vm.Doc.Get<Folio>(id)!.Properties[FolioProps.Label].Should().Be("2bis");
        vm.ActiveFolio!.Title.Should().StartWith("2bis - ", "l'onglet et l'explorateur montrent le numéro affiché");

        var before = Snap(vm);
        vm.Registry.Execute("folio.number.set", new FolioNumberArgs(id, new string('x', 40), "")).Should().BeTrue();
        Snap(vm).Should().BeEquivalentTo(before, "refus : rien n'est écrit");
        ui.Messages.Should().Contain(m => m.StartsWith("warn: ") && m.Contains("numéro de folio invalide"));
    }

    [Fact]
    public void Generate_dossier_is_one_undo_step_then_update_becomes_available_and_is_idempotent()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = Scene(rig, ui);
        var before = Snap(vm);
        int steps = vm.Doc.UndoHistory.Count;

        vm.Registry.Execute("report.dossier.generate", new DossierRequest(DossierRequest.AllKinds, Today: "2026-11-30")).Should().BeTrue();

        vm.Doc.UndoHistory.Count.Should().Be(steps + 1);
        var folios = vm.Doc.Folios.ToList();
        FolioSections.Of(folios[0]).Should().Be(FolioSections.Cover);
        FolioSections.Of(folios[1]).Should().Be(FolioSections.Summary);
        folios.Select(f => f.Number).Should().Equal(Enumerable.Range(1, folios.Count));
        vm.Results.Should().Contain(r => r.Contains("Dossier :"));
        vm.Registry.CanExecute("report.dossier.update").Should().BeTrue();

        int after = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("report.dossier.update", new DossierRequest(DossierRequest.AllKinds, Today: "2026-11-30")).Should().BeTrue();
        vm.Doc.UndoHistory.Count.Should().Be(after, "dossier à jour : aucune étape");
        vm.Results.Should().Contain(r => r.Contains("Dossier à jour"));

        vm.Doc.Undo();
        Snap(vm).Should().BeEquivalentTo(before);
    }

    [Fact]
    public void Generate_dossier_form_confirms_before_renumbering_and_cancel_writes_nothing()
    {
        using var rig = new Rig();
        var ui = new FakeUi { YesNo = false, FormEdit = _ => { } };
        var vm = Scene(rig, ui);
        var before = Snap(vm);

        vm.Registry.Execute("report.dossier.generate").Should().BeTrue();
        ui.Questions.Should().BeGreaterThan(0, "la renumérotation de tous les folios est confirmée");
        Snap(vm).Should().BeEquivalentTo(before, "confirmation refusée : rien n'est écrit");

        ui.YesNo = true;
        ui.FormEdit = fields => { foreach (var f in fields.Where(f => f.Label != "Format")) f.Text = f.Label == "Nomenclature" ? "oui" : "non"; };
        vm.Registry.Execute("report.dossier.generate").Should().BeTrue();
        vm.Doc.Folios.Where(EndFolioGenerator.IsGeneratedFolio).Select(f => EndFolioMarks.GroupOf(f)).Should().Equal("cover", "summary");
    }

    [Fact]
    public void Update_without_a_dossier_says_so_and_a_hand_edited_generated_folio_is_refused()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = Scene(rig, ui);
        vm.Registry.Execute("report.dossier.update").Should().BeFalse("commande désactivée sans dossier");

        vm.Registry.Execute("report.dossier.generate", new DossierRequest(DossierRequest.AllKinds, Today: "2026-11-30"));
        // folio généré ANCIEN (sans relevé gen.items) dont le contenu généré est retouché : seul ce cas bloque encore la mise à jour
        var summary = vm.Doc.Folios.First(f => EndFolioMarks.GroupOf(f) is { } g && EndFolioMarks.KindOf(g) == EndFolioKind.Summary);
        var generated = vm.Doc.EntitiesOf(summary.Id).OfType<TextItem>().First(t => t.Layer.StartsWith("gen.", StringComparison.Ordinal));
        using (var tx = vm.Doc.Begin("retouche"))
        {
            tx.Update(summary with { Properties = summary.Properties.Without(EndFolioMarks.ItemsKey) });
            tx.Update(generated with { Text = "retouché" });
            tx.Commit();
        }
        var state = Snap(vm);
        ui.YesNo = false;
        vm.Registry.Execute("report.dossier.update").Should().BeTrue();
        Snap(vm).Should().BeEquivalentTo(state);
        vm.Results.Should().Contain(r => r.Contains("modifiés à la main"));
    }

    [Fact]
    public void Project_properties_numbering_is_stored_and_shown_in_titles_and_the_cartouche()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        var info = vm.Doc.Info!;
        var settings = info.Settings.With(ProjectKeys.FolioNumPrefix, "E-").With(ProjectKeys.FolioNumDigits, "2").With(ProjectKeys.FolioNumAuto, "auto");

        vm.Registry.Execute("file.project.properties", new ProjectProperties(info.Name, info.Client, info.Job, info.Standard, info.Language, settings)).Should().BeTrue();

        FolioNumbering.Of(vm.Doc.Info).Should().Be(new FolioNumbering("E-", 2, true));
        vm.ActiveFolio!.Title.Should().StartWith("E-01 - ");
        TitleBlocks.Fields(vm.Doc.Info, vm.Doc.Folios.First(), 1)["folio.number"].Should().Be("E-01");
        TitleBlocks.Fields(vm.Doc.Info, vm.Doc.Folios.First(), 1)["folio.of"].Should().Be("E-01/1");

        var bad = settings.With(ProjectKeys.FolioNumDigits, "9");
        var before = Snap(vm);
        vm.Registry.Execute("file.project.properties", new ProjectProperties(info.Name, info.Client, info.Job, info.Standard, info.Language, bad));
        Snap(vm).Should().BeEquivalentTo(before, "numérotation invalide : refusée sans écriture");
    }

    [Fact]
    public void The_project_explorer_groups_folios_by_dossier_section_in_dossier_order()
    {
        using var rig = new Rig();
        var vm = rig.Vm(new FakeUi());
        var first = vm.Doc.Folios.First().Id;
        using (var tx = vm.Doc.Begin("folios"))
        {
            tx.Add(new Folio { Id = EntityId.New(), Name = "Armoire", Number = 2, Kind = FolioKind.Layout });
            tx.Add(new Folio { Id = EntityId.New(), Name = "Nomenclature", Number = 3, Kind = FolioKind.Bom });
            tx.Add(new Folio { Id = EntityId.New(), Name = "Moteur", Number = 4, Properties = ValueMap.Empty.With(FolioProps.Section, "Puissance") });
            tx.Commit();
        }
        var groups = vm.ProjectExplorer.Project.Roots;
        groups.Select(g => g.Text).Should().Equal("Schémas (1)", "Puissance (1)", "Implantation (1)", "Nomenclature (1)");
        groups.Should().OnlyContain(g => g.Kind == ExplorerKind.FolioGroup && g.IsExpanded);

        vm.Registry.Execute("folio.section.set", new FolioSectionArgs(first, "Puissance"));
        vm.ProjectExplorer.Project.Roots.Select(g => g.Text).Should().Contain("Puissance (2)");
        vm.ProjectExplorer.Project.Roots.SelectMany(Flatten).Where(n => n.Kind == ExplorerKind.Folio).Should().HaveCount(4);
    }
}
