using FluentAssertions;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Verification;
using LammeCAD.TestSupport;
using Xunit;

namespace LammeCAD.Domain.Tests.Verification;

/// <summary>Règles nouvelles de la phase 9 et cas limites de la spec (§ 12).</summary>
public class IntegrityRulesTests
{
    private static EntityId I(int n) => VerificationFixtures.Id(n);

    private sealed class Scene
    {
        public List<Entity> Es { get; } = new()
        {
            new ProjectInfo { Id = I(1) }, new Folio { Id = I(2), Number = 1 }, new TerminalStrip { Id = I(10), Tag = "X1" },
        };

        /// <summary>Symbole de borne (pins 1 et 2 reliées) posé en (x, 0) ; fil vers le bas si <paramref name="wired"/>.</summary>
        public SymbolLink Draw(int id, double x, bool wired)
        {
            Es.Add(new SymbolInstance { Id = I(id), FolioId = I(2), SymbolKey = VerificationFixtures.Term, Position = new Point2(x, 0) });
            if (wired) Es.Add(new Wire { Id = I(id + 1), FolioId = I(2), Points = ValueList.Of(new Point2(x, 5), new Point2(x, 50)) });
            return new SymbolLink(I(id), "");
        }

        public Scene Terminal(int id, string number, bool reserved = false, params SymbolLink?[] levels)
        {
            Es.Add(new Terminal
            {
                Id = I(id), StripId = I(10), Number = number, Reserved = reserved,
                Levels = (levels.Length == 0 ? new SymbolLink?[] { null } : levels).Select(l => new TerminalLevel { Symbol = l }).ToValueList(),
            });
            return this;
        }

        public VerificationReport Run(Func<string, bool>? filter = null) => ProjectVerifier.Run(Vk.Ctx(Es, VerificationFixtures.Symbols()), filter);
    }

    private static IEnumerable<string> Rules(VerificationReport r) => r.Findings.Select(f => f.RuleId);

    // ---------- terminal.unwired / terminal.reserved-terminal-wired ----------

    [Fact]
    public void A_non_reserved_terminal_with_no_connected_level_is_unwired()
    {
        var r = new Scene().Terminal(11, "3").Run();
        r.Findings.Should().ContainSingle(f => f.RuleId == "terminal.unwired").Which.Should().Match<Finding>(f => Vk.N(f.Subject) == 11 && f.Detail == "X1:3" && f.Severity == Severity.Warning);
    }

    [Fact]
    public void A_drawn_but_unconnected_symbol_does_not_count_as_wired()
    {
        var s = new Scene();
        s.Terminal(11, "3", false, s.Draw(20, 0, wired: false));
        Rules(s.Run()).Should().Contain("terminal.unwired");
    }

    [Fact]
    public void A_reserved_terminal_that_is_not_wired_is_not_reported()
    {
        var r = new Scene().Terminal(11, "R1", reserved: true).Run();
        Rules(r).Should().NotContain(new[] { "terminal.unwired", "terminal.reserved-terminal-wired" });
    }

    [Fact]
    public void A_wired_reserved_terminal_yields_only_reserved_terminal_wired()
    {
        var s = new Scene();
        s.Terminal(11, "R1", true, s.Draw(20, 0, wired: true));
        var r = s.Run();
        r.Findings.Where(f => Vk.N(f.Subject) == 11).Select(f => (f.RuleId, f.Severity)).Should().Equal(("terminal.reserved-terminal-wired", Severity.Error));
    }

    [Fact]
    public void A_terminal_with_one_connected_level_out_of_three_is_not_reported()
    {
        var s = new Scene();
        var l2 = s.Draw(20, 0, wired: true);
        s.Terminal(11, "5", false, null, l2, null);
        Rules(s.Run()).Should().NotContain("terminal.unwired");
    }

    [Fact]
    public void A_terminal_wired_only_by_a_cable_core_is_not_reported()
    {
        var s = new Scene();
        var link = s.Draw(20, 0, wired: false);
        s.Terminal(11, "5", false, link);
        s.Es.Add(new Cable { Id = I(30), Tag = "W1", CoreCount = 1 });
        s.Es.Add(new CableCore { Id = I(31), CableId = I(30), Index = 1, From = link });
        Rules(s.Run()).Should().NotContain("terminal.unwired");
    }

    [Fact]
    public void A_terminal_whose_strip_is_missing_is_only_a_missing_strip()
    {
        var s = new Scene();
        s.Es.Add(new Terminal { Id = I(11), StripId = I(404), Number = "1" });
        var r = s.Run();
        Rules(r).Should().Contain("terminal.missing-strip").And.NotContain("terminal.unwired");
    }

    [Fact]
    public void Terminal_wiring_rules_need_potentials()
    {
        var s = new Scene().Terminal(11, "3");
        var r = ProjectVerifier.Run(Vk.Ctx(s.Es, VerificationFixtures.Symbols(), potentials: false));
        r.Skipped.Select(x => x.RuleId).Should().Contain("terminal.unwired");
        Rules(r).Should().NotContain("terminal.unwired");
    }

    // ---------- cable.no-cores ----------

    [Fact]
    public void A_cable_without_cores_yields_no_cores_and_not_cores_missing()
    {
        var s = new Scene();
        s.Es.Add(new Cable { Id = I(30), Tag = "W1", CoreCount = 3, From = I(10), To = I(10) });
        s.Es.Add(new Cable { Id = I(31), Tag = "W2", CoreCount = 3, From = I(10), To = I(10) });
        s.Es.Add(new CableCore { Id = I(32), CableId = I(31), Index = 1, Color = "BK" });
        var r = s.Run();
        r.Findings.Where(f => f.RuleId is "cable.no-cores" or "cable.cores-missing").Select(f => (f.RuleId, Vk.N(f.Subject))).Should().BeEquivalentTo(new[] { ("cable.no-cores", 30), ("cable.cores-missing", 31) });
    }

    // ---------- device.no-article ----------

    [Fact]
    public void A_device_with_the_article_on_a_symbol_attribute_only_is_not_reported()
    {
        var es = new List<Entity>
        {
            new ProjectInfo { Id = I(1) }, new Folio { Id = I(2) },
            new SymbolInstance { Id = I(3), FolioId = I(2), SymbolKey = VerificationFixtures.Dev, Tag = "Q1", Attributes = ValueMap.Empty.With("article", "DEMO-CT-45") },
            new SymbolInstance { Id = I(4), FolioId = I(2), SymbolKey = VerificationFixtures.Dev, Tag = "Q2" },
        };
        var r = ProjectVerifier.Run(Vk.Ctx(es, VerificationFixtures.Symbols()));
        r.Findings.Where(f => f.RuleId == "device.no-article").Select(f => f.Detail).Should().Equal("Q2");
        r.Findings.Single(f => f.RuleId == "device.no-article").Subject.Should().Be(I(4), "pas de composant : le symbole de plus petit Id");
    }

    [Fact]
    public void A_component_with_a_blank_article_reference_is_reported_even_if_unknown_to_the_catalog()
    {
        var es = new List<Entity>
        {
            new ProjectInfo { Id = I(1) }, new Folio { Id = I(2) }, new Component { Id = I(3), Tag = "K9", ArticleRef = "  " },
            new Component { Id = I(5), Tag = "K8", ArticleRef = "INCONNU-1" },
            new SymbolInstance { Id = I(4), FolioId = I(2), SymbolKey = VerificationFixtures.Coil, ComponentId = I(3) },
            new SymbolInstance { Id = I(6), FolioId = I(2), SymbolKey = VerificationFixtures.Coil, ComponentId = I(5) },
        };
        var r = ProjectVerifier.Run(Vk.Ctx(es, VerificationFixtures.Symbols(), articles: LayoutKit.ArticleCatalog()));
        r.Findings.Single(f => f.RuleId == "device.no-article").Subject.Should().Be(I(3));
        r.Findings.Should().Contain(f => f.RuleId == "article.unknown-article", "l'existence de la référence est un autre contrôle");
    }

    // ---------- tag.duplicate-across-kinds ----------

    [Fact]
    public void Across_kinds_flags_each_object_once_with_the_other_families_as_related_and_keeps_within_family_duplicates_to_their_module()
    {
        var es = new List<Entity>
        {
            new ProjectInfo { Id = I(1) }, new Folio { Id = I(2) },
            new TerminalStrip { Id = I(10), Tag = "X1" }, new TerminalStrip { Id = I(11), Tag = " X1 " },      // doublon dans la famille borniers seulement
            new Cable { Id = I(12), Tag = "W1" }, new Cable { Id = I(13), Tag = "W1" },
            new Board { Id = I(14), Tag = "TD1" }, new PlcDevice { Id = I(15), Tag = "TD1" }, new Cable { Id = I(16), Tag = "td1" },
        };
        var r = ProjectVerifier.Run(Vk.Ctx(es, VerificationFixtures.Symbols()));
        var across = r.Findings.Where(f => f.RuleId == "tag.duplicate-across-kinds").ToList();
        across.Select(f => Vk.N(f.Subject)).Should().Equal(14, 15);
        across.Single(f => Vk.N(f.Subject) == 14).Related.Select(x => Vk.N(x)).Should().Equal(15);
        across.Should().OnlyContain(f => f.Detail == "TD1");
        r.Findings.Where(f => f.RuleId is "terminal.duplicate-strip-tag" or "cable.duplicate-cable-tag").Select(f => f.RuleId).Distinct().Should()
            .BeEquivalentTo("terminal.duplicate-strip-tag", "cable.duplicate-cable-tag");
    }

    [Fact]
    public void Tags_differing_by_case_are_not_the_same_tag()
    {
        var es = new List<Entity> { new ProjectInfo { Id = I(1) }, new Folio { Id = I(2) }, new Board { Id = I(14), Tag = "K1" }, new PlcDevice { Id = I(15), Tag = "k1" } };
        Rules(ProjectVerifier.Run(Vk.Ctx(es, VerificationFixtures.Symbols()))).Should().NotContain("tag.duplicate-across-kinds");
    }

    // ---------- check.invalid-setting ----------

    [Fact]
    public void Two_invalid_settings_give_two_findings_with_the_project_info_as_subject()
    {
        var es = new List<Entity>
        {
            new ProjectInfo { Id = I(1), Settings = ValueMap.Empty.With("check.rule.inconnue", "error").With("check.rule.potential.short-circuit", "rouge").With("autre", "x") },
            new Folio { Id = I(2) },
        };
        var r = ProjectVerifier.Run(Vk.Ctx(es, VerificationFixtures.Symbols()));
        r.Findings.Where(f => f.RuleId == "check.invalid-setting").Should().HaveCount(2).And.OnlyContain(f => f.Subject == I(1) && f.Severity == Severity.Warning);
    }
}
