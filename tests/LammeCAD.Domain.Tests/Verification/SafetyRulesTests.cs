using FluentAssertions;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Symbols;
using LammeCAD.Domain.Verification;
using Xunit;

namespace LammeCAD.Domain.Tests.Verification;

/// <summary>« Vérification et conformité » niveau 1 : règles <c>safety.*</c> sur de petits schémas (golden : constats attendus exacts).</summary>
public class SafetyRulesTests
{
    private static readonly EntityId Folio = EntityId.New();

    private static SymbolDefinition Def(string key, SymbolRole role, params (string Id, double X, double Y, PinType Type)[] pins) => new()
    {
        Key = key, Role = role,
        Primitives = ValueList.Of(new SymbolPrimitive { Kind = PrimitiveKind.Rect, Points = ValueList.Of(new Point2(-2, -2), new Point2(2, 2)) }),
        ConnectionPoints = pins.Select(p => new ConnectionPoint { Id = p.Id, Position = new Point2(p.X, p.Y), Type = p.Type }).ToValueList(),
    };

    private static readonly InMemorySymbolCatalog Catalog = new(new[]
    {
        Def("coil", SymbolRole.Coil, ("A1", 0, -5, PinType.Any), ("A2", 0, 5, PinType.Any)),
        Def("src", SymbolRole.Source, ("L1", 0, 5, PinType.Power)),
        Def("motor", SymbolRole.Motor, ("U", 0, -5, PinType.Power), ("PE", 5, 0, PinType.Earth)),
        Def("breaker", SymbolRole.Protection, ("1", 0, -5, PinType.Power), ("2", 0, 5, PinType.Power)),
        Def("earth", SymbolRole.Earth, ("PE", 0, 0, PinType.Earth)),
    });

    private static SymbolInstance S(string key, double x, double y, string tag = "", ValueMap? attrs = null) =>
        new() { Id = EntityId.New(), FolioId = Folio, SymbolKey = key, Position = new Point2(x, y), Tag = tag, Attributes = attrs ?? ValueMap.Empty };

    private static Wire W(string? type, string cls, params (double X, double Y)[] pts) =>
        new() { Id = EntityId.New(), FolioId = Folio, Points = pts.Select(p => new Point2(p.X, p.Y)).ToValueList(), WireType = type, Class = cls };

    private static IReadOnlyList<Finding> Safety(params FolioEntity[] es)
    {
        var all = new List<Entity> { new Folio { Id = Folio, Number = 1, Name = "F1" } };
        all.AddRange(es);
        var pot = new PotentialEngine(Catalog).Compute(es);
        var report = ProjectVerifier.Run(new VerificationContext(all, Catalog, null, pot), id => id.StartsWith("safety.", StringComparison.Ordinal));
        if (report.Findings.Count > 0) report.Disclaimers.Should().Contain(d => d.Contains("NF C 15-100") && d.Contains("IEC 60204-1"), "constat de sécurité : rappel obligatoire");
        return report.Findings;
    }

    [Fact]
    public void Shorted_coil_is_an_error_and_a_coil_with_one_free_terminal_has_no_return()
    {
        var k1 = S("coil", 0, 0, "K1");
        var shorted = Safety(k1, W(null, "", (0, -5), (10, -5), (10, 5), (0, 5)));
        shorted.Should().ContainSingle().Which.Should().Match<Finding>(f => f.RuleId == "safety.coil-shorted" && f.Severity == Severity.Error && f.Subject == k1.Id);

        var open = Safety(k1, W(null, "", (0, -5), (0, -20)));
        open.Should().ContainSingle().Which.Should().Match<Finding>(f => f.RuleId == "safety.coil-open" && f.Detail == "K1 : A2");

        Safety(k1, W(null, "", (0, -5), (0, -20)), W(null, "", (0, 5), (0, 20))).Should().BeEmpty("bobine correctement raccordée");
        Safety(k1).Should().BeEmpty("bobine pas encore câblée : rien à signaler ici (broche libre relevée par potential.unconnected-pin)");
    }

    [Fact]
    public void A_motor_wired_straight_to_the_source_is_unprotected_but_not_behind_a_breaker()
    {
        var src = S("src", 0, 0, "Q0");
        var m1 = S("motor", 0, 30, "M1");
        var pe = S("earth", 5, 50);
        var direct = Safety(src, m1, W("1,5 mm²", "power", (0, 5), (0, 25)), pe, W(null, "pe", (5, 30), (5, 50)));
        direct.Should().ContainSingle().Which.Should().Match<Finding>(f => f.RuleId == "safety.load-unprotected" && f.Subject == m1.Id && f.Related.Contains(src.Id));

        var q1 = S("breaker", 0, 15, "Q1");
        Safety(src, q1, m1, W(null, "power", (0, 5), (0, 10)), W(null, "power", (0, 20), (0, 25)), pe, W(null, "pe", (5, 30), (5, 50)))
            .Should().BeEmpty("le disjoncteur est entre la source et le moteur");
    }

    [Fact]
    public void Wire_section_below_the_breaker_rating_is_reported_with_its_table_source()
    {
        var q1 = S("breaker", 0, 0, "Q1", ValueMap.Empty.With("rating", "20A"));
        var thin = W("1,5 mm²", "", (0, 5), (0, 30));
        var ok = W("2,5 mm²", "", (0, -5), (0, -30));
        var f = Safety(q1, thin, ok).Should().ContainSingle().Subject;
        f.RuleId.Should().Be("safety.section-below-protection");
        f.Subject.Should().Be(thin.Id);
        f.Related.Should().Equal(q1.Id);
        f.Detail.Should().Be("Q1 : 20 A, fil 1.5 mm² < 2.5 mm² (" + "Correspondance usuelle calibre / section, cuivre PVC (pratique NF C 15-100, simplifiée)" + ")");
        Safety(S("breaker", 0, 0, "Q2"), W("0,75 mm²", "", (0, 5), (0, 30))).Should().BeEmpty("sans calibre, rien n'est supposé");
    }

    [Fact]
    public void Earth_terminal_without_pe_and_pe_class_mismatches()
    {
        var m1 = S("motor", 0, 0, "M1");
        Safety(m1, W(null, "", (0, -5), (0, -20))).Should().ContainSingle(f => f.RuleId == "safety.earth-pin-unconnected" && f.Severity == Severity.Error);

        var pe = S("earth", 5, 20);
        var blackPe = W(null, "power", (5, 0), (5, 20));
        var found = Safety(m1, W(null, "", (0, -5), (0, -20)), pe, blackPe);
        found.Should().ContainSingle().Which.Should().Match<Finding>(f => f.RuleId == "safety.pe-class-mismatch" && f.Subject == blackPe.Id && f.Severity == Severity.Warning);
    }

    [Theory]
    [InlineData(10, 1.0)]
    [InlineData(16, 1.5)]
    [InlineData(20, 2.5)]
    [InlineData(32, 6.0)]
    [InlineData(1000, 120.0)]
    public void Section_table_rows(double rating, double section) => SafetyRules.MinSection(rating).Should().Be(section);

    [Theory]
    [InlineData("16", 16.0)]
    [InlineData("16A", 16.0)]
    [InlineData(" 2,5 A ", 2.5)]
    [InlineData("abc", null)]
    [InlineData("0", null)]
    public void Rating_text(string text, double? expected) => SafetyRules.ParseRating(text).Should().Be(expected);

    [Fact]
    public void A_load_on_a_potential_named_like_a_source_is_unprotected_unless_a_protection_feeds_it()
    {
        Wire Named(string number, params (double X, double Y)[] pts) => W(null, "power", pts) with { Number = number, NumberLocked = true };
        var m1 = S("motor", 0, 30, "M1");
        var pe = new FolioEntity[] { S("earth", 5, 50), W(null, "pe", (5, 30), (5, 50)) };

        var direct = Safety([m1, Named("L1", (0, 0), (0, 25)), .. pe]);
        direct.Should().ContainSingle().Which.Should().Match<Finding>(f => f.RuleId == "safety.load-unprotected" && f.Detail == "M1 ← L1");

        Safety([m1, Named("N", (0, 0), (0, 25)), .. pe]).Should().BeEmpty("retour, pas une source");
        // Q1 entre l'arrivée et un départ lui aussi nommé L1
        Safety([S("breaker", 0, 15, "Q1"), m1, Named("L1", (0, 0), (0, 10)), Named("L1", (0, 20), (0, 25)), .. pe]).Should().BeEmpty("départ alimenté par une protection");
    }
}
