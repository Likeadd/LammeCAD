using FluentAssertions;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Variants;
using LammeCAD.Domain.Entities;
using LammeCAD.Infrastructure.Persistence;
using LammeCAD.TestSupport;
using Xunit;

namespace LammeCAD.Cli.Tests;

[Collection("cli")]
public class VariantOptionTests
{
    [Fact]
    public void The_active_variant_is_read_unless_another_one_is_named()
    {
        using var w = new Workspace();
        var doc = new ProjectDocument();
        doc.Load(VerificationFixtures.G1());
        var svc = new VariantService(doc);
        var v = svc.Create("Vide");
        svc.Create("Complète");
        svc.Assign(doc.Folios.Select(f => f.Id).ToList(), new[] { "v2" });
        svc.Activate(v.Id);
        ProjectStore.Save(doc, w.P("v.vcad"));

        string Check(params string[] more) => w.Run(new[] { "check", "v.vcad", "--fail-on", "never", "--symbols", w.Symbols }.Concat(more).ToArray()).Out;
        Check().Should().NotContain("potential.short-circuit");
        Check("--variant", "complète").Should().Contain("potential.short-circuit");
        Check("--variant", "tout").Should().Contain("potential.short-circuit");
        var bad = w.Run("check", "v.vcad", "--variant", "Autre", "--symbols", w.Symbols);
        bad.Code.Should().Be(2);
        bad.Err.Should().Contain("Vide, Complète");
    }
}
