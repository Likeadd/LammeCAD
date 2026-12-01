using System.Security.Cryptography;
using System.Text;
using FluentAssertions;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Verification;
using Xunit;

namespace LammeCAD.Domain.Tests.Verification;

public class FindingTests
{
    private static Finding F(string rule = "tag.duplicate-tag", Severity s = Severity.Error, string module = "tag", int? subject = 3, string detail = "K1") =>
        new(rule, s, module, subject is { } n ? new EntityId(new Guid(n, 0, 0, new byte[8])) : null, ValueList<EntityId>.Empty, null, "Titre", detail);

    [Fact]
    public void Fingerprint_is_sha256_hex_of_rule_subject_and_detail()
    {
        var f = F();
        var expected = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("tag.duplicate-tag\n00000003000000000000000000000000\nK1"))).ToLowerInvariant();
        f.Fingerprint.Should().Be(expected).And.MatchRegex("^[0-9a-f]{64}$");
        F().Fingerprint.Should().Be(f.Fingerprint, "stable d'une instance à l'autre");
        F(detail: "K2").Fingerprint.Should().NotBe(f.Fingerprint);
        F(subject: null).Fingerprint.Should().Be(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("tag.duplicate-tag\n\nK1"))).ToLowerInvariant());
    }

    [Fact]
    public void Fingerprint_ignores_severity_message_and_related()
    {
        var a = F();
        var b = a with { Severity = Severity.Info, Message = "autre", Related = ValueList.Of(new EntityId(Guid.NewGuid())) };
        b.Fingerprint.Should().Be(a.Fingerprint);
    }

    [Fact]
    public void Report_sort_is_severity_descending_then_module_rule_subject_detail()
    {
        var list = new List<Finding>
        {
            F("b.b", Severity.Info, "b", 1), F("z.z", Severity.Error, "z", 1), F("a.a", Severity.Warning, "a", 2), F("a.a", Severity.Warning, "a", 1, "y"),
            F("a.a", Severity.Warning, "a", 1, "x"), F("c.c", Severity.Error, "c", 9),
        };
        list.Sort(VerificationReport.Compare);
        list.Select(f => $"{f.Severity}/{f.RuleId}/{Vk.N(f.Subject)}/{f.Detail}").Should().Equal(
            "Error/c.c/9/K1", "Error/z.z/1/K1", "Warning/a.a/1/x", "Warning/a.a/1/y", "Warning/a.a/2/K1", "Info/b.b/1/K1");
    }

    [Fact]
    public void Report_counts_and_worst()
    {
        var r = new VerificationReport(new[] { F(s: Severity.Warning), F(s: Severity.Info), F(s: Severity.Info) }.ToValueList(),
            ValueList<RuleDescriptor>.Empty, ValueList<SkippedRule>.Empty, ValueList<string>.Empty);
        r.Count(Severity.Info).Should().Be(2);
        r.Count(Severity.Error).Should().Be(0);
        r.Worst.Should().Be(Severity.Warning);
        new VerificationReport(ValueList<Finding>.Empty, ValueList<RuleDescriptor>.Empty, ValueList<SkippedRule>.Empty, ValueList<string>.Empty).Worst.Should().BeNull();
    }

    [Theory]
    [InlineData("tag.duplicate-tag", true)]
    [InlineData("plugin.demo.rules.tag-pattern", true)]
    [InlineData("a1.b-2.c", true)]
    [InlineData("tag", false)]
    [InlineData("Tag.duplicate", false)]
    [InlineData("tag.dup_licate", false)]
    [InlineData("", false)]
    public void Rule_ids_follow_the_documented_pattern(string id, bool ok) => RuleDescriptor.IsValidId(id).Should().Be(ok);

    [Fact]
    public void Settings_read_only_check_rule_keys_and_write_leaves_other_keys_alone()
    {
        var info = new ProjectInfo
        {
            Id = new EntityId(Guid.NewGuid()),
            Settings = ValueMap.Empty.With("tag.template", "K{n}").With("check.rule.potential.short-circuit", "warning").With("check.rule.tag.duplicate-tag", "off"),
        };
        var s = VerificationSettings.Read(info);
        s.Rules.Keys.Should().BeEquivalentTo("potential.short-circuit", "tag.duplicate-tag");
        s.Get("potential.short-circuit").Should().Be(new RuleSetting(true, Severity.Warning));
        s.Get("tag.duplicate-tag").Should().Be(new RuleSetting(false, null));
        s.Get("absent").Should().BeNull();

        var written = s.With("cable.no-cores", new RuleSetting(true, Severity.Error)).With("tag.duplicate-tag", new RuleSetting(true, null)).Write(info);
        written.Settings["tag.template"].Should().Be("K{n}");
        written.Settings.ContainsKey("check.rule.tag.duplicate-tag").Should().BeFalse("le réglage par défaut retire la clé");
        written.Settings["check.rule.cable.no-cores"].Should().Be("error");
        written.Settings["check.rule.potential.short-circuit"].Should().Be("warning");
        VerificationSettings.Read(null).Rules.Count.Should().Be(0);
    }

    [Fact]
    public void Unreadable_values_and_unknown_rules_are_reported_as_invalid()
    {
        var s = new VerificationSettings(ValueMap.Empty.With("inconnue", "error").With("potential.short-circuit", "rouge").With("tag.duplicate-tag", "info"));
        s.Get("potential.short-circuit").Should().BeNull();
        s.Invalid(id => id != "inconnue").Select(x => x.RuleId).Should().Equal("inconnue", "potential.short-circuit");
    }

    [Theory]
    [InlineData(false, null, "off")]
    [InlineData(true, null, "warning")]
    [InlineData(true, Severity.Error, "error")]
    [InlineData(true, Severity.Info, "info")]
    public void Format_and_parse_round_trip(bool enabled, Severity? sev, string text)
    {
        var s = new RuleSetting(enabled, sev);
        VerificationSettings.Format(s).Should().Be(text);
        VerificationSettings.Parse(text)!.Enabled.Should().Be(enabled);
    }
}
