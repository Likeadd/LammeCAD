using FluentAssertions;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Symbols;
using LammeCAD.TestSupport;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests;

/// <summary>Aide (recherche, nouveautés, didacticiel, signalement), affichage (barre d'outils, rafraîchissement) et réglages (sections, unités, norme).</summary>
public class HelpAndEnvironmentUiTests
{
    private static string Root()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "CLAUDE.md"))) d = d.Parent;
        return d!.FullName;
    }

    private static readonly string[] Commands =
    {
        "help.search", "help.whats.new", "help.tutorial.start", "help.report.issue", "view.toolbar.toggle", "view.refresh",
        "env.settings.general", "env.paths.config", "env.units.set", "env.standards.set",
    };

    [Fact]
    public void Help_search_lists_sections_and_opens_the_best_page_whats_new_and_issue_page_open()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = rig.Vm(ui);
        foreach (var id in Commands) vm.Registry.Find(id).Should().NotBeNull(id);
        vm.DocsDirectory = Path.Combine(Root(), "docs", "user", "fr");

        vm.Registry.Execute("help.search", "réparer projet").Should().BeTrue();
        vm.LastHelpHits.Should().NotBeEmpty();
        vm.LastHelpHits![0].File.Should().Be("verification-revisions.md");
        ui.OpenedDocuments[^1].Should().EndWith("verification-revisions.md");
        vm.Results.Should().Contain(r => r.Contains("verification-revisions — "));

        vm.Registry.Execute("help.search", "mot-introuvable-xyz");
        ui.Messages[^1].Should().StartWith("info: ").And.Contain("mot-introuvable-xyz");

        vm.Registry.Execute("help.whats.new");
        ui.OpenedDocuments[^1].Should().EndWith("nouveautes.md");

        vm.Registry.Execute("help.report.issue");
        var url = ui.OpenedDocuments[^1];
        url.Should().StartWith("https://github.com/Likeadd/LammeCAD/issues/new?body=");
        Uri.UnescapeDataString(url).Should().Contain("Version : ").And.NotContain(rig.Root).And.NotContain(Environment.UserName + "\\");
    }

    [Fact]
    public void Tutorial_shows_the_first_step_not_yet_done_in_the_project()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = rig.Vm(ui);
        var before = vm.Doc.Entities.Select(e => e.Id).ToHashSet();
        int step = LammeCAD.Application.Help.Tutorial.Current(vm.Doc.Entities.ToList());
        step.Should().BeLessThan(LammeCAD.Application.Help.Tutorial.Steps.Count);
        vm.Registry.Execute("help.tutorial.start").Should().BeTrue();
        var key = "tutorial.step." + LammeCAD.Application.Help.Tutorial.Steps[step].Key;
        ui.Messages[^1].Should().StartWith("info: ").And.Contain(LammeCAD.Application.Localization.Text.Get(key));
        vm.Doc.Entities.Select(e => e.Id).Should().BeEquivalentTo(before, "le didacticiel n'écrit rien");
    }

    [Fact]
    public void Toolbar_refresh_settings_sections_units_and_drawing_standard()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = rig.Vm(ui);
        vm.UseCatalog(ElectricalScene.Catalog());

        vm.Registry.Execute("view.interface.set", "classic");
        vm.Chrome.IsEpure.Should().BeFalse();
        vm.Chrome.ShowToolBar.Should().BeTrue();
        vm.Registry.Execute("view.toolbar.toggle").Should().BeTrue();
        vm.Chrome.ShowToolBar.Should().BeFalse();
        vm.UiPrefs.ShowToolBar.Should().BeFalse();

        int undo = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("view.refresh").Should().BeTrue();
        vm.Doc.UndoHistory.Count.Should().Be(undo);

        vm.Registry.Execute("env.settings.general");
        ui.SettingsSection.Should().Be("general");
        vm.Registry.Execute("env.paths.config");
        ui.SettingsSection.Should().Be("files");

        vm.DisplayUnit.Should().Be(LammeCAD.Application.Units.LengthUnit.Millimetre);
        vm.Registry.Execute("env.units.set", "in");
        vm.DisplayUnit.Should().Be(LammeCAD.Application.Units.LengthUnit.Inch);
        vm.UiPrefs.LengthUnit.Should().Be("in");
        vm.Registry.Execute("env.units.set", "cm");
        ui.Messages[^1].Should().Contain("cm");
        vm.DisplayUnit.Should().Be(LammeCAD.Application.Units.LengthUnit.Inch);

        vm.Registry.Execute("env.standards.set", SymbolStandard.Ansi).Should().BeTrue();
        vm.ActiveBases().Where(b => b.Id.StartsWith("std.", StringComparison.Ordinal)).Select(b => b.Id).Should().Equal("std.ansi");
        vm.Doc.Undo();
        vm.ActiveBases().Select(b => b.Id).Should().Contain("std.iec", "une étape d'annulation");
    }

    [Fact]
    public void Commands_are_recorded_saved_then_replayed_from_the_file_after_confirmation()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = rig.Vm(ui);
        var path = Path.Combine(rig.Root, "cmds.json");

        vm.Registry.Execute("view.interface.set", "classic");
        vm.Registry.Execute("macro.record").Should().BeTrue();
        vm.IsRecordingCommands.Should().BeTrue();
        vm.Registry.CanExecute("macro.run").Should().BeFalse("pas de relecture pendant l'enregistrement");
        vm.Registry.Execute("env.units.set", "in");
        vm.Registry.Execute("view.toolbar.toggle");
        vm.Registry.Execute("macro.record", path);
        vm.IsRecordingCommands.Should().BeFalse();
        vm.LastCommandScript!.Steps.Select(s => s.Id).Should().Equal("env.units.set", "view.toolbar.toggle");
        File.Exists(path).Should().BeTrue();

        vm.Registry.Execute("env.units.set", "mm");
        vm.Registry.Execute("view.toolbar.toggle");
        ui.YesNo = false;
        vm.Registry.Execute("macro.run", path);
        vm.DisplayUnit.Should().Be(LammeCAD.Application.Units.LengthUnit.Millimetre, "relecture refusée : rien n'est exécuté");

        // depuis un fichier, le paramètre texte n'est pas repris : la commande redemande (ici, formulaire non validé → étape en arrêt)
        ui.YesNo = true;
        vm.Registry.Execute("macro.run", path).Should().BeTrue();
        vm.DisplayUnit.Should().Be(LammeCAD.Application.Units.LengthUnit.Millimetre, "un chemin ou un texte d'un fichier n'est jamais transmis");
        vm.Chrome.ShowToolBar.Should().BeFalse("formulaire abandonné, pas une erreur : l'étape suivante est jouée");
        ui.FormEdit = f => FakeUi.Fill(f, LammeCAD.Application.Localization.Text.Get("units.field"), LammeCAD.Application.Localization.Text.Get("units.in"));
        vm.Registry.Execute("macro.run", path).Should().BeTrue();
        vm.DisplayUnit.Should().Be(LammeCAD.Application.Units.LengthUnit.Inch, "l'utilisateur a répondu au formulaire");
        vm.Chrome.ShowToolBar.Should().BeTrue("deuxième relecture : barre rebasculée");
        vm.Results.Last().Should().Contain("2");

        // une suite de la session garde ses paramètres ; une étape en échec arrête la relecture
        vm.Registry.Execute("env.units.set", "mm");
        var bad = new LammeCAD.Application.Commands.CommandScript { Name = "x", Steps = [new() { Id = "env.units.set", Text = "cm" }, new() { Id = "view.toolbar.toggle" }] };
        vm.Registry.Execute("macro.run", bad).Should().BeTrue();
        vm.Chrome.ShowToolBar.Should().BeTrue("l'étape 1 a échoué : l'étape 2 n'est pas jouée");
        ui.Messages.Should().Contain(m => m.Contains("env.units.set"));

        File.WriteAllText(path, """{"format":"lammecad-commands/1","steps":[{"id":"commande.inexistante"}]}""");
        vm.Registry.Execute("macro.run", path);
        ui.Messages[^1].Should().StartWith("warn: ").And.Contain("commande.inexistante");
    }

    [Fact]
    public void Numbering_reset_renumbers_unlocked_tags_after_confirmation_in_one_undo_step()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = rig.Vm(ui);
        vm.UseCatalog(ElectricalScene.Catalog());
        ElectricalScene.DrawPlcInputs(vm.Doc, vm.ActiveFolio!.FolioId, 3);
        vm.Registry.Execute("tag.auto", true).Should().BeTrue();
        vm.Tagging.PlanTags(true).Changes.Should().BeEmpty();

        vm.Registry.Execute("component.number.reset");
        vm.Results.Last().Should().EndWith(LammeCAD.Application.Localization.Text.Get("number.reset.none"));

        var sym = vm.Doc.All<SymbolInstance>().First(s => s.Tag.Length > 0);
        using (var tx = vm.Doc.Begin("trou"))
        {
            tx.Update(sym with { Tag = sym.Tag + "99" });
            tx.Commit();
        }
        int changes = vm.Tagging.PlanTags(true).Changes.Count;
        changes.Should().BeGreaterThan(0);
        var before = vm.Doc.Get<SymbolInstance>(sym.Id)!.Tag;

        ui.YesNo = false;
        int asked = ui.Questions;
        vm.Registry.Execute("component.number.reset");
        ui.Questions.Should().Be(asked + 1);
        vm.Doc.Get<SymbolInstance>(sym.Id)!.Tag.Should().Be(before, "refusé : rien n'est écrit");

        ui.YesNo = true;
        vm.Registry.Execute("component.number.reset");
        vm.Tagging.PlanTags(true).Changes.Should().BeEmpty();
        vm.Doc.Get<SymbolInstance>(sym.Id)!.Tag.Should().Be(sym.Tag);
        vm.Doc.Undo();
        vm.Doc.Get<SymbolInstance>(sym.Id)!.Tag.Should().Be(before, "une étape d'annulation");
    }
}
