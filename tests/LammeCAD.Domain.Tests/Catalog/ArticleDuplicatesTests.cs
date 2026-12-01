using FluentAssertions;
using LammeCAD.Domain.Articles;
using Xunit;

namespace LammeCAD.Domain.Tests.Articles;

public class ArticleDuplicatesTests
{
    private static Article A(string r, string sup = "", string sref = "") => new() { Reference = r, Supplier = sup, SupplierReference = sref };

    [Theory]
    [InlineData("LC1-D09", "LC1D09")]
    [InlineData(" lc1 d09 ", "LC1D09")]
    [InlineData("é-1/2", "E12")]
    [InlineData("---", "")]
    public void Compact_keeps_letters_and_digits_only(string input, string expected) => ArticleDuplicates.Compact(input).Should().Be(expected);

    [Fact]
    public void Finds_compact_reference_groups()
    {
        var g = ArticleDuplicates.Find([A("LC1-D09"), A("LC1D09"), A("Z1")]);
        g.Should().ContainSingle();
        g[0].Reason.Should().Be(DuplicateReason.CompactReference);
        g[0].Signature.Should().Be("LC1D09");
        g[0].Keys.Should().Equal("LC1-D09", "LC1D09");
    }

    [Fact]
    public void Finds_supplier_reference_groups_only_when_both_non_empty()
    {
        var g = ArticleDuplicates.Find([A("A1", "Sup", "R9"), A("B2", "sup", "r9"), A("C3", "", "R9"), A("D4", "", "R9")]);
        g.Should().ContainSingle();
        g[0].Reason.Should().Be(DuplicateReason.SupplierReference);
        g[0].Keys.Should().Equal("A1", "B2");
    }

    [Fact]
    public void Same_key_is_not_a_probable_duplicate_and_order_is_deterministic()
    {
        ArticleDuplicates.Find([A("a-1"), A("A-1")]).Should().BeEmpty();
        var a = ArticleDuplicates.Find([A("B-1"), A("B1"), A("A-1"), A("A1")]);
        var b = ArticleDuplicates.Find([A("A1"), A("B1"), A("A-1"), A("B-1")]);
        a.Select(x => x.Signature).Should().Equal("A1", "B1");
        a.Should().Equal(b);
    }

    [Fact]
    public void FindAgainst_reports_only_groups_touching_incoming_and_incoming_replaces_same_key()
    {
        var cat = new InMemoryArticleCatalog([A("X-1"), A("X1"), A("Y-1")]);
        ArticleDuplicates.FindAgainst(cat, [A("Z1")]).Should().BeEmpty();
        ArticleDuplicates.FindAgainst(cat, [A("Y1")]).Should().ContainSingle().Which.Keys.Should().Equal("Y-1", "Y1");
        ArticleDuplicates.FindAgainst(cat, [A("x-1")]).Should().ContainSingle();
        ArticleDuplicates.FindAgainst(cat, [A("Y-1")]).Should().BeEmpty();
    }
}
