using FluentAssertions;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Verification;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Verification;
using LammeCAD.TestSupport;
using Xunit;

namespace LammeCAD.Application.Tests;

/// <summary>Assistant de cohérence : constats nouveaux par empreinte, corrections proposées, rapport d'arrière-plan périmé ignoré.</summary>
public class CoherenceAssistantTests
{
    private static Component K(int n, string tag) => new() { Id = RevisionFixtures.Id(n), Tag = tag, ArticleRef = "INCONNU-" + tag };

    private static (ProjectDocument Doc, VerificationService Svc) Scene(params Component[] comps)
    {
        var doc = new ProjectDocument();
        doc.Load(VerificationFixtures.G1());
        if (comps.Length > 0)
        {
            using var tx = doc.Begin("test");
            foreach (var c in comps) tx.Add(c);
            tx.Commit();
        }
        return (doc, new VerificationService(doc, VerificationFixtures.Symbols, () => new InMemoryArticleCatalog(), () => null));
    }

    private static void Add(ProjectDocument doc, Component c)
    {
        using var tx = doc.Begin("ajout");
        tx.Add(c);
        tx.Commit();
    }

    [Fact]
    public void The_first_report_is_the_baseline_and_only_findings_that_appear_afterwards_are_announced()
    {
        var (doc, svc) = Scene();
        var a = new CoherenceAssistant();
        var first = a.Observe(svc.Run());
        first.NewCount.Should().Be(0, "le premier bilan sert de référence");
        first.Total.Should().BeGreaterThan(0, "G1 contient déjà des constats");

        a.Observe(svc.Run()).NewCount.Should().Be(0, "rien n'a changé");

        Add(doc, K(9001, "ZZ9"));
        Add(doc, K(9002, "ZZ9"));
        var d = a.Observe(svc.Run());
        d.NewCount.Should().BeGreaterThan(0);
        d.NewFindings.Should().Contain(f => f.RuleId == "article.unknown-article");
        d.NewFindings.Count.Should().BeLessThanOrEqualTo(CoherenceAssistant.MaxAnnounced);
        d.NewFindings.Select(f => (int)f.Severity).Should().BeInDescendingOrder();

        a.Reset();
        a.Observe(svc.Run()).NewCount.Should().Be(0, "après Reset, nouvelle référence");
    }

    [Fact]
    public void Fixes_point_to_existing_commands_and_the_next_fixable_finding_is_the_most_severe()
    {
        CoherenceAssistant.FixFor("tag.duplicate-tag").Should().Be("tag.auto");
        CoherenceAssistant.FixFor("layout.handle-misaligned").Should().Be("layout.handle.align");
        CoherenceAssistant.FixFor("article.unknown-article").Should().Be("catalog.reference.adopt");
        CoherenceAssistant.FixFor("potential.short-circuit").Should().BeNull("aucune correction automatique sûre d'un court-circuit");

        var (_, svc) = Scene(K(9001, "ZZ9"), K(9002, "ZZ9"));
        var report = svc.Run();
        var next = CoherenceAssistant.NextFixable(report)!;
        CoherenceAssistant.FixFor(next.RuleId).Should().NotBeNull();
        report.Findings.Where(f => CoherenceAssistant.FixFor(f.RuleId) != null).Max(f => f.Severity).Should().Be(next.Severity);
        var dup = report.Findings.First(f => f.RuleId == "article.unknown-article");
        CoherenceAssistant.NextFixable(report, dup).Should().BeSameAs(dup, "le constat choisi passe en premier");
        CoherenceAssistant.NextFixable(null).Should().BeNull();
    }

    [Fact]
    public void A_background_report_is_accepted_only_if_the_document_did_not_change_meanwhile()
    {
        var (doc, svc) = Scene();
        var snap = svc.Snapshot();
        var report = VerificationService.Evaluate(snap);
        Add(doc, K(9003, "ZZ8"));
        svc.Accept(snap, report).Should().BeFalse("document modifié pendant le calcul");
        svc.LastReport.Should().BeNull();

        var snap2 = svc.Snapshot();
        int updated = 0;
        svc.Updated += (_, _) => updated++;
        svc.Accept(snap2, VerificationService.Evaluate(snap2)).Should().BeTrue();
        svc.IsStale.Should().BeFalse();
        updated.Should().Be(1);
    }
}
