using FluentAssertions;
using LammeCAD.Domain.Articles;
using Xunit;

namespace LammeCAD.Domain.Tests.Articles;

public class CatalogDiffTests
{
    private static Article A(string r, string man = "M", string d = "") => new() { Reference = r, Manufacturer = man, Designation = d };
    private static ArticleFile F(string cur, params Article[] a) => new() { Currency = cur, Articles = a.ToValueList() };

    [Fact]
    public void Classifies_added_changed_unchanged()
    {
        var cat = new InMemoryArticleCatalog([A("A", d: "1") with { Updated = DateTimeOffset.UnixEpoch }, A("B", d: "1")]);
        var r = CatalogDiff.Compute(cat, F("", A("A", d: "1"), A("B", d: "2"), A("C")), false);
        r.Added.Select(x => x.Reference).Should().Equal("C");
        r.Changed.Select(x => x.Reference).Should().Equal("B");
        r.Unchanged.Should().Be(1);
        r.Obsoleted.Should().BeEmpty();
        r.Errors.Should().BeEmpty();
    }

    [Fact]
    public void Obsolete_missing_only_for_manufacturers_in_file_and_when_enabled()
    {
        var cat = new InMemoryArticleCatalog([A("A-1", "Alpha"), A("A-2", "alpha"), A("B-1", "Beta"), A("A-3", "Alpha") with { Obsolete = true }]);
        var file = F("", A("A-1", "Alpha"));
        var on = CatalogDiff.Compute(cat, file, true);
        on.Obsoleted.Select(x => x.Reference).Should().Equal("A-2");
        on.Obsoleted[0].Obsolete.Should().BeTrue();
        CatalogDiff.Compute(cat, file, false).Obsoleted.Should().BeEmpty();
    }

    [Fact]
    public void Reports_duplicates_and_currency_mismatch_as_errors()
    {
        var cat = new InMemoryArticleCatalog([A("LC-1")], currency: "EUR");
        var r = CatalogDiff.Compute(cat, F("USD", A("LC1")), false);
        r.Duplicates.Should().ContainSingle();
        r.Errors.Should().ContainSingle().Which.Should().Contain("devise");
        CatalogDiff.Compute(cat, F("", A("LC1")), false).Errors.Should().BeEmpty();
    }

    [Fact]
    public void Invalid_article_and_duplicate_key_are_errors()
    {
        var r = CatalogDiff.Compute(new InMemoryArticleCatalog(), F("", A("a;b"), A("X"), A("x")), false);
        r.Errors.Should().HaveCount(2);
    }

    [Fact]
    public void Symbol_check_lists_unknown_symbol_and_channel_keys()
    {
        var syms = new LammeCAD.Domain.Symbols.InMemorySymbolCatalog();
        var a = new Article
        {
            Reference = "S1", SymbolKeys = new[] { "iec.x" }.ToValueList(),
            Channels = new[] { new ArticleChannel("c1", "iec.y"), new ArticleChannel("c2", "", LammeCAD.Domain.Symbols.SymbolRole.Coil) }.ToValueList(),
        };
        var w = ArticleSymbolCheck.Warnings([a], syms);
        w.Should().HaveCount(2);
        w.Should().OnlyContain(x => x.Contains("S1"));
        ArticleSymbolCheck.Warnings([a], null).Should().BeEmpty();
    }
}
