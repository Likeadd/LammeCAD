using System.Diagnostics;
using FluentAssertions;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Plugins;
using LammeCAD.Domain.Reports;
using LammeCAD.Domain.Verification;
using LammeCAD.Domain.Tests.Verification;
using LammeCAD.TestSupport;
using Xunit;

namespace LammeCAD.Domain.Tests.Plugins;

public class RuleSetTests
{
    private const string FourForms = """
        { "format": "lammecad-rules/1", "rules": [
          { "id": "tag-pattern", "title": "Repère de forme Q+chiffres", "severity": "warning", "source": "Components", "field": "tag",
            "check": { "kind": "pattern", "pattern": "^Q[0-9]+$" } },
          { "id": "terminal-article", "title": "Borne sans article", "severity": "info", "source": "Terminals", "field": "article", "check": { "kind": "required" } },
          { "id": "unique-tag", "source": "Components", "field": "tag", "check": { "kind": "unique" } },
          { "id": "section-range", "severity": "error", "source": "Cables", "field": "section", "check": { "kind": "range", "min": 2, "max": 240 } } ] }
        """;

    private static IReadOnlyList<IVerificationRule> Rules(string json = FourForms) => RuleSet.Parse(json).ToRules("demo.rules");

    private static VerificationReport RunOnG1(IReadOnlyList<IVerificationRule> rules) =>
        ProjectVerifier.Run(Vk.Ctx(VerificationFixtures.G1(), VerificationFixtures.Symbols(), articles: LayoutKit.ArticleCatalog(), extra: rules),
            id => id.StartsWith("plugin.", StringComparison.Ordinal));

    [Fact]
    public void The_four_forms_give_exact_findings_on_G1()
    {
        var report = RunOnG1(Rules());
        report.Findings.Select(f => $"{f.Severity} {f.RuleId} #{Vk.N(f.Subject)} {f.Detail}").Should().Equal(
            "Error plugin.demo.rules.section-range #14 section = 1.5 hors de [2 ; 240]",
            "Warning plugin.demo.rules.tag-pattern #3 tag = « K1 » ne respecte pas le motif",
            "Warning plugin.demo.rules.tag-pattern #4 tag = « K1 » ne respecte pas le motif",
            "Warning plugin.demo.rules.unique-tag #3 tag en double : K1",
            "Warning plugin.demo.rules.unique-tag #4 tag en double : K1",
            "Info plugin.demo.rules.terminal-article #12 article absent");
        report.Findings.Should().OnlyContain(f => f.Module == "plugin");
        report.Rules.Should().OnlyContain(r => r.Origin == RuleOrigin.Plugin && RuleDescriptor.IsValidId(r.Id));
    }

    [Fact]
    public void Plugin_rules_obey_project_settings()
    {
        var es = VerificationFixtures.G1();
        es[0] = new ProjectInfo { Id = VerificationFixtures.Id(1), Settings = ValueMap.Empty.With("check.rule.plugin.demo.rules.unique-tag", "off").With("check.rule.plugin.demo.rules.tag-pattern", "error") };
        var report = ProjectVerifier.Run(Vk.Ctx(es, VerificationFixtures.Symbols(), extra: Rules()), id => id.StartsWith("plugin.", StringComparison.Ordinal));
        report.Skipped.Select(s => s.RuleId).Should().Contain("plugin.demo.rules.unique-tag");
        report.Findings.Where(f => f.RuleId.EndsWith("tag-pattern", StringComparison.Ordinal)).Should().OnlyContain(f => f.Severity == Severity.Error);
        report.Findings.Should().NotContain(f => f.RuleId.EndsWith("unique-tag", StringComparison.Ordinal));
        // les réglages d'une règle d'extension connue ne sont pas « invalides »
        ProjectVerifier.Run(Vk.Ctx(es, VerificationFixtures.Symbols(), extra: Rules())).Findings.Should().NotContain(f => f.RuleId == "check.invalid-setting");
    }

    [Fact]
    public void Empty_values_are_only_reported_by_required()
    {
        var json = """{ "format": "lammecad-rules/1", "rules": [ { "id": "r", "source": "Terminals", "field": "article", "check": { "kind": "pattern", "pattern": "^A" } } ] }""";
        RunOnG1(Rules(json)).Findings.Should().BeEmpty();
    }

    [Fact]
    public void A_range_rule_reports_non_numeric_values_and_accepts_bounds()
    {
        var json = """{ "format": "lammecad-rules/1", "rules": [ { "id": "r", "source": "Components", "field": "tag", "check": { "kind": "range", "min": 0, "max": 10 } } ] }""";
        RunOnG1(Rules(json)).Findings.Select(f => f.Detail).Should().OnlyContain(d => d.Contains("n'est pas numérique"));
        var ok = """{ "format": "lammecad-rules/1", "rules": [ { "id": "r", "source": "Cables", "field": "section", "check": { "kind": "range", "min": 1.5, "max": 1.5 } } ] }""";
        RunOnG1(Rules(ok)).Findings.Should().BeEmpty();
    }

    // ---------- refus : chacun avec son message ----------

    private static string Rule(string body) => "{ \"format\": \"lammecad-rules/1\", \"rules\": [ " + body + " ] }";

    [Theory]
    [InlineData("{ \"format\": \"lammecad-rules/2\", \"rules\": [] }", "format inconnu")]
    [InlineData("{ \"format\": \"lammecad-rules/1\", \"rules\": [], \"rules\": [] }", "doublon")]
    [InlineData("{ \"id\": \"A\", \"id\": \"b\" }", "")]
    public void Document_level_violations_are_refused(string json, string _) =>
        FluentActions.Invoking(() => RuleSet.Parse(json)).Should().Throw<InvalidDataException>();

    [Theory]
    [InlineData("{ \"id\": \"Bad_Id\", \"source\": \"Components\", \"field\": \"tag\", \"check\": { \"kind\": \"required\" } }", "identifiant invalide")]
    [InlineData("{ \"id\": \"r\", \"source\": \"Issues\", \"field\": \"kind\", \"check\": { \"kind\": \"required\" } }", "source Issues n'est pas autorisée")]
    [InlineData("{ \"id\": \"r\", \"source\": \"Bom\", \"field\": \"tag\", \"check\": { \"kind\": \"required\" } }", "source Bom n'est pas autorisée")]
    [InlineData("{ \"id\": \"r\", \"source\": \"Inconnue\", \"field\": \"tag\", \"check\": { \"kind\": \"required\" } }", "source inconnue")]
    [InlineData("{ \"id\": \"r\", \"source\": \"7\", \"field\": \"tag\", \"check\": { \"kind\": \"required\" } }", "source inconnue")]
    [InlineData("{ \"id\": \"r\", \"source\": \"Components\", \"field\": \"nope\", \"check\": { \"kind\": \"required\" } }", "champ inconnu")]
    [InlineData("{ \"id\": \"r\", \"source\": \"Components\", \"field\": \"attr.x\", \"check\": { \"kind\": \"required\" } }", "champ inconnu")]
    [InlineData("{ \"id\": \"r\", \"source\": \"Components\", \"field\": \"tag\", \"severity\": \"fatal\", \"check\": { \"kind\": \"required\" } }", "gravité inconnue")]
    [InlineData("{ \"id\": \"r\", \"source\": \"Components\", \"field\": \"tag\", \"check\": { \"kind\": \"magic\" } }", "type de contrôle inconnu")]
    [InlineData("{ \"id\": \"r\", \"source\": \"Components\", \"field\": \"tag\", \"check\": { \"kind\": \"pattern\", \"pattern\": \"(\" } }", "motif refusé")]
    [InlineData("{ \"id\": \"r\", \"source\": \"Components\", \"field\": \"tag\", \"check\": { \"kind\": \"pattern\", \"pattern\": \"(?<=a)b\" } }", "motif refusé")]
    [InlineData("{ \"id\": \"r\", \"source\": \"Components\", \"field\": \"tag\", \"check\": { \"kind\": \"pattern\", \"pattern\": \"(a)\\\\1\" } }", "motif refusé")]
    [InlineData("{ \"id\": \"r\", \"source\": \"Components\", \"field\": \"tag\", \"check\": { \"kind\": \"range\", \"min\": 5, \"max\": 1 } }", "min supérieur à max")]
    [InlineData("{ \"id\": \"r\", \"source\": \"Components\", \"field\": \"tag\", \"check\": { \"kind\": \"range\", \"min\": 1 } }", "« max »")]
    [InlineData("{ \"id\": \"r\", \"source\": \"Components\", \"field\": \"tag\", \"check\": { \"kind\": \"range\", \"min\": 1, \"max\": \"x\" } }", "nombre fini attendu")]
    [InlineData("{ \"id\": \"r\", \"source\": \"Components\", \"field\": \"tag\", \"check\": { \"kind\": \"required\", \"extra\": 1 } }", "propriété inconnue")]
    [InlineData("{ \"id\": \"r\", \"source\": \"Components\", \"field\": \"tag\", \"extra\": 1, \"check\": { \"kind\": \"required\" } }", "propriété inconnue")]
    public void Invalid_rules_are_refused_naming_the_rule_and_the_reason(string rule, string reason) =>
        FluentActions.Invoking(() => RuleSet.Parse(Rule(rule))).Should().Throw<InvalidDataException>().WithMessage($"*{reason}*");

    [Fact]
    public void One_invalid_rule_invalidates_the_whole_set_naming_the_rule()
    {
        var json = Rule("{ \"id\": \"ok\", \"source\": \"Components\", \"field\": \"tag\", \"check\": { \"kind\": \"required\" } }, " +
                        "{ \"id\": \"mauvaise\", \"source\": \"Components\", \"field\": \"nope\", \"check\": { \"kind\": \"required\" } }");
        FluentActions.Invoking(() => RuleSet.Parse(json)).Should().Throw<InvalidDataException>().WithMessage("*mauvaise*");
    }

    [Fact]
    public void A_pattern_longer_than_256_characters_is_refused()
    {
        var json = Rule("{ \"id\": \"r\", \"source\": \"Components\", \"field\": \"tag\", \"check\": { \"kind\": \"pattern\", \"pattern\": \"" + new string('a', 257) + "\" } }");
        FluentActions.Invoking(() => RuleSet.Parse(json)).Should().Throw<InvalidDataException>().WithMessage("*256*");
    }

    [Fact]
    public void More_than_five_hundred_rules_or_a_file_over_one_mebibyte_are_refused()
    {
        var many = Rule(string.Join(", ", Enumerable.Range(0, 501).Select(i => $"{{ \"id\": \"r{i}\", \"source\": \"Components\", \"field\": \"tag\", \"check\": {{ \"kind\": \"required\" }} }}")));
        FluentActions.Invoking(() => RuleSet.Parse(many)).Should().Throw<InvalidDataException>().WithMessage("*500*");
        var big = Rule("{ \"id\": \"r\", \"title\": \"" + new string('x', RuleSet.MaxBytes) + "\", \"source\": \"Components\", \"field\": \"tag\", \"check\": { \"kind\": \"required\" } }");
        FluentActions.Invoking(() => RuleSet.Parse(big)).Should().Throw<InvalidDataException>().WithMessage("*1 Mio*");
    }

    [Fact]
    public void Merge_refuses_a_duplicate_rule_id()
    {
        var a = RuleSet.Parse(FourForms);
        FluentActions.Invoking(() => RuleSet.Merge(new[] { a, a })).Should().Throw<InvalidDataException>().WithMessage("*en double*");
        RuleSet.Merge(new[] { a, RuleSet.Empty }).Rules.Should().HaveCount(4);
    }

    // ---------- temps linéaire ----------

    [Fact]
    public void A_catastrophic_pattern_is_evaluated_in_linear_time()
    {
        var es = new List<Entity>
        {
            new ProjectInfo { Id = VerificationFixtures.Id(1) }, new Folio { Id = VerificationFixtures.Id(2) },
            new Component { Id = VerificationFixtures.Id(3), Tag = new string('a', 100_000) + "!" },
            new SymbolInstance { Id = VerificationFixtures.Id(4), FolioId = VerificationFixtures.Id(2), SymbolKey = VerificationFixtures.Coil, ComponentId = VerificationFixtures.Id(3) },
        };
        var rule = Rules(Rule("{ \"id\": \"r\", \"source\": \"Components\", \"field\": \"tag\", \"check\": { \"kind\": \"pattern\", \"pattern\": \"(a+)+$\" } }")).Single();
        var ctx = Vk.Ctx(es, VerificationFixtures.Symbols(), extra: new[] { rule });
        ctx.Records(ReportSource.Components);   // la collecte est partagée : seule l'évaluation est mesurée
        var sw = Stopwatch.StartNew();
        var findings = rule.Evaluate(ctx).ToList();
        sw.Elapsed.TotalMilliseconds.Should().BeLessThan(100);
        findings.Should().ContainSingle();
    }

    [Fact]
    public void Each_source_is_collected_once_per_context_and_shared_between_rules()
    {
        var ctx = Vk.Ctx(VerificationFixtures.G1(), VerificationFixtures.Symbols(), extra: Rules());
        ctx.Records(ReportSource.Components).Should().BeSameAs(ctx.Records(ReportSource.Components));
    }
}
