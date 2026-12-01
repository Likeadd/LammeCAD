using System.Text.Json;
using FluentAssertions;
using LammeCAD.Domain.Calc;
using LammeCAD.Domain.Reports;
using LammeCAD.Domain.Verification;
using LammeCAD.TestSupport;
using Xunit;

namespace LammeCAD.Domain.Tests.Verification;

public class VerificationJsonTests
{
    private static string G1Json(string? path = "g1.vcad")
    {
        var ctx = Vk.Ctx(VerificationFixtures.G1(), VerificationFixtures.Symbols(), articles: LayoutKit.ArticleCatalog());
        return VerificationJson.Write(ProjectVerifier.Run(ctx), new VerificationJsonOptions(path, "abc", 2, ctx));
    }

    [Fact]
    public void Output_has_the_documented_shape_and_property_order()
    {
        using var doc = JsonDocument.Parse(G1Json());
        var root = doc.RootElement;
        root.EnumerateObject().Select(p => p.Name).Should().Equal("format", "input", "summary", "disclaimers", "rules", "skipped", "findings");
        root.GetProperty("format").GetString().Should().Be("lammecad-check/1");
        root.GetProperty("input").EnumerateObject().Select(p => p.Name).Should().Equal("path", "contentSha256", "schemaVersion");
        var summary = root.GetProperty("summary");
        summary.GetProperty("error").GetInt32().Should().Be(4);
        summary.GetProperty("warning").GetInt32().Should().Be(5);
        summary.GetProperty("info").GetInt32().Should().Be(2);
        summary.GetProperty("worst").GetString().Should().Be("error");
        var f = root.GetProperty("findings")[0];
        f.EnumerateObject().Select(p => p.Name).Should().Equal("rule", "severity", "module", "subject", "subjectText", "related", "folio", "message", "detail", "fingerprint");
        root.GetProperty("rules")[0].EnumerateObject().Select(p => p.Name).Should().Equal("id", "module", "severity", "origin");
        root.GetProperty("rules")[0].GetProperty("origin").GetString().Should().Be("builtIn");
    }

    [Fact]
    public void Output_is_reproducible_lf_only_indented_by_two_and_without_date_or_version()
    {
        var a = G1Json();
        a.Should().Be(G1Json());
        a.Should().NotContain("\r").And.NotContain("\t");
        a.Split('\n')[1].Should().StartWith("  \"format\"");
        a.ToLowerInvariant().Should().NotContain("\"version").And.NotContain("utc").And.NotContain("\"date");
        a.Should().NotStartWith("\uFEFF");
    }

    [Fact]
    public void Control_characters_of_the_file_are_escaped()
    {
        var es = VerificationFixtures.G1();
        var i = es.FindIndex(e => e is LammeCAD.Domain.Entities.Cable);
        es[i] = ((LammeCAD.Domain.Entities.Cable)es[i]) with { Tag = "W\u001b[31m1\u0085" };
        var ctx = Vk.Ctx(es, VerificationFixtures.Symbols());
        var json = VerificationJson.Write(ProjectVerifier.Run(ctx), new VerificationJsonOptions(Context: ctx));
        json.Should().Contain("\\u001B[31m").And.NotContain("\u001b").And.NotContain("\u0085");
    }

    [Fact]
    public void Skipped_rules_and_disclaimers_are_listed()
    {
        var ctx = Vk.Ctx(VerificationFixtures.G1(), VerificationFixtures.Symbols(), potentials: false);
        using var doc = JsonDocument.Parse(VerificationJson.Write(ProjectVerifier.Run(ctx), new VerificationJsonOptions(Context: ctx)));
        doc.RootElement.GetProperty("skipped").EnumerateArray().Select(e => e.GetProperty("id").GetString()).Should().Contain("potential.short-circuit");
        doc.RootElement.GetProperty("disclaimers").EnumerateArray().Select(e => e.GetString()).Should().Contain(LammeCAD.Domain.Layout.LayoutReport.Disclaimer);
        doc.RootElement.GetProperty("disclaimers").GetArrayLength().Should().Be(1);
        CalcConstants.CalcDisclaimer.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public void Folio_is_the_folio_number_and_subject_text_the_designation()
    {
        using var doc = JsonDocument.Parse(G1Json());
        var dup = doc.RootElement.GetProperty("findings").EnumerateArray().First(f => f.GetProperty("rule").GetString() == "tag.duplicate-tag");
        dup.GetProperty("subjectText").GetString().Should().Be("K1");
        dup.GetProperty("folio").GetInt32().Should().Be(1);
        dup.GetProperty("related").GetArrayLength().Should().Be(0);
    }
}
