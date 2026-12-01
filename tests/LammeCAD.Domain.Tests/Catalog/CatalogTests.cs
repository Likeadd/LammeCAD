using FluentAssertions;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Symbols;
using Xunit;
using static LammeCAD.Domain.Tests.Reports.P6Kit;

namespace LammeCAD.Domain.Tests.Articles;

internal sealed class FixedClock(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;
    public override DateTimeOffset GetUtcNow() => Now;
}

public class CatalogTests
{
    [Theory]
    [InlineData("  ct-09 ", "CT-09")]
    [InlineData("Contacteur  électrique", "CONTACTEUR ELECTRIQUE")]
    [InlineData("Éàç", "EAC")]
    [InlineData(null, "")]
    public void Fold_ignores_case_accents_and_extra_spaces(string? input, string expected) => CatalogText.Fold(input).Should().Be(expected);

    [Fact]
    public void Find_is_case_and_accent_insensitive()
    {
        var cat = new InMemoryArticleCatalog(new[] { new Article { Reference = "Réf-1" } });
        cat.Find("ref-1").Should().NotBeNull();
        cat.Find(" REF-1 ").Should().NotBeNull();
        cat.Find(null).Should().BeNull();
        FluentActions.Invoking(() => new InMemoryArticleCatalog(new[] { new Article { Reference = "a" }, new Article { Reference = "A" } }))
            .Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Search_ranks_exact_then_prefix_then_text_and_filters_by_family_and_manufacturer()
    {
        var cat = Cat();
        cat.Upsert(new Article { Reference = "CT", Designation = "x" });
        // exacte, préfixe, puis texte (« DISJONCTEUR » contient « CT »)
        cat.Search(new ArticleQuery("ct")).Select(a => a.Reference).Should().Equal("CT", "CT-09", "MPCB-10", "MPCB-10N");
        cat.Search(new ArticleQuery("disjoncteur moteur")).Select(a => a.Reference).Should().Equal("MPCB-10", "MPCB-10N");
        cat.Search(new ArticleQuery("DISJONCTEUR", IncludeObsolete: false)).Select(a => a.Reference).Should().Equal("MPCB-10N");
        cat.Search(new ArticleQuery(Family: "câbles")).Select(a => a.Reference).Should().Equal("CAB-3G2.5");
        cat.Search(new ArticleQuery(Manufacturer: "FABRICANT B")).Select(a => a.Reference).Should().Equal("TB-2.5");
        cat.Search(new ArticleQuery("distributeur 2")).Select(a => a.Reference).Should().Equal("TB-2.5");
        cat.Search(new ArticleQuery(Limit: 0)).Should().HaveCount(1);
    }

    [Fact]
    public void Upsert_sets_the_update_date_only_when_content_changes()
    {
        var clock = new FixedClock(Day);
        var cat = new InMemoryArticleCatalog(clock: clock);
        var a = cat.Upsert(new Article { Reference = "A1", Price = 1m });
        a.Updated.Should().Be(Day);
        clock.Now = Day.AddDays(1);
        cat.Upsert(a with { Updated = null }).Updated.Should().Be(Day, "contenu identique");
        cat.Upsert(a with { Price = 2m }).Updated.Should().Be(Day.AddDays(1));
        cat.Remove("a1").Should().BeTrue();
        cat.Count.Should().Be(0);
    }

    [Theory]
    [InlineData("reference")]
    [InlineData("price")]
    [InlineData("url")]
    [InlineData("urlfile")]
    [InlineData("weight")]
    [InlineData("dims")]
    [InlineData("channel")]
    [InlineData("selfAccessory")]
    [InlineData("selfReplacement")]
    [InlineData("charCase")]
    [InlineData("control")]
    public void Validator_rejects_invalid_articles(string what)
    {
        var ok = new Article { Reference = "A" };
        var bad = what switch
        {
            "reference" => ok with { Reference = " " },
            "price" => ok with { Price = -1m },
            "url" => ok with { DatasheetUrl = "javascript:alert(1)" },
            "urlfile" => ok with { DatasheetUrl = "file:///C:/Windows/System32/calc.exe" },
            "weight" => ok with { Weight = double.NaN },
            "dims" => ok with { Size = new Dimensions(10, double.PositiveInfinity, 1) },
            "channel" => ok with { Channels = ValueList.Of(new ArticleChannel("c")) },
            "selfAccessory" => ok with { Accessories = ValueList.Of(new ArticleAccessory("a")) },
            "selfReplacement" => ok with { Replacement = "a" },
            "charCase" => ok with { Characteristics = ValueMap.Empty.With("U", "1").With("u", "2") },
            _ => ok with { Designation = "a\u0007b" },
        };
        ArticleValidator.Error(ok).Should().BeNull();
        ArticleValidator.Error(bad).Should().NotBeNull();
        FluentActions.Invoking(() => new InMemoryArticleCatalog().Upsert(bad)).Should().Throw<ArgumentException>();
    }

    [Theory]
    [InlineData("CT-09", "CT-09", 1)]
    [InlineData(" 2*CT-09 ", "CT-09", 2)]
    [InlineData("0.5 * CAB", "CAB", 0.5)]
    public void Reference_text_parses_quantity_prefix(string text, string reference, decimal quantity)
    {
        var (entries, errors) = ArticleRefText.Parse(text);
        errors.Should().BeEmpty();
        entries.Should().Equal(new ArticleRefEntry(reference, quantity));
    }

    [Theory]
    [InlineData("x*CT")]
    [InlineData("0*CT")]
    [InlineData("-1*CT")]
    [InlineData("2*")]
    [InlineData("2000000*CT")]
    public void Reference_text_rejects_malformed_entries(string text) => ArticleRefText.Parse(text).Errors.Should().ContainSingle();

    [Fact]
    public void Reference_text_round_trips_through_format()
    {
        var (entries, _) = ArticleRefText.Parse("2*A; B ;; 0.25*C");
        ArticleRefText.Format(entries).Should().Be("2*A; B; 0.25*C");
        ArticleRefText.Parse(ArticleRefText.Format(entries)).Entries.Should().Equal(entries);
    }

    [Fact]
    public void Detector_reports_unknown_obsolete_and_malformed_references()
    {
        var (es, by) = Golden();
        var c = new Component { Id = EntityId.New(), Tag = "Z", ArticleRef = "x*CT-09" };
        es.Add(c);
        var cat = Cat();
        cat.Upsert(cat.Find("CT-09")! with { Accessories = ValueList.Of(new ArticleAccessory("SUP-1"), new ArticleAccessory("ABSENT")) });
        var issues = ObsoleteArticleDetector.Detect(es, cat);
        issues.Should().Contain(new ArticleIssue(ArticleIssueKind.UnknownArticle, by["M1"].Id, "REF-INCONNUE"));
        issues.Should().Contain(new ArticleIssue(ArticleIssueKind.ObsoleteArticle, by["Q1"].Id, "MPCB-10 → MPCB-10N"));
        issues.Should().Contain(i => i.Kind == ArticleIssueKind.InvalidArticleRef && i.Subject == c.Id);
        issues.Count(i => i.Kind == ArticleIssueKind.UnknownAccessory).Should().Be(3);
        issues.Select(i => i.Kind).Should().BeInAscendingOrder();
        ObsoleteArticleDetector.Detect(Shuffle(es, new Random(1)), cat).Should().Equal(issues);
    }

    [Fact]
    public void Update_plan_replaces_obsolete_articles_canonicalizes_and_is_idempotent()
    {
        var (es, by) = Golden();
        var cat = Cat();
        var plan = ArticleUpdatePlanner.Plan(es, cat);
        plan.Changes.Should().Contain(new ArticleRefChange(by["Q1"].Id, "MPCB-10", "MPCB-10N"));
        plan.Changes.Should().Contain(new ArticleRefChange(by["K2"].Id, "ct-09", "CT-09"));
        plan.Changes.Should().Contain(new ArticleRefChange(by["K3"].Id, " CT-09 ", "CT-09"));
        plan.Changes.Should().NotContain(c => c.Entity == by["M1"].Id, "référence inconnue sans remplacement : texte déjà canonique");
        var applied = plan.ApplyTo(es).ToList();
        ((Component)applied.Single(e => e.Id == by["Q1"].Id)).ArticleRef.Should().Be("MPCB-10N");
        ArticleUpdatePlanner.Plan(applied, cat).IsEmpty.Should().BeTrue();

        var noCanon = ArticleUpdatePlanner.Plan(es, cat, canonicalize: false);
        noCanon.Changes.Should().ContainSingle().Which.Entity.Should().Be(by["Q1"].Id);
    }

    [Fact]
    public void Update_plan_follows_replacement_chains_and_reports_cycles_and_unknown_targets()
    {
        var cat = new InMemoryArticleCatalog(new[]
        {
            new Article { Reference = "A", Obsolete = true, Replacement = "B" },
            new Article { Reference = "B", Obsolete = true, Replacement = "C" },
            new Article { Reference = "C" },
            new Article { Reference = "X", Obsolete = true, Replacement = "Y" },
            new Article { Reference = "Y", Obsolete = true, Replacement = "X" },
            new Article { Reference = "O", Obsolete = true },
            new Article { Reference = "P", Obsolete = true, Replacement = "NOPE" },
        });
        Component C(string r) => new() { Id = EntityId.New(), ArticleRef = r };
        var a = C("2*A; O"); var x = C("X"); var p = C("P"); var m = C("C");
        var plan = ArticleUpdatePlanner.Plan(new Entity[] { a, x, p, m }, cat, new Dictionary<string, string> { ["c"] = "ZZZ" });
        plan.Changes.Should().Equal(new[] { new ArticleRefChange(a.Id, "2*A; O", "2*C; O") }.OrderBy(c => c.Entity.Value));
        plan.Issues.Select(i => (i.Kind, i.Subject)).Should().BeEquivalentTo(new[]
        {
            (ArticleIssueKind.ReplacementCycle, x.Id), (ArticleIssueKind.ReplacementMissing, a.Id),
            (ArticleIssueKind.ReplacementUnknown, a.Id), // la chaîne A → B → C atteint C, dont le remplacement explicite ZZZ est inconnu
            (ArticleIssueKind.ReplacementUnknown, p.Id), (ArticleIssueKind.ReplacementUnknown, m.Id),
        });
        // cible explicite obsolète : sa chaîne est suivie (revue P6, M5) ; ici C → B → C boucle, l'entrée reste inchangée
        var explicitPlan = ArticleUpdatePlanner.Plan(new Entity[] { m }, cat, new Dictionary<string, string> { ["C"] = "b" });
        explicitPlan.Changes.Should().BeEmpty();
        explicitPlan.Issues.Should().ContainSingle().Which.Kind.Should().Be(ArticleIssueKind.ReplacementCycle);
    }

    [Fact]
    public void Project_article_references_are_read_and_written_on_every_holder()
    {
        var f = F(1);
        var entities = new Entity[]
        {
            new Component { Id = EntityId.New() }, new Terminal { Id = EntityId.New(), StripId = EntityId.New() }, new Cable { Id = EntityId.New() },
            S(f, Dev, 0, 0), new TerminalStrip { Id = EntityId.New() }, new PlcDevice { Id = EntityId.New() },
        };
        foreach (var e in entities)
        {
            ProjectArticleRefs.CanHold(e).Should().BeTrue();
            var w = ProjectArticleRefs.Write(e, "A")!;
            ProjectArticleRefs.Read(w).Should().Be("A");
            (ProjectArticleRefs.Read(ProjectArticleRefs.Write(w, " ")!) ?? "").Trim().Should().BeEmpty();
        }
        ProjectArticleRefs.Write(f, "A").Should().BeNull();
    }

    [Fact]
    public void Channel_linker_binds_symbols_to_article_channels_and_reports_overflow()
    {
        var f = F(1);
        var k = new Component { Id = EntityId.New(), Tag = "K1", ArticleRef = "CT-09" };
        var coil = S(f, Coil, 10, 10, component: k.Id);
        var pow = S(f, Pow, 50, 10, component: k.Id);
        var no1 = S(f, No, 90, 10, component: k.Id);
        var no2 = S(f, No, 130, 10, component: k.Id);
        var r = ChannelLinker.Link(new Entity[] { f, k, coil, pow, no1, no2 }, Lib, Cat());
        r.Links.Should().BeEquivalentTo(new[]
        {
            new ChannelLink(coil.Id, "CT-09", "coil"), new ChannelLink(pow.Id, "CT-09", "main"), new ChannelLink(no1.Id, "CT-09", "aux"),
        });
        r.Issues.Should().ContainSingle().Which.Should().Be(new ArticleIssue(ArticleIssueKind.SymbolWithoutChannel, no2.Id, "K1 : k.no"));
        r.Free.Should().BeEmpty();

        var two = ChannelLinker.Link(new Entity[] { f, k with { ArticleRef = "2*CT-09" }, coil, no1 }, Lib, Cat());
        two.Issues.Should().BeEmpty();
        two.Free.Select(s => (s.Channel, s.Count)).Should().Equal(("coil", 1L), ("main", 2L), ("aux", 1L));
    }
}
