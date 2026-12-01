using FluentAssertions;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Exchange;
using LammeCAD.Domain.Symbols;
using Xunit;
using static LammeCAD.Domain.Tests.Exchange.ExchangeKit;

namespace LammeCAD.Domain.Tests.Exchange;

/// <summary>P15 / L5-b : doublons probables, clés de symboles inconnues, « obsolètes absents », filtre article ↔ symbole.</summary>
public class ArticlePlannerCatalogTests
{
    private static readonly string[] Head = ["Référence", "Fabricant", "Désignation"];
    private static Article A(string r, string man = "M") => new() { Reference = r, Manufacturer = man };

    [Fact]
    public void Probable_duplicates_in_file_warn_once_per_group_and_do_not_block()
    {
        var t = Tab(Head, ["LC1-D09", "M", "a"], ["LC1D09", "M", "b"], ["Z", "M", "c"]);
        var p = ImportPlanner.PlanArticles(t, Opt(ExchangeKind.Articles), new InMemoryArticleCatalog());
        p.Messages.Where(m => m.Code == "article.probable-duplicate").Should().ContainSingle().Which.Severity.Should().Be(ImportSeverity.Warning);
        p.CanApply.Should().BeTrue();
        p.ArticleUpserts.Should().HaveCount(3);
    }

    [Fact]
    public void Probable_duplicate_against_existing_catalog()
    {
        var p = ImportPlanner.PlanArticles(Tab(Head, ["LC1D09", "M", "a"]), Opt(ExchangeKind.Articles), new InMemoryArticleCatalog([A("LC1-D09")]));
        p.Messages.Should().ContainSingle(m => m.Code == "article.probable-duplicate");
    }

    [Fact]
    public void Exact_duplicate_in_file_stays_an_error()
    {
        var p = ImportPlanner.PlanArticles(Tab(Head, ["abc", "M", "a"], ["ABC", "M", "b"]), Opt(ExchangeKind.Articles), new InMemoryArticleCatalog());
        p.Messages.Should().Contain(m => m.Code == "row.key-duplicate" && m.Severity == ImportSeverity.Error);
        p.CanApply.Should().BeFalse();
    }

    [Fact]
    public void Unknown_symbol_key_warns_without_blocking()
    {
        var existing = new Article { Reference = "S1", SymbolKeys = new[] { "iec.nope" }.ToValueList() };
        var syms = new InMemorySymbolCatalog();
        var p = ImportPlanner.PlanArticles(Tab(Head, ["S1", "M", "nouvelle désignation"]), Opt(ExchangeKind.Articles), new InMemoryArticleCatalog([existing]), syms);
        p.Messages.Should().ContainSingle(m => m.Code == "article.symbol-unknown" && m.Severity == ImportSeverity.Warning);
        p.CanApply.Should().BeTrue();
        ImportPlanner.PlanArticles(Tab(Head, ["S1", "M", "x"]), Opt(ExchangeKind.Articles), new InMemoryArticleCatalog([existing])).Messages
            .Should().NotContain(m => m.Code == "article.symbol-unknown");
    }

    [Fact]
    public void Obsolete_missing_marks_absent_articles_of_manufacturers_in_the_file_only()
    {
        var cat = new InMemoryArticleCatalog([A("A-1", "Alpha"), A("A-2", "Alpha"), A("B-1", "Beta")]);
        var t = Tab(Head, ["A-1", "Alpha", "nouveau libellé"]);
        var on = ImportPlanner.PlanArticles(t, Opt(ExchangeKind.Articles) with { ObsoleteMissingOfManufacturer = true }, cat);
        on.ArticleUpserts.Select(a => (a.Reference, a.Obsolete)).Should().Equal(("A-1", false), ("A-2", true));
        on.ArticleBefore[1].Should().Be(cat.Find("A-2"));
        on.Messages.Should().ContainSingle(m => m.Code == "article.obsoleted");
        var off = ImportPlanner.PlanArticles(t, Opt(ExchangeKind.Articles), cat);
        off.ArticleUpserts.Select(a => a.Reference).Should().Equal("A-1");
    }

    [Fact]
    public void Obsolete_missing_never_touches_replacement_or_already_obsolete()
    {
        var cat = new InMemoryArticleCatalog([A("A-2", "Alpha") with { Replacement = "A-9" }, A("A-3", "Alpha") with { Obsolete = true }]);
        var p = ImportPlanner.PlanArticles(Tab(Head, ["A-1", "Alpha", "x"]), Opt(ExchangeKind.Articles) with { ObsoleteMissingOfManufacturer = true }, cat);
        p.ArticleUpserts.Single(a => a.Reference == "A-2").Replacement.Should().Be("A-9");
        p.ArticleUpserts.Select(a => a.Reference).Should().Equal("A-1", "A-2");
    }

    [Fact]
    public void Query_symbol_key_filter_matches_symbol_keys_and_channels()
    {
        var a = new Article { Reference = "A", SymbolKeys = new[] { "iec.coil.contactor" }.ToValueList() };
        var b = new Article { Reference = "B", Channels = new[] { new ArticleChannel("c", "iec.coil.contactor") }.ToValueList() };
        var c = new Article { Reference = "C", SymbolKeys = new[] { "iec.other" }.ToValueList() };
        var cat = new InMemoryArticleCatalog([a, b, c]);
        cat.Search(new ArticleQuery(SymbolKey: "iec.coil.contactor")).Select(x => x.Reference).Should().Equal("A", "B");
        cat.Search(new ArticleQuery()).Should().HaveCount(3);
    }
}
