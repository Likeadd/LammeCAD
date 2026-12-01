using FluentAssertions;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Reports;
using Xunit;
using static LammeCAD.TestSupport.LayoutKit;

namespace LammeCAD.Domain.Tests.Reports;

/// <summary>T5 [CRITIQUE] : contribution de l'implantation à la nomenclature (G4) et invariant 4.</summary>
public class LayoutBomTests
{
    private static Bom Bom(IEnumerable<Entity> es) => BomBuilder.Build(es.ToList(), SymbolCatalog(), ArticleCatalog());

    /// <summary>Projet G2 + armoire d'article DEMO-ENC-600, rail DEMO-RAIL-TS35 (500 mm), goulotte DEMO-DUCT-40 (2 × 750 mm).</summary>
    private static (List<Entity> With, List<Entity> Without) G4()
    {
        var (g2, enc, rail, _) = G2();
        var without = g2.ToList();
        var with = g2.Select(e => e is Enclosure en ? en with { ArticleRef = Enc600 } : e is LayoutItem { Kind: LayoutItemKind.Rail } r ? r with { ArticleRef = Rail } : e).ToList();
        with.Add(Item(200, enc, LayoutItemKind.Duct, null, 20, 650, new Dimensions(750, 40, 60), article: Duct, label: "G1"));
        with.Add(Item(201, enc, LayoutItemKind.Duct, null, 20, 700, new Dimensions(750, 40, 60), article: Duct, label: "G2"));
        return (with, without);
    }

    [Fact]
    public void G4_enclosure_rail_and_ducts_contribute_one_piece_and_the_lengths_in_metres()
    {
        var (with, _) = G4();
        var bom = Bom(with);
        decimal Q(string key) => bom.Lines.Single(l => l.Key == CatalogText.Key(key)).Quantity;
        Q(Enc600).Should().Be(1m);
        Q(Rail).Should().Be(0.500m);
        Q(Duct).Should().Be(1.500m);
        bom.Lines.Single(l => l.Key == CatalogText.Key(Enc600)).Tags.Should().Equal("+CAB1");
        bom.Lines.Single(l => l.Key == CatalogText.Key(Enc600)).Locations.Should().Equal("CAB1");
        bom.Lines.Single(l => l.Key == CatalogText.Key(Duct)).Tags.Should().Equal("G1", "G2");
        bom.Lines.Single(l => l.Key == CatalogText.Key(Duct)).Locations.Should().Equal("CAB1");
        bom.Lines.Single(l => l.Key == CatalogText.Key(Duct)).TotalPrice.Should().Be(4.5m);
        bom.Lines.Single(l => l.Key == CatalogText.Key(Rail)).Unit.Should().Be(ArticleUnit.Meter);
    }

    [Fact]
    public void G4_bom_of_targeted_devices_is_unchanged_by_the_layout()
    {
        var (with, without) = G4();
        var a = Bom(without);
        var b = Bom(with);
        var diff = BomComparer.Compare(a, b);
        diff.Lines.Select(l => l.Key).Should().BeEquivalentTo(new[] { Enc600, Rail, Duct }.Select(CatalogText.Key));
        diff.Lines.Should().OnlyContain(l => l.Kind == BomChangeKind.Added);
        b.Lines.Single(l => l.Key == CatalogText.Key(Contactor)).Should().Be(a.Lines.Single(l => l.Key == CatalogText.Key(Contactor)));
        a.Lines.Single(l => l.Key == CatalogText.Key(Contactor)).Quantity.Should().Be(8m);
    }

    [Fact]
    public void Invariant_a_targeted_item_does_not_change_the_bom()
    {
        var (g2, enc, _, _) = G2();
        var c = Comp(500, "K500", Contactor);
        var before = g2.ToList(); before.Add(c);
        var after = before.ToList();
        after.Add(Item(501, enc, LayoutItemKind.Device, c.Id, 300, 500, new Dimensions(10, 10, 10)));
        Bom(after).Should().Be(Bom(before));
    }

    [Fact]
    public void Invariant_a_1000_mm_metre_rail_adds_exactly_1_000_m()
    {
        var (g2, enc, _, _) = G2();
        var q0 = Bom(g2).Lines.SingleOrDefault(l => l.Key == CatalogText.Key(Rail))?.Quantity ?? 0m;
        var es = g2.ToList();
        es.Add(RailItem(300, enc, 25, 500, 1000, Rail));
        Bom(es).Lines.Single(l => l.Key == CatalogText.Key(Rail)).Quantity.Should().Be(q0 + 1.000m);
    }

    [Fact]
    public void Piece_article_on_an_own_item_counts_one_whatever_its_length()
    {
        var (g2, enc, _, _) = G2();
        var es = g2.ToList();
        es.Add(Item(300, enc, LayoutItemKind.Accessory, null, 400, 500, new Dimensions(80, 20, 20), article: Contactor, label: "Obturateur"));
        Bom(es).Lines.Single(l => l.Key == CatalogText.Key(Contactor)).Quantity.Should().Be(9m);
    }

    [Fact]
    public void Absurd_length_makes_the_line_an_error_and_never_overflows()
    {
        var (g2, enc, _, _) = G2();
        var es = g2.ToList();
        es.Add(Item(300, enc, LayoutItemKind.Duct, null, 0, 0, new Dimensions(1e13, 40, 60), article: Duct));
        var line = Bom(es).Lines.Single(l => l.Key == CatalogText.Key(Duct));
        line.Error.Should().NotBeEmpty();
        line.TotalPrice.Should().BeNull();
    }

    [Fact]
    public void Item_accessories_of_the_article_are_counted_one_level()
    {
        var cat = new InMemoryArticleCatalog(new[]
        {
            new Article { Reference = "DEMO-ENC-A", Accessories = ValueList.Of(new ArticleAccessory("DEMO-PLATE", 2)) },
            new Article { Reference = "DEMO-PLATE" },
        });
        var enc = Cabinet() with { ArticleRef = "DEMO-ENC-A" };
        var bom = BomBuilder.Build(new Entity[] { enc }, SymbolCatalog(), cat);
        bom.Lines.Single(l => l.Key == "DEMO-PLATE").Quantity.Should().Be(2m);
    }

    [Fact]
    public void Project_article_refs_are_read_and_written_on_enclosures_and_own_items_only()
    {
        var enc = Cabinet();
        var rail = RailItem(5, enc, 0, 0);
        var targeted = Item(6, enc, LayoutItemKind.Device, Id(9), 0, 0);
        ProjectArticleRefs.CanHold(enc).Should().BeTrue();
        ProjectArticleRefs.CanHold(rail).Should().BeTrue();
        ProjectArticleRefs.CanHold(targeted).Should().BeFalse();
        ProjectArticleRefs.Write(enc, "DEMO-ENC-600").Should().Be(enc with { ArticleRef = "DEMO-ENC-600" });
        ProjectArticleRefs.Read((Entity)ProjectArticleRefs.Write(rail, "DEMO-RAIL-TS35")!).Should().Be("DEMO-RAIL-TS35");
        ProjectArticleRefs.Write(targeted, "X").Should().BeNull();
        ProjectArticleRefs.Read(targeted).Should().BeNull();
        ProjectArticleRefs.Write(enc with { ArticleRef = "A" }, "  ").Should().Be(enc);
    }

    [Fact]
    public void Unknown_article_of_an_enclosure_is_reported_by_the_detector()
    {
        var enc = Cabinet() with { ArticleRef = "INCONNU-ENC" };
        ObsoleteArticleDetector.Detect(new Entity[] { enc }, ArticleCatalog()).Should().ContainSingle(i => i.Kind == ArticleIssueKind.UnknownArticle && i.Subject == enc.Id);
    }

    [Fact]
    public void Bom_is_independent_of_the_input_order()
    {
        var (with, _) = G4();
        Bom(with).Should().Be(Bom(Enumerable.Reverse(with).ToList()));
    }
}
