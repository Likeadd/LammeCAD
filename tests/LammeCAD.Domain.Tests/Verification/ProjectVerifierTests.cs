using System.Diagnostics;
using FluentAssertions;
using LammeCAD.Domain.Calc;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Layout;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Verification;
using LammeCAD.TestSupport;
using Xunit;

namespace LammeCAD.Domain.Tests.Verification;

public class ProjectVerifierTests
{
    // ---------- G1 : liste complète et triée, figée ----------

    [Fact]
    public void G1_yields_the_exact_sorted_finding_list()
    {
        var report = Vk.RunG1();
        report.Findings.Select(Vk.Line).Should().Equal(
            // erreurs (module, règle, sujet) : l'élément d'implantation dont la cible (#99) a été supprimé, la source L1/N en court-circuit, les deux K1
            "Error layout.missing-target #16 00000063000000000000000000000000",
            "Error potential.short-circuit #9 L1 / N",
            "Error tag.duplicate-tag #3 K1",
            "Error tag.duplicate-tag #4 K1",
            // avertissements : câble W1 sans âme (un seul constat : cable.cores-missing est supprimé), K1 bornier et K1 équipements, borne X1:3 non raccordée
            "Warning cable.no-cores #14 W1",
            "Warning tag.duplicate-across-kinds #3 K1",
            "Warning tag.duplicate-across-kinds #4 K1",
            "Warning tag.duplicate-across-kinds #13 K1",
            "Warning terminal.unwired #12 X1:3",
            // informations : Q1 sans article ; la source (symbole de rôle Source sans composant ni article) est un « équipement » sans article (justifié : G1 ne lui en donne pas)
            "Info cable.missing-length #14 W1",
            "Info device.no-article #5 Q1",
            "Info device.no-article #9 g1.src");
        report.Count(Severity.Error).Should().Be(4);
        report.Worst.Should().Be(Severity.Error);
        report.Findings.Should().NotContain(f => f.RuleId == "cable.cores-missing", "un seul constat par câble sans âme");
        report.Skipped.Should().BeEmpty();
    }

    [Fact]
    public void G1_messages_are_french_titles_and_details_are_the_original_ones()
    {
        var report = Vk.RunG1();
        report.Findings.Should().OnlyContain(f => f.Message.Length > 0 && f.Message != f.RuleId);
        report.Findings.First(f => f.RuleId == "potential.short-circuit").Message.Should().Be("Court-circuit entre potentiels nommés");
        report.Findings.Where(f => f.Subject == null).Should().BeEmpty("sujet toujours renseigné pour les règles intégrées");
        var across = report.Findings.First(f => f.RuleId == "tag.duplicate-across-kinds" && Vk.N(f.Subject) == 13);
        across.Related.Select(r => Vk.N(r)).Should().Equal(3, 4);
        report.Findings.Should().OnlyContain(f => f.FolioId == null || f.FolioId == VerificationFixtures.Id(2));
    }

    [Fact]
    public void G1_findings_carry_the_documented_rules_in_rules_evaluated()
    {
        var report = Vk.RunG1();
        report.Rules.Select(r => r.Id).Should().Contain(new[] { "device.no-article", "terminal.unwired", "cable.no-cores", "tag.duplicate-across-kinds", "check.invalid-setting" });
        report.Rules.Should().BeEquivalentTo(ProjectVerifier.BuiltInRules);
    }

    [Fact]
    public void An_empty_project_has_no_error()
    {
        var es = new List<Entity> { new ProjectInfo { Id = VerificationFixtures.Id(1) }, new Folio { Id = VerificationFixtures.Id(2) } };
        var report = ProjectVerifier.Run(Vk.Ctx(es, VerificationFixtures.Symbols(), articles: LayoutKit.ArticleCatalog()));
        report.Count(Severity.Error).Should().Be(0);
        report.Findings.Should().BeEmpty();
    }

    // ---------- invariant 2 : pas de recalcul ----------

    [Fact]
    public void Potentials_are_never_recomputed_a_provided_fabricated_issue_is_relayed()
    {
        var es = VerificationFixtures.G1();
        var fake = new Issue(IssueKind.FloatingWire, VerificationFixtures.Id(2), new NodeRef(VerificationFixtures.Id(404)), "fil fabriqué");
        var pot = new PotentialResult(new(), new(), new(), new List<Issue> { fake });
        var report = ProjectVerifier.Run(new VerificationContext(es, VerificationFixtures.Symbols(), null, pot));
        report.Findings.Should().Contain(f => f.RuleId == "potential.floating-wire" && f.Detail == "fil fabriqué" && Vk.N(f.Subject) == 404);
        report.Findings.Should().NotContain(f => f.RuleId == "potential.short-circuit", "le potentiel fourni fait foi : rien n'est recalculé");
    }

    [Fact]
    public void Without_potentials_dependent_rules_are_skipped_not_evaluated()
    {
        var report = Vk.RunG1(potentials: false);
        var skipped = report.Skipped.Where(s => s.Reason == "potentiels non calculés").Select(s => s.RuleId).ToList();
        skipped.Should().Contain(new[] { "potential.short-circuit", "terminal.unwired", "terminal.reserved-terminal-wired", "cable.protective-color-misuse", "cable.protective-core-missing" });
        report.Findings.Should().NotContain(f => f.Module == "potential" || f.RuleId == "terminal.unwired");
        report.Rules.Select(r => r.Id).Should().NotContain(skipped);
        report.Findings.Should().Contain(f => f.RuleId == "tag.duplicate-tag", "les autres règles sont évaluées");
    }

    [Fact]
    public void Without_an_article_catalog_article_rules_are_skipped_never_reported_clean()
    {
        var report = Vk.RunG1(articles: false);
        report.Skipped.Where(s => s.Reason == "catalogue d'articles absent").Select(s => s.RuleId).Should().Contain("article.unknown-article")
            .And.OnlyContain(id => id.StartsWith("article."));
        report.Findings.Should().NotContain(f => f.Module == "article");
    }

    [Fact]
    public void Device_model_is_built_once_per_run()
    {
        var counting = new Vk.CountingCatalog(VerificationFixtures.Symbols());
        var ctx = Vk.Ctx(VerificationFixtures.G1(), counting, articles: LayoutKit.ArticleCatalog());
        var before = counting.AllCalls;   // le calcul des potentiels n'a pas lu All
        ProjectVerifier.Run(ctx);
        (counting.AllCalls - before).Should().Be(1, "un seul DeviceModel.Build (renvois, articles, implantation, règles d'équipement le partagent)");
    }

    [Fact]
    public void An_adapter_without_requested_rules_does_not_call_its_engine()
    {
        var counting = new Vk.CountingCatalog(VerificationFixtures.Symbols());
        var ctx = Vk.Ctx(VerificationFixtures.G1(), counting);
        var report = ProjectVerifier.Run(ctx, id => id == "cable.no-cores");
        report.Findings.Select(f => f.RuleId).Should().Equal("cable.no-cores");
        counting.AllCalls.Should().Be(0, "aucun équipement n'est construit pour une règle de câble");
        ProjectVerifier.Run(ctx, id => id == "layout.missing-target").Findings.Should().ContainSingle();
    }

    [Fact]
    public void The_duplicate_tag_filter_runs_only_tag_rules()
    {
        bool Filter(string id) => id.StartsWith("tag.", StringComparison.Ordinal) || (id.Contains(".duplicate-", StringComparison.Ordinal) && id.EndsWith("-tag", StringComparison.Ordinal));
        var report = Vk.RunG1(Filter);
        report.Findings.Select(f => f.RuleId).Distinct().Should().BeEquivalentTo("tag.duplicate-tag", "tag.duplicate-across-kinds");
    }

    // ---------- réglages ----------

    [Fact]
    public void A_disabled_rule_is_skipped_with_its_reason_and_a_severity_override_applies()
    {
        var info = new ProjectInfo { Id = VerificationFixtures.Id(1), Settings = ValueMap.Empty.With("check.rule.tag.duplicate-tag", "off").With("check.rule.potential.short-circuit", "info") };
        var es = VerificationFixtures.G1();
        es[0] = info;
        var report = ProjectVerifier.Run(Vk.Ctx(es, VerificationFixtures.Symbols(), articles: LayoutKit.ArticleCatalog()));
        report.Skipped.Should().Contain(new SkippedRule("tag.duplicate-tag", "désactivée"));
        report.Findings.Should().NotContain(f => f.RuleId == "tag.duplicate-tag");
        report.Findings.Single(f => f.RuleId == "potential.short-circuit").Severity.Should().Be(Severity.Info);
        report.Findings.Single(f => f.RuleId == "layout.missing-target").Severity.Should().Be(Severity.Error);
    }

    [Fact]
    public void Disabling_cable_no_cores_brings_back_the_original_cores_missing_finding()
    {
        var es = VerificationFixtures.G1();
        es[0] = new ProjectInfo { Id = VerificationFixtures.Id(1), Settings = ValueMap.Empty.With("check.rule.cable.no-cores", "off") };
        var report = ProjectVerifier.Run(Vk.Ctx(es, VerificationFixtures.Symbols()));
        report.Findings.Select(f => f.RuleId).Should().Contain("cable.cores-missing").And.NotContain("cable.no-cores");
    }

    [Fact]
    public void Unreadable_or_unknown_settings_are_reported_and_defaults_are_kept()
    {
        var es = VerificationFixtures.G1();
        es[0] = new ProjectInfo { Id = VerificationFixtures.Id(1), Settings = ValueMap.Empty.With("check.rule.inconnue", "error").With("check.rule.potential.short-circuit", "rouge") };
        var report = ProjectVerifier.Run(Vk.Ctx(es, VerificationFixtures.Symbols()));
        report.Findings.Where(f => f.RuleId == "check.invalid-setting").Select(f => f.Detail).Should().Equal("check.rule.inconnue = error", "check.rule.potential.short-circuit = rouge");
        report.Findings.Single(f => f.RuleId == "potential.short-circuit").Severity.Should().Be(Severity.Error);
    }

    // ---------- bandeaux ----------

    [Fact]
    public void Indicative_modules_carry_their_disclaimers_only_when_a_finding_is_present()
    {
        var report = Vk.RunG1();
        report.Disclaimers.Should().Equal(new[] { LayoutReport.Disclaimer });
        var power = ProjectVerifier.Run(Vk.Ctx(new List<Entity>
        {
            new ProjectInfo { Id = VerificationFixtures.Id(1) }, new Board { Id = VerificationFixtures.Id(2), Tag = "TD1" }, new Board { Id = VerificationFixtures.Id(3), Tag = "TD1" },
        }, VerificationFixtures.Symbols()));
        power.Findings.Should().Contain(f => f.RuleId == "power.duplicate-board-tag");
        power.Disclaimers.Should().Contain(CalcConstants.CalcDisclaimer);
        ProjectVerifier.Run(Vk.Ctx(new List<Entity> { new ProjectInfo { Id = VerificationFixtures.Id(1) } }, VerificationFixtures.Symbols())).Disclaimers.Should().BeEmpty();
    }

    // ---------- invariant 3 : déterminisme ----------

    [Theory]
    [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)] [InlineData(5)] [InlineData(6)] [InlineData(7)] [InlineData(8)]
    public void Run_is_invariant_under_permutation_of_the_entities(int seed)
    {
        var baseReport = ProjectVerifier.Run(Vk.Ctx(AdapterTests.Rich(), VerificationFixtures.Symbols(), articles: LayoutKit.ArticleCatalog()));
        var shuffled = ProjectVerifier.Run(Vk.Ctx(Vk.Shuffle(AdapterTests.Rich(), seed), VerificationFixtures.Symbols(), articles: LayoutKit.ArticleCatalog()));
        shuffled.Should().BeEquivalentTo(baseReport, o => o.WithStrictOrdering());
        VerificationJson.Write(shuffled).Should().Be(VerificationJson.Write(baseReport));
    }

    [Fact]
    public void Null_entity_or_duplicate_id_is_an_argument_exception()
    {
        var es = VerificationFixtures.G1();
        es.Add(es[3]);
        FluentActions.Invoking(() => new VerificationContext(es, VerificationFixtures.Symbols(), null, null)).Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => new VerificationContext(new List<Entity> { null! }, VerificationFixtures.Symbols(), null, null)).Should().Throw<ArgumentException>();
    }

    // ---------- performance ----------

    [Fact]
    public void Run_with_provided_potentials_on_the_load_project_stays_under_two_seconds()
    {
        var folio = new Folio { Id = new EntityId(Guid.NewGuid()), Number = 1 };
        var es = new List<Entity> { new ProjectInfo { Id = new EntityId(Guid.NewGuid()) }, folio };
        for (int i = 0; i < 5000; i++)
            es.Add(new SymbolInstance { Id = new EntityId(Guid.NewGuid()), FolioId = folio.Id, SymbolKey = VerificationFixtures.Dev, Position = new Point2(10 * (i % 100), 10 * (i / 100)), Tag = "Q" + i });
        for (int i = 0; i < 20000; i++)
        {
            double x = 5 + (10 * (i % 100));
            es.Add(new Wire { Id = new EntityId(Guid.NewGuid()), FolioId = folio.Id, Points = ValueList.Of(new Point2(x, 500 + (i / 100) * 3), new Point2(x + 4, 500 + (i / 100) * 3)) });
        }
        var syms = VerificationFixtures.Symbols();
        var pot = Vk.Potentials(es, syms);
        var times = new List<double>();
        for (int run = 0; run < 5; run++)
        {
            var ctx = new VerificationContext(es, syms, LayoutKit.ArticleCatalog(), pot);
            var sw = Stopwatch.StartNew();
            ProjectVerifier.Run(ctx);
            times.Add(sw.Elapsed.TotalSeconds);
        }
        times.Sort();
        times[2].Should().BeLessThan(2.0, "médiane de 5 exécutions, potentiels fournis");
    }
}
