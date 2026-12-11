using FluentAssertions;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Cables;
using LammeCAD.Domain.CrossRef;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Layout;
using LammeCAD.Domain.Plc;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Power;
using LammeCAD.Domain.Symbols;
using LammeCAD.Domain.Tagging;
using LammeCAD.Domain.Terminals;
using LammeCAD.Domain.Verification;
using LammeCAD.TestSupport;
using Xunit;

namespace LammeCAD.Domain.Tests.Verification;

public class AdapterTests
{
    private static readonly (string Module, Type Enum)[] Enums =
    {
        ("potential", typeof(IssueKind)), ("tag", typeof(TagIssueKind)), ("terminal", typeof(TerminalIssueKind)), ("cable", typeof(CableIssueKind)),
        ("plc", typeof(PlcIssueKind)), ("article", typeof(ArticleIssueKind)), ("power", typeof(PowerIssueKind)), ("layout", typeof(LayoutIssueKind)),
    };

    [Fact]
    public void Every_enum_value_has_an_identifier_a_severity_and_a_french_title()
    {
        // exhaustivité par construction : ajouter une valeur à un enum d'anomalie sans la placer dans la table fait échouer ce test
        var rules = ProjectVerifier.BuiltInRules.ToDictionary(r => r.Id);
        foreach (var (module, type) in Enums)
            foreach (var name in Enum.GetNames(type))
            {
                var id = BuiltInAdapters.RuleId(module, name);
                RuleDescriptor.IsValidId(id).Should().BeTrue(id);
                if (BuiltInAdapters.IsHidden(module, name)) { rules.Should().NotContainKey(id); continue; }
                BuiltInAdapters.TitleOf(id).Should().NotBe(id, $"titre français de {id}");
                rules.Should().ContainKey(id);
                rules[id].DefaultSeverity.Should().Be(BuiltInAdapters.DefaultSeverity(module, name), id);
                rules[id].Origin.Should().Be(RuleOrigin.BuiltIn);
                rules[id].Module.Should().Be(module);
            }
    }

    [Fact]
    public void Wire_number_duplicates_of_the_tag_module_are_not_exposed()
    {
        ProjectVerifier.BuiltInRules.Select(r => r.Id).Should().NotContain(new[] { "tag.wire-number-conflict", "tag.wire-number-duplicate" })
            .And.Contain(new[] { "potential.wire-number-conflict", "potential.wire-number-duplicate" });
    }

    [Fact]
    public void Rule_identifiers_are_unique_and_sorted()
    {
        var ids = ProjectVerifier.BuiltInRules.Select(r => r.Id).ToList();
        ids.Should().OnlyHaveUniqueItems().And.BeInAscendingOrder(StringComparer.Ordinal);
        ProjectVerifier.BuiltInRules.Select(r => r.Title).Should().OnlyContain(t => t.Length > 0);
    }

    [Theory]
    [InlineData("potential", "ShortCircuit", Severity.Error)]
    [InlineData("potential", "UnconnectedPin", Severity.Warning)]
    [InlineData("tag", "DuplicateTag", Severity.Error)]
    [InlineData("tag", "OrphanContact", Severity.Warning)]
    [InlineData("terminal", "Unnumbered", Severity.Info)]
    [InlineData("terminal", "DuplicateNumber", Severity.Error)]
    [InlineData("cable", "CoresMissing", Severity.Info)]
    [InlineData("cable", "SectionMismatch", Severity.Warning)]
    [InlineData("plc", "Unassigned", Severity.Info)]
    [InlineData("plc", "DuplicateAddress", Severity.Error)]
    [InlineData("article", "UnknownArticle", Severity.Error)]
    [InlineData("article", "ObsoleteArticle", Severity.Warning)]
    [InlineData("power", "ProvisionalCurrent", Severity.Info)]
    [InlineData("power", "CircuitOverload", Severity.Warning)]
    [InlineData("layout", "MissingTarget", Severity.Error)]
    [InlineData("layout", "Unplaced", Severity.Info)]
    [InlineData("device", "NoArticle", Severity.Info)]
    [InlineData("terminal", "Unwired", Severity.Warning)]
    public void Default_severities_follow_the_documented_table(string module, string kind, Severity expected) =>
        BuiltInAdapters.DefaultSeverity(module, kind).Should().Be(expected);

    [Theory]
    [InlineData("ShortCircuit", "short-circuit")]
    [InlineData("WireNumberConflict", "wire-number-conflict")]
    [InlineData("Unwired", "unwired")]
    public void Identifiers_are_kebab_case(string kind, string kebab) => BuiltInAdapters.Kebab(kind).Should().Be(kebab);

    // ---------- invariant 1 : réutilisation (l'image du contrôleur d'origine par la table) ----------

    private static HashSet<string> Image(IEnumerable<(string Module, string Kind, EntityId Subject, string Detail)> issues) =>
        issues.Select(i => $"{BuiltInAdapters.RuleId(i.Module, i.Kind)}|{i.Subject}|{i.Detail}").ToHashSet();

    private static HashSet<string> Actual(VerificationReport r, string module, params string[] except) =>
        r.Findings.Where(f => f.Module == module && !except.Contains(f.RuleId)).Select(f => $"{f.RuleId}|{f.Subject}|{f.Detail}").ToHashSet();

    /// <summary>Pour chaque module : ensemble (règle, sujet, détail) du vérificateur = image des anomalies du contrôleur d'origine, aux suppressions documentées près.</summary>
    internal static void AssertReusesControllers(List<Entity> es, ISymbolCatalog syms, IArticleCatalog arts)
    {
        var pot = Vk.Potentials(es, syms);
        var report = ProjectVerifier.Run(new VerificationContext(es, syms, arts, pot));

        Actual(report, "potential").Should().BeEquivalentTo(Image(pot.Issues.Select(i => ("potential", i.Kind.ToString(), i.Subject.Entity, i.Detail))));

        var xr = CrossReferenceEngine.Build(es, syms, pot);
        Actual(report, "tag", "tag.duplicate-across-kinds").Should().BeEquivalentTo(Image(xr.Issues
            .Where(i => i.Kind is not (TagIssueKind.WireNumberConflict or TagIssueKind.WireNumberDuplicate))
            .Select(i => ("tag", i.Kind.ToString(), i.Subject, i.Detail))));

        Actual(report, "terminal", "terminal.unwired", "terminal.reserved-terminal-wired").Should()
            .BeEquivalentTo(Image(TerminalNumbering.Check(es).Select(i => ("terminal", i.Kind.ToString(), i.Subject, i.Detail))));

        var withCores = es.OfType<CableCore>().Select(k => k.CableId).ToHashSet();
        Actual(report, "cable", "cable.no-cores", "cable.missing-length").Should().BeEquivalentTo(Image(CableCheck.Run(es, pot)
            .Where(i => !(i.Kind == CableIssueKind.CoresMissing && !withCores.Contains(i.Subject))) // remplacé par cable.no-cores
            .Select(i => ("cable", i.Kind.ToString(), i.Subject, i.Detail))));

        Actual(report, "plc", "plc.no-comment").Should().BeEquivalentTo(Image(PlcAddressing.Check(es, syms).Select(i => ("plc", i.Kind.ToString(), i.Subject, i.Detail))));

        var articleIssues = ObsoleteArticleDetector.Detect(es, arts).Concat(ChannelLinker.Link(es, syms, arts).Issues);
        Actual(report, "article").Should().BeEquivalentTo(Image(articleIssues.Select(i => ("article", i.Kind.ToString(), i.Subject, i.Detail))));

        Actual(report, "power").Should().BeEquivalentTo(Image(PowerBalance.Compute(es).Issues.Select(i => ("power", i.Kind.ToString(), i.Subject, i.Detail))));

        Actual(report, "layout").Should().BeEquivalentTo(Image(LayoutChecker.Check(LayoutContext.Create(es, syms, arts)).Issues.Select(i => ("layout", i.Kind.ToString(), i.Subject, i.Detail))));
    }

    /// <summary>G1 enrichi : doublons de bornes, âmes, automates, tableaux (modules P5, P7).</summary>
    internal static List<Entity> Rich()
    {
        var es = VerificationFixtures.G1();
        EntityId I(int n) => VerificationFixtures.Id(n);
        es.Add(new Terminal { Id = I(24), StripId = I(11), Number = "3" });
        es.Add(new Terminal { Id = I(25), StripId = I(11), Number = "" });
        es.Add(new Cable { Id = I(26), Tag = "W2", CoreCount = 2, From = I(11), To = I(3) });
        es.Add(new CableCore { Id = I(27), CableId = I(26), Index = 1, Color = "BK" });
        es.Add(new CableCore { Id = I(28), CableId = I(26), Index = 1, Color = "BU" });
        es.Add(new CableCore { Id = I(29), CableId = I(26), Index = 5, Color = "ZZ" });
        es.Add(new PlcDevice { Id = I(22), Tag = "A1" });
        es.Add(new PlcDevice { Id = I(23), Tag = "A1" });
        es.Add(new IoModule { Id = I(30), PlcId = I(98), Tag = "M1", TemplateKey = "t", Designation = "d" });
        es.Add(new Board { Id = I(20), Tag = "TD1" });
        es.Add(new Board { Id = I(21), Tag = "TD1" });
        return es;
    }

    [Fact]
    public void Verifier_reuses_the_existing_controllers_on_G1()
    {
        var es = VerificationFixtures.G1();
        AssertReusesControllers(es, VerificationFixtures.Symbols(), LayoutKit.ArticleCatalog());
    }

    [Fact]
    public void Verifier_reuses_the_existing_controllers_on_a_richer_project()
    {
        var es = Rich();
        var report = ProjectVerifier.Run(Vk.Ctx(es, VerificationFixtures.Symbols(), articles: LayoutKit.ArticleCatalog()));
        report.Findings.Select(f => f.RuleId).Should().Contain(new[]
        {
            "terminal.duplicate-number", "terminal.unnumbered", "cable.core-index-duplicate", "cable.core-index-out-of-range", "plc.duplicate-plc-tag",
            "plc.missing-plc", "power.duplicate-board-tag",
        });
        AssertReusesControllers(es, VerificationFixtures.Symbols(), LayoutKit.ArticleCatalog());
    }

    [Fact]
    public void Verifier_reuses_the_existing_controllers_on_the_layout_acceptance_project()
    {
        var (es, _, _, _) = LayoutKit.G2();
        var report = ProjectVerifier.Run(Vk.Ctx(es, LayoutKit.SymbolCatalog(), articles: LayoutKit.ArticleCatalog()));
        report.Findings.Select(f => f.RuleId).Should().Contain(new[] { "layout.outside-face", "layout.overlap", "layout.gap-violation", "layout.depth-exceeded", "layout.not-on-rail" });
        AssertReusesControllers(es, LayoutKit.SymbolCatalog(), LayoutKit.ArticleCatalog());
    }

    [Fact]
    public void A_wire_number_conflict_yields_a_single_finding_under_the_potential_module()
    {
        var syms = VerificationFixtures.Symbols();
        var folio = new Folio { Id = VerificationFixtures.Id(2) };
        var es = new List<Entity>
        {
            new ProjectInfo { Id = VerificationFixtures.Id(1) }, folio,
            new Wire { Id = VerificationFixtures.Id(3), FolioId = folio.Id, Points = ValueList.Of(new Point2(0, 0), new Point2(10, 0)), Number = "1", NumberLocked = true },
            new Wire { Id = VerificationFixtures.Id(4), FolioId = folio.Id, Points = ValueList.Of(new Point2(10, 0), new Point2(20, 0)), Number = "2", NumberLocked = true },
        };
        var report = ProjectVerifier.Run(Vk.Ctx(es, syms));
        report.Findings.Where(f => f.RuleId.Contains("wire-number")).Select(f => f.RuleId).Should().Equal("potential.wire-number-conflict");
        report.Findings.Should().NotContain(f => f.RuleId.StartsWith("tag.wire-number"));
    }
}
