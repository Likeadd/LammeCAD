using System.Diagnostics;
using System.Text.Json;
using FluentAssertions;
using FsCheck;
using FsCheck.Xunit;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Reports;
using LammeCAD.Domain.Symbols;
using Xunit;
using static LammeCAD.Domain.Tests.Reports.P6Kit;
using Random = System.Random;

namespace LammeCAD.Domain.Tests.Articles;

/// <summary>Non-régression de la revue P6 (docs/reviews/review-p6-reports-catalog.md) : catalogue, références, plans, canaux.</summary>
public class CatalogReviewTests
{
    private static ValueMap Art(string text) => ValueMap.Empty.With("article", text);

    // ---- M1 : dédoublonnage par clé pliée ----

    [Theory]
    [InlineData("CT-09", "ct-09")]
    [InlineData("CT-09", "CT-09;")]
    [InlineData("CT-09", "1*CT-09")]
    [InlineData("CT-09", " CT-09 ")]
    [InlineData("CT-09", "ct​-09")]
    public void M1_same_article_written_differently_on_two_members_counts_once(string a, string b)
    {
        var f = F(1);
        var es = new List<Entity> { f, S(f, Coil, 10, 10, "K5", attrs: Art(a)), S(f, No, 50, 10, "K5", attrs: Art(b)) };
        BomBuilder.Build(es, Lib, Cat()).Lines.Select(l => (l.Key, l.Quantity)).Should().Equal(("CT-09", 1m), ("SUP-1", 1m));
        ChannelLinker.Link(es, Lib, Cat()).Issues.Should().NotContain(i => i.Kind == ArticleIssueKind.ArticleConflict);
    }

    [Fact]
    public void M1_different_quantities_on_members_keep_the_largest_and_signal_a_conflict()
    {
        var f = F(1);
        var es = new List<Entity> { f, S(f, Coil, 10, 10, "K5", attrs: Art("CT-09")), S(f, No, 50, 10, "K5", attrs: Art("2*ct-09")) };
        BomBuilder.Build(es, Lib, Cat()).Lines.Single(l => l.Key == "CT-09").Quantity.Should().Be(2);
        ChannelLinker.Link(es, Lib, Cat()).Issues.Should().ContainSingle(i => i.Kind == ArticleIssueKind.ArticleConflict)
            .Which.Subject.Should().Be(es.OfType<SymbolInstance>().Select(s => s.Id).MinBy(i => i.Value), "Id de l'équipement sans composant");
    }

    // ---- M4 : Format inverse Parse ; quantités mal formées rejetées, jamais réinterprétées ----

    [Theory]
    [InlineData("1*3*A")]
    [InlineData("0*A")]
    [InlineData("-2*A")]
    [InlineData("1000001*A")]
    [InlineData("1e3*A")]
    [InlineData("́")]
    public void M4_malformed_entries_are_rejected(string text) => ArticleRefText.Parse(text).Errors.Should().ContainSingle(text);

    [Fact]
    public void M4_lone_surrogate_reference_is_rejected() => ArticleRefText.Parse("A\uD800").Errors.Should().ContainSingle();

    [Fact]
    public void M4_overlong_reference_text_is_rejected_as_a_whole()
    {
        var (entries, errors) = ArticleRefText.Parse(string.Join("; ", Enumerable.Repeat("A", 1001)));
        entries.Should().BeEmpty();
        errors.Should().ContainSingle();
    }

    [Theory]
    [InlineData("3*X;Y")]
    [InlineData("X*Y")]
    [InlineData("́")]
    public void M4_catalog_references_cannot_contain_reference_syntax(string reference)
    {
        ArticleValidator.Error(new Article { Reference = reference }).Should().NotBeNull();
        ArticleValidator.Error(new Article { Reference = "A", Replacement = reference }).Should().NotBeNull();
        ArticleValidator.Error(new Article { Reference = "A", Accessories = ValueList.Of(new ArticleAccessory(reference)) }).Should().NotBeNull();
    }

    [Theory]
    [InlineData("0.0000001*a", "0.0000001*A")]
    [InlineData("1.23456789*a", "1.23456789*A")]
    public void M4_canonicalization_keeps_every_decimal(string text, string expected)
    {
        var cat = new InMemoryArticleCatalog(new[] { new Article { Reference = "A" } });
        var c = new Component { Id = EntityId.New(), ArticleRef = text };
        var plan = ArticleUpdatePlanner.Plan(new Entity[] { c }, cat);
        plan.Changes.Should().Equal(new ArticleRefChange(c.Id, text, expected));
        var applied = plan.ApplyTo(new Entity[] { c });
        ArticleUpdatePlanner.Plan(applied, cat).IsEmpty.Should().BeTrue();
        ArticleRefText.Parse(expected).Entries.Single().Quantity.Should().Be(ArticleRefText.Parse(text).Entries.Single().Quantity);
    }

    [Fact]
    public void M4_format_refuses_unrepresentable_entries()
    {
        FluentActions.Invoking(() => ArticleRefText.Format(new[] { new ArticleRefEntry("3*A", 1) })).Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => ArticleRefText.Format(new[] { new ArticleRefEntry("X;Y", 1) })).Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => ArticleRefText.Format(new[] { new ArticleRefEntry(" A", 1) })).Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => ArticleRefText.Format(new[] { new ArticleRefEntry("A", 0) })).Should().Throw<ArgumentException>();
    }

    [Property(MaxTest = 300)]
    public Property M4_parse_inverts_format_for_arbitrary_decimal_quantities(DoNotSize<int> graine)
    {
        var r = new Random(graine.Item);
        string[] refs = { "A", "CT-09", "Réf é", "x y z", "10", "B.2", "Ω-1" };
        var entries = Enumerable.Range(0, r.Next(1, 6)).Select(_ =>
        {
            decimal q = r.Next(3) switch
            {
                0 => new decimal(r.Next(1, int.MaxValue), r.Next(0, 3), 0, false, (byte)r.Next(0, 29)),
                1 => Math.Round((decimal)r.NextDouble() * ArticleRefText.MaxQuantity, r.Next(0, 23)),
                _ => r.Next(1, 1_000_001),
            };
            if (q <= 0 || q > ArticleRefText.MaxQuantity) q = 1;
            return new ArticleRefEntry(refs[r.Next(refs.Length)], q);
        }).ToList();
        var back = ArticleRefText.Parse(ArticleRefText.Format(entries));
        return (back.Errors.Count == 0 && back.Entries.Select(e => (e.Reference, e.Quantity)).SequenceEqual(entries.Select(e => (e.Reference, e.Quantity))))
            .Label($"graine {graine.Item} : {ArticleRefText.Format(entries)}");
    }

    [Fact]
    public void M4_fractional_quantity_of_a_piece_article_is_signaled_not_rounded()
    {
        var c = new Component { Id = EntityId.New(), ArticleRef = "0.5*CT-09" };
        var cable = new Cable { Id = EntityId.New(), Reference = "0.5*CAB-3G2.5", Length = 2 };
        ObsoleteArticleDetector.Detect(new Entity[] { c, cable }, Cat()).Where(i => i.Kind == ArticleIssueKind.QuantityOutOfRange)
            .Select(i => i.Subject).Should().Equal(c.Id);
        BomBuilder.Build(new Entity[] { c }, Lib, Cat()).Lines.Single(l => l.Key == "CT-09").Quantity.Should().Be(0.5m);
    }

    // ---- M5 : planificateur idempotent avec remplacements explicites ----

    private static InMemoryArticleCatalog Chain() => new(new[]
    {
        new Article { Reference = "A" }, new Article { Reference = "B", Obsolete = true, Replacement = "C" }, new Article { Reference = "C" },
    });

    [Fact]
    public void M5_explicit_target_follows_its_obsolescence_chain_and_replanning_is_empty()
    {
        var c = new Component { Id = EntityId.New(), ArticleRef = "A" };
        var map = new Dictionary<string, string> { ["a"] = "B" };
        var plan = ArticleUpdatePlanner.Plan(new Entity[] { c }, Chain(), map);
        plan.Changes.Should().Equal(new ArticleRefChange(c.Id, "A", "C"));
        ArticleUpdatePlanner.Plan(plan.ApplyTo(new Entity[] { c }), Chain(), map).IsEmpty.Should().BeTrue();
    }

    [Fact]
    public void M5_cyclic_explicit_replacements_do_not_oscillate()
    {
        var c = new Component { Id = EntityId.New(), ArticleRef = "A" };
        var map = new Dictionary<string, string> { ["A"] = "C", ["C"] = "A" };
        var plan = ArticleUpdatePlanner.Plan(new Entity[] { c }, Chain(), map);
        plan.IsEmpty.Should().BeTrue();
        plan.Issues.Should().ContainSingle().Which.Kind.Should().Be(ArticleIssueKind.ReplacementCycle);
    }

    [Property(MaxTest = 100)]
    public Property M5_replanning_with_the_same_replacements_is_empty(DoNotSize<int> graine)
    {
        var r = new Random(graine.Item);
        string[] keys = { "A", "B", "C", "D", "E" };
        var cat = new InMemoryArticleCatalog(keys.Select(k =>
        {
            var obsolete = r.Next(3) == 0;
            var repl = obsolete && r.Next(4) > 0 ? keys[r.Next(keys.Length)] : "";
            return new Article { Reference = k, Obsolete = obsolete, Replacement = repl == k ? "" : repl };
        }));
        var map = keys.Where(_ => r.Next(3) == 0).ToDictionary(k => k, _ => r.Next(5) == 0 ? "INCONNU" : keys[r.Next(keys.Length)]);
        var es = keys.Select(k => (Entity)new Component { Id = EntityId.New(), ArticleRef = (r.Next(2) == 0 ? k.ToLowerInvariant() : k) + "; 2*" + keys[r.Next(keys.Length)] }).ToList();
        var plan = ArticleUpdatePlanner.Plan(es, cat, map);
        return ArticleUpdatePlanner.Plan(plan.ApplyTo(es), cat, map).IsEmpty.Label($"graine {graine.Item}");
    }

    // ---- M10 : plan périmé détecté ----

    [Fact]
    public void M10_update_plan_applied_to_a_newer_state_is_detected_as_stale()
    {
        var (es, by) = Golden();
        var plan = ArticleUpdatePlanner.Plan(es, Cat());
        plan.IsStale(es).Should().BeFalse();
        var edited = es.Select(e => e.Id == by["K2"].Id ? ((Component)e) with { ArticleRef = "A" } : e).ToList();
        plan.Stale(edited).Select(c => c.Entity).Should().Equal(by["K2"].Id);
        FluentActions.Invoking(() => plan.ApplyTo(edited)).Should().Throw<InvalidOperationException>();
        FluentActions.Invoking(() => ArticleUpdatePlan.Apply(edited.Single(e => e.Id == by["K2"].Id), plan.Changes.Single(c => c.Entity == by["K2"].Id)))
            .Should().Throw<InvalidOperationException>();
        var deleted = es.Where(e => e.Id != by["Q1"].Id).ToList();
        plan.Stale(deleted).Select(c => c.Entity).Should().Equal(by["Q1"].Id);
    }

    // ---- M6 : entrées non fiables ----

    private const string Head = "{ \"format\": \"lammecad-articles/1\", \"currency\": \"EUR\", \"articles\": ";

    [Fact]
    public void M6_lone_surrogate_in_a_property_name_is_a_JsonException()
    {
        FluentActions.Invoking(() => ArticleJson.Parse(Head + "[ { \"reference\": \"A\", \"x\\ud800\": 1 } ] }")).Should().Throw<JsonException>();
        FluentActions.Invoking(() => ArticleJson.Parse(Head + "[ { \"reference\": \"A\\ud800\" } ] }")).Should().Throw<JsonException>();
        FluentActions.Invoking(() => ReportJson.Parse("{ \"format\": \"lammecad-report/1\", \"key\\udc00\": \"x\" }")).Should().Throw<JsonException>();
    }

    [Fact]
    public void M6_fold_never_throws_on_invalid_utf16()
    {
        CatalogText.Fold("\uD800").Should().Be("\uFFFD");
        CatalogText.Fold("k\uDC00a").Should().Be("K\uFFFDA");
        CatalogText.Fold("é😀").Should().Be("E😀", "paire valide conservée");
    }

    // ---- M7 : allocation bornée ----

    [Fact]
    public void M7_channel_linker_does_not_materialize_slots()
    {
        var huge = new Article
        {
            Reference = "H",
            Channels = Enumerable.Range(0, ArticleValidator.MaxChannels).Select(i => new ArticleChannel("c" + i, Role: SymbolRole.Coil, Count: ArticleValidator.MaxChannelCount)).ToValueList(),
        };
        var cat = new InMemoryArticleCatalog(new[] { huge });
        var f = F(1);
        var k = new Component { Id = EntityId.New(), Tag = "K1", ArticleRef = "1000000*H" };
        var coil = S(f, Coil, 10, 10, component: k.Id);
        var sw = Stopwatch.StartNew();
        var r = ChannelLinker.Link(new Entity[] { f, k, coil }, Lib, cat);
        sw.ElapsedMilliseconds.Should().BeLessThan(1000);
        r.Links.Should().Equal(new ChannelLink(coil.Id, "H", "c0"));
        r.Free.Should().HaveCount(ArticleValidator.MaxChannels);
        r.Free.Sum(s => s.Count).Should().Be((1_000_000L * ArticleValidator.MaxChannelCount * ArticleValidator.MaxChannels) - 1);
        r.Issues.Should().ContainSingle(i => i.Kind == ArticleIssueKind.QuantityOutOfRange);
    }

    // ---- Mineurs 1, 2, 3, 5, 6 ----

    [Fact]
    public void Minor1_article_count_is_rejected_during_the_structural_pre_pass()
    {
        var json = Head + "[" + string.Join(",", Enumerable.Repeat("{}", ArticleJson.MaxArticles + 1)) + "] }";
        FluentActions.Invoking(() => ArticleJson.Parse(json)).Should().Throw<JsonException>().WithMessage("*200000*");
    }

    [Fact]
    public void Minor2_invisible_characters_and_unicode_dashes_fold_away()
    {
        CatalogText.Key("CT-09​").Should().Be("CT-09");
        CatalogText.Key("﻿CT‐09").Should().Be("CT-09");
        ArticleValidator.Error(new Article { Reference = "́" }).Should().NotBeNull("clé vide");
    }

    [Fact]
    public void Minor3_folding_collisions_are_refused_together_at_import()
    {
        FluentActions.Invoking(() => new InMemoryArticleCatalog(new[] { new Article { Reference = "RELAIS-É" }, new Article { Reference = "RELAIS-E" } }))
            .Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => ArticleJson.Parse(Head + "[ { \"reference\": \"RELAIS-É\" }, { \"reference\": \"RELAIS-E\" } ] }"))
            .Should().Throw<JsonException>().WithMessage("*RELAIS-E*");
        CatalogText.Key("µF").Should().Be(CatalogText.Key("μF"), "micro et mu grec fusionnent");
        CatalogText.Key("\u0131").Should().NotBe("I", "i sans point turc : distinct de I (majuscule invariante)");
    }

    [Theory]
    [InlineData("https://a:b@example.org/x.pdf")]
    [InlineData("https://example.org/a b.pdf")]
    public void Minor5_datasheet_url_with_credentials_or_spaces_is_refused(string url) =>
        ArticleValidator.Error(new Article { Reference = "A", DatasheetUrl = url }).Should().NotBeNull();

    [Fact]
    public void Minor6_combined_enum_names_are_refused()
    {
        FluentActions.Invoking(() => ArticleJson.Parse(Head + "[ { \"reference\": \"A\", \"unit\": \"Piece, Meter\" } ] }")).Should().Throw<JsonException>();
        FluentActions.Invoking(() => ReportJson.Parse("""{ "format": "lammecad-report/1", "key": "x", "source": "Bom, Wires", "columns": [ { "field": "reference" } ] }"""))
            .Should().Throw<JsonException>();
        ArticleJson.Parse(Head + "[ { \"reference\": \"A\", \"unit\": \"meter\" } ] }").Articles.Single().Unit.Should().Be(ArticleUnit.Meter);
    }
}
