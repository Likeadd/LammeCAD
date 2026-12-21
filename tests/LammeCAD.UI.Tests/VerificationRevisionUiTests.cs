using FluentAssertions;
using LammeCAD.Domain.Entities;
using LammeCAD.Application.Verification;
using LammeCAD.Domain.Revisions;
using LammeCAD.Domain.Verification;
using LammeCAD.TestSupport;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests;

/// <summary>P9 : commandes de vérification et de révision, panneau, scénario d'acceptation.</summary>
public class VerificationRevisionUiTests
{
    private static readonly string[] Commands =
    {
        "check.project", "check.duplicate.tags", "check.export", "check.settings", "env.plugins.manage",
        "project.revision.create", "project.revision.list", "project.revision.compare", "project.revision.restore", "project.revision.delete",
    };

    private static MainViewModel Vm(Rig rig, FakeUi? ui = null)
    {
        var vm = rig.Vm(ui);
        vm.UseCatalog(VerificationFixtures.Symbols());
        vm.Doc.Load(VerificationFixtures.G1());
        return vm;
    }

    [Fact]
    public void The_ten_commands_are_registered_in_the_registry_with_their_modules()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        foreach (var id in Commands) vm.Registry.Find(id).Should().NotBeNull(id);
        vm.Registry.Find("check.project")!.Module.Should().Be("F-15");
        vm.Registry.Find("project.revision.restore")!.Module.Should().Be("F-14");
        vm.Registry.Find("env.plugins.manage")!.Module.Should().Be("F-21");
        vm.MenuOrder.Should().Contain(Commands);
    }

    [Fact]
    public void Conformity_check_keeps_safety_rules_and_reminds_it_is_only_a_logical_check()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        vm.Registry.ShortcutOf("check.conformity").Should().Be("F6");
        vm.Registry.Execute("check.conformity").Should().BeTrue();
        var ids = vm.CheckPanel.Rows.Select(r => r.RuleId).ToList();
        ids.Should().Contain("potential.short-circuit");
        ids.Should().OnlyContain(id => VerificationCommands.IsConformityRule(id), "repérage, bornes, câbles… restent dans la vérification complète");
        ids.Should().NotContain("tag.duplicate-tag");
        vm.QuickNotice.Should().Contain("NF C 15-100").And.Contain("IEC 60204-1");
    }

    [Fact]
    public void Acceptance_check_navigate_fix_revision_modify_compare_restore_undo_save_reopen()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = Vm(rig, ui);

        // vérifier
        vm.Registry.Execute("check.project").Should().BeTrue();
        var panel = vm.CheckPanel;
        panel.IsStale.Should().BeFalse();
        panel.Rows.Select(r => r.RuleId).Should().Contain(new[] { "tag.duplicate-tag", "potential.short-circuit" });
        panel.Banner.Should().Contain("indicatif");
        panel.Summary.Should().Contain("4 erreur(s)");

        // double-clic sur un constat : navigation (symbole dessiné, puis objet logique)
        vm.NavigateToFinding(panel.Rows.First(r => r.RuleId == "potential.short-circuit")).Should().BeTrue();
        vm.ActiveFolio!.Selection.Ids.Should().Contain(VerificationFixtures.Id(9));
        vm.NavigateToFinding(panel.Rows.First(r => r.RuleId == "tag.duplicate-tag")).Should().BeTrue();

        // corriger : le doublon disparaît ; le résultat est périmé dès la modification
        using (var tx = vm.Doc.Begin("renommer"))
        {
            tx.Update(vm.Doc.Get<Component>(VerificationFixtures.Id(4))! with { Tag = "K3" });
            tx.Update(vm.Doc.Get<SymbolInstance>(VerificationFixtures.Id(7))! with { Tag = "K3" });
            tx.Commit();
        }
        panel.IsStale.Should().BeTrue();
        panel.StaleText.Should().Contain("périmé");
        vm.Registry.Execute("check.project");
        panel.Rows.Select(r => r.RuleId).Should().NotContain("tag.duplicate-tag");
        panel.FilterText = "short-circuit";
        panel.Rows.Should().OnlyContain(r => r.RuleId == "potential.short-circuit");
        panel.FilterText = "";

        // créer la révision R1 : hors historique, projet « à enregistrer »
        int steps = vm.Doc.UndoHistory.Count;
        vm.Doc.MarkSaved();
        vm.IsModified.Should().BeFalse();
        vm.Registry.Execute("project.revision.create", new CreateRevisionArgs("R1", "avant ajout")).Should().BeTrue();
        vm.Doc.UndoHistory.Count.Should().Be(steps);
        vm.IsModified.Should().BeTrue("le journal des révisions est à enregistrer");
        vm.Revisions.Entries.Should().ContainSingle().Which.Info.Name.Should().Be("R1");
        vm.RevisionPanel.Rows.Should().HaveCount(1);

        // modifier puis comparer
        using (var tx = vm.Doc.Begin("ajouter"))
        {
            tx.Add(new Component { Id = EntityId.New(), Tag = "Z9" });
            tx.Remove(VerificationFixtures.Id(10));
            tx.Commit();
        }
        var r1 = vm.Revisions.Entries.Single().Info.Id;
        vm.Registry.Execute("project.revision.compare", new RevisionArgs(r1)).Should().BeTrue();
        vm.RevisionPanel.DiffRows.Select(r => (r.KindText, r.TypeText)).Should().BeEquivalentTo(new[] { ("Ajoutée", "Component"), ("Supprimée", "Wire") });
        vm.RevisionPanel.NavigateTo(vm.RevisionPanel.DiffRows.First(r => r.KindText == "Supprimée")).Should().BeFalse("l'entité n'existe plus dans l'état courant");
        vm.RevisionPanel.FilterText = "Z9";
        vm.RevisionPanel.DiffRows.Should().ContainSingle();
        vm.RevisionPanel.FilterText = "";

        // restaurer : une étape ; annuler : état précédent
        var modified = vm.Doc.Entities.OrderBy(e => e.Id.Value).Select(DomainJson.Serialize).ToList();
        steps = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("project.revision.restore", new RevisionArgs(r1)).Should().BeTrue();
        vm.Doc.UndoHistory.Count.Should().Be(steps + 1);
        vm.Doc.Contains(VerificationFixtures.Id(10)).Should().BeTrue();
        vm.Doc.Undo();
        vm.Doc.Entities.OrderBy(e => e.Id.Value).Select(DomainJson.Serialize).Should().Equal(modified);

        // enregistrer puis rouvrir : R1 est présente
        var path = rig.Project();
        ui.SaveFile = path;
        vm.Save().Should().BeTrue();
        vm.IsModified.Should().BeFalse();
        vm.Shutdown();   // libère le verrou du projet
        var vm2 = rig.Vm();
        vm2.Open(path);
        vm2.Revisions.Entries.Should().ContainSingle().Which.Info.Should().Match<LammeCAD.Application.Revisions.RevisionInfo>(i => i.Name == "R1" && !i.Corrupted);
    }

    [Fact]
    public void Restore_is_cancelled_by_the_user_and_identical_state_restores_nothing()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = Vm(rig, ui);
        vm.Registry.Execute("project.revision.create", new CreateRevisionArgs("R1"));
        var id = vm.Revisions.Entries.Single().Info.Id;
        int steps = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("project.revision.restore", new RevisionArgs(id));
        ui.Messages.Should().Contain(m => m.Contains("identique"));
        vm.Doc.UndoHistory.Count.Should().Be(steps);
        using (var tx = vm.Doc.Begin("m")) { tx.Add(new Component { Id = EntityId.New() }); tx.Commit(); }
        ui.YesNo = false;
        vm.Registry.Execute("project.revision.restore", new RevisionArgs(id));
        vm.Doc.All<Component>().Should().HaveCount(4);
        ui.YesNo = true;
        vm.Registry.Execute("project.revision.delete", new RevisionArgs(id));
        vm.Revisions.Entries.Should().BeEmpty();
    }

    [Fact]
    public void Revision_command_errors_are_reported_in_french_never_thrown()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = Vm(rig, ui);
        vm.Registry.Execute("project.revision.create", new CreateRevisionArgs("R1"));
        vm.Registry.Execute("project.revision.create", new CreateRevisionArgs("r1")).Should().BeTrue();
        ui.Messages.Should().Contain(m => m.StartsWith("warn:") && m.Contains("existe déjà"));
        vm.Registry.Execute("project.revision.restore", new RevisionArgs(Guid.NewGuid()));
        ui.Messages.Should().Contain(m => m.Contains("introuvable"));
    }

    [Fact]
    public void Check_settings_are_one_undo_step_and_duplicate_tags_command_filters_the_rules()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        int steps = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("check.settings", new Dictionary<string, RuleSetting>
        {
            ["potential.short-circuit"] = new(true, Severity.Info), ["layout.missing-target"] = new(false, null),
        }).Should().BeTrue();
        vm.Doc.UndoHistory.Count.Should().Be(steps + 1);
        vm.Registry.Execute("check.project");
        vm.CheckPanel.Rows.Single(r => r.RuleId == "potential.short-circuit").SeverityText.Should().Be("Information");
        vm.CheckPanel.Rows.Should().NotContain(r => r.RuleId == "layout.missing-target");
        vm.Registry.Execute("check.duplicate.tags");
        vm.CheckPanel.Rows.Select(r => r.RuleId).Distinct().Should().BeEquivalentTo("tag.duplicate-tag", "tag.duplicate-across-kinds");
        vm.Doc.Undo();
        vm.Registry.Execute("check.project");
        vm.CheckPanel.Rows.Should().Contain(r => r.RuleId == "layout.missing-target");
    }

    [Fact]
    public void Check_export_recomputes_a_stale_report_and_writes_the_requested_format()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        vm.Registry.Execute("check.project");
        using (var tx = vm.Doc.Begin("m")) { tx.Add(new Component { Id = EntityId.New(), Tag = "Z1" }); tx.Commit(); }
        vm.CheckSvc.IsStale.Should().BeTrue();
        var file = Path.Combine(rig.Root, "check.json");
        vm.Registry.Execute("check.export", file).Should().BeTrue();
        File.ReadAllText(file).Should().Contain("lammecad-check/1");
        vm.CheckSvc.IsStale.Should().BeFalse();
    }

    [Fact]
    public void Plugins_are_listed_pending_then_approved_by_hash_and_changed_ones_are_disabled()
    {
        using var rig = new Rig();
        var dir = Path.Combine(rig.Root, "plugins", "demo.rules");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "plugin.json"), "{ \"format\": \"lammecad-plugin/1\", \"id\": \"demo.rules\", \"name\": \"D\", \"version\": \"1\", \"rules\": [\"r.json\"] }");
        File.WriteAllText(Path.Combine(dir, "r.json"),
            "{ \"format\": \"lammecad-rules/1\", \"rules\": [ { \"id\": \"u\", \"source\": \"Components\", \"field\": \"tag\", \"check\": { \"kind\": \"unique\" } } ] }");
        var vm = new MainViewModel(new MainViewModelOptions
        {
            SettingsDirectory = rig.Settings, UiSettingsDirectory = rig.UiDir, AutosaveDirectory = rig.Autosave, LibraryDirectory = Path.Combine(rig.Root, "lib"), Ui = new FakeUi(),
            AutosaveTimer = false, LoadLibrary = false, LoadArticles = false, CrossRefDebounce = TimeSpan.Zero, PluginsDirectory = Path.Combine(rig.Root, "plugins"),
        });
        vm.UseCatalog(VerificationFixtures.Symbols());
        vm.Doc.Load(VerificationFixtures.G1());
        vm.Plugins.Reload();
        vm.Plugins.Rows.Single().StateText.Should().Be("En attente d'approbation");
        vm.Registry.Execute("check.project");
        vm.CheckPanel.Rows.Should().NotContain(r => r.RuleId.StartsWith("plugin."));
        vm.Plugins.Approve("demo.rules");
        vm.Settings.ApprovedPlugins.Should().ContainKey("demo.rules");
        vm.Registry.Execute("check.project");
        vm.CheckPanel.Rows.Should().Contain(r => r.RuleId == "plugin.demo.rules.u");
        File.AppendAllText(Path.Combine(dir, "r.json"), " ");
        vm.Plugins.Reload();
        vm.Plugins.Rows.Single().StateText.Should().Contain("Modifiée");
        vm.Plugins.Rows.Single().ApprovedHash.Should().NotBe(vm.Plugins.Rows.Single().Hash);
        vm.Registry.Execute("check.project");
        vm.CheckPanel.Rows.Should().NotContain(r => r.RuleId.StartsWith("plugin."));
        vm.Plugins.Revoke("demo.rules");
        vm.Settings.ApprovedPlugins.Should().BeEmpty();
    }

    [Fact]
    public void Windows_are_requested_through_the_ui_services()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = Vm(rig, ui);
        vm.Registry.Execute("project.revision.list");
        vm.Registry.Execute("env.plugins.manage");
        ui.RevisionWindows.Should().Be(1);
        ui.PluginWindows.Should().Be(1);
    }

    [Fact]
    public void Repair_lists_then_applies_the_fixes_in_one_undo_step_and_refusal_writes_nothing()
    {
        using var rig = new Rig();
        var ui = new FakeUi { YesNo = false };
        var vm = Vm(rig, ui);
        vm.Registry.Execute("project.repair").Should().BeTrue();
        vm.LastRepairPlan.Should().BeEmpty();
        ui.Messages.Should().NotContain(m => m.Contains("Exception"));

        // une voie d'automate désigne un symbole qui n'existe plus (fichier modifié hors de l'application)
        var plc = new PlcDevice { Id = EntityId.New(), Tag = "API9" };
        var card = new IoModule { Id = EntityId.New(), PlcId = plc.Id };
        var point = new IoPoint { Id = EntityId.New(), ModuleId = card.Id, Address = "I9.0", Symbol = new SymbolLink(EntityId.New(), "") };
        vm.Doc.Load(vm.Doc.Entities.Concat(new Entity[] { plc, card, point }).ToList());

        vm.Registry.Execute("project.repair");
        vm.LastRepairPlan!.Should().ContainSingle(a => a.Subject == point.Id && a.Kind == RepairKind.MissingSymbolLink);
        vm.Doc.Get<IoPoint>(point.Id)!.Symbol.Should().NotBeNull("question refusée : rien n'est écrit");

        vm.Registry.Execute("project.repair", true);
        vm.Doc.Get<IoPoint>(point.Id)!.Symbol.Should().BeNull();
        vm.Doc.Get<IoPoint>(point.Id)!.Address.Should().Be("I9.0");
        vm.Doc.Undo();
        vm.Doc.Get<IoPoint>(point.Id)!.Symbol.Should().NotBeNull("une seule étape d'annulation");
    }
}
