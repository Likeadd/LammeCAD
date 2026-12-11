using FluentAssertions;
using LammeCAD.Application.Localization;
using LammeCAD.Domain;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Infrastructure.Articles;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests;

/// <summary>Assistant de cohérence (bilan en continu, notices, correction) et base de référence (construction, recherche, adoption).</summary>
public class CoherenceUiTests
{
    private static Component K(string tag, string? article = null) => new() { Id = EntityId.New(), Tag = tag, ArticleRef = article };

    private static void Add(MainViewModel vm, params Component[] cs)
    {
        using var tx = vm.Doc.Begin("ajout");
        foreach (var c in cs) tx.Add(c);
        tx.Commit();
    }

    private static Article Art(string reference, string designation) => new() { Reference = reference, Manufacturer = "Démo", Family = "Relais", Designation = designation };

    [Fact]
    public void Commands_are_registered_with_titles_in_both_languages()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        foreach (var id in new[] { "catalog.reference.build", "catalog.reference.search", "catalog.reference.adopt", "check.live.toggle", "check.fix" })
        {
            vm.Registry.Find(id).Should().NotBeNull(id);
            Text.Get("cmd." + id).Should().NotBeNullOrWhiteSpace();
        }
        vm.Registry.CanExecute("catalog.reference.search").Should().BeFalse("aucune base de référence");
        vm.LiveCheckEnabled.Should().BeTrue("activée par défaut");
    }

    [Fact]
    public void Live_check_announces_new_findings_with_their_suggested_fix_and_check_fix_runs_it()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        vm.Registry.Execute("catalog.create", new CreateCatalogArgs(Path.Combine(rig.Root, "travail.vlib"), "EUR")).Should().BeTrue();
        vm.RunLiveCheckNow().NewCount.Should().Be(0, "premier bilan = référence");
        vm.CoherenceStatus.Should().Be(Text.Get("coh.status.ok"));
        int lines = vm.Results.Count;

        Add(vm, K("K1", "INCONNU-1"));
        var d = vm.RunLiveCheckNow();
        d.NewFindings.Should().ContainSingle(f => f.RuleId == "article.unknown-article");
        vm.CoherenceStatus.Should().Be(Text.Format("coh.status", d.Errors, d.Warnings));
        vm.Results.Skip(lines).Should().Contain(l => l.Contains(vm.Registry.Find("catalog.reference.adopt")!.Title), "la correction proposée est citée");
        vm.CheckPanel.IsStale.Should().BeFalse("le panneau reçoit le bilan");

        vm.RunLiveCheckNow().NewCount.Should().Be(0, "constat déjà annoncé");

        // sans base de référence, la correction est indisponible : rien n'est modifié
        int steps = vm.Doc.UndoHistory.Count;
        vm.FixNext().Should().BeNull();
        vm.Doc.UndoHistory.Count.Should().Be(steps);
    }

    [Fact]
    public void Toggling_live_check_is_saved_in_the_settings()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        vm.Registry.Execute("check.live.toggle");
        vm.LiveCheckEnabled.Should().BeFalse();
        rig.Vm().LiveCheckEnabled.Should().BeFalse("préférence enregistrée");
    }

    [Fact]
    public void Reference_base_is_built_from_a_vlib_searched_and_missing_articles_are_adopted()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = rig.Vm(ui);
        var source = Path.Combine(rig.Root, "source.vlib");
        SqliteArticleCatalog.Create(source, "EUR", new[] { Art("DEMO-KA-24", "Relais d'interface 24 V"), Art("DEMO-KA-230", "Relais d'interface 230 V") });
        vm.Registry.Execute("catalog.create", new CreateCatalogArgs(Path.Combine(rig.Root, "travail.vlib"), "EUR")).Should().BeTrue();

        vm.BuildReference(source).Written.Should().Be(2);
        File.Exists(vm.ReferencePath).Should().BeTrue();
        vm.Reference!.Count.Should().Be(2);

        // recherche : choix du second résultat dans le formulaire
        ui.Prompt = "relais 230";
        ui.FormEdit = fields => fields[0].Text = fields[0].Choices![0];
        vm.Registry.Execute("catalog.reference.search").Should().BeTrue();
        vm.ArticleCatalog!.Find("DEMO-KA-230").Should().NotBeNull();

        // adoption des manquants : la référence du composant devient connue, le constat disparaît
        Add(vm, K("KA1", "DEMO-KA-24"));
        vm.RunLiveCheckNow();
        vm.CheckSvc.LastReport!.Findings.Should().Contain(f => f.RuleId == "article.unknown-article" && f.Detail.Trim() == "DEMO-KA-24");
        vm.FixNext(vm.CheckSvc.LastReport.Findings.First(f => f.RuleId == "article.unknown-article")).Should().Be("catalog.reference.adopt");
        vm.ArticleCatalog.Find("DEMO-KA-24").Should().NotBeNull();
        vm.RunLiveCheckNow();
        vm.CheckSvc.LastReport!.Findings.Should().NotContain(f => f.RuleId == "article.unknown-article");
    }
}
