using FluentAssertions;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Layout;
using Xunit;
using static LammeCAD.TestSupport.LayoutKit;

namespace LammeCAD.Domain.Tests.Layout;

/// <summary>T3 : résolution de cible et d'encombrement, cas doré G1 (littéraux dans le test, articles construits en mémoire).</summary>
public class LayoutSizesTests
{
    private static LayoutContext Ctx(IEnumerable<Entity> es, IArticleCatalog? articles = null) => LayoutContext.Create(es, SymbolCatalog(), articles ?? ArticleCatalog());

    [Fact]
    public void G1_contactor_with_auxiliary_block_is_54_x_80_x_75_from_articles()
    {
        var enc = Cabinet();
        var k1 = Comp(1, "K1", "DEMO-CT-45; DEMO-AUX-9");
        var item = Item(10, enc, LayoutItemKind.Device, k1.Id, 100, 200);
        var ctx = Ctx(new Entity[] { enc, k1, item });

        var size = LayoutSizes.Resolve(item, ctx);
        size.Source.Should().Be(SizeSource.Article);
        (size.Width, size.Height, size.Depth).Should().Be((54.0, 80.0, 75.0));
        LayoutSizes.Footprint(item, size).Should().Be(new Rect2(100, 200, 54, 80));

        var rotated = item with { Rotation = Rotation90.R90 };
        LayoutSizes.Footprint(rotated, size).Should().Be(new Rect2(100, 200, 80, 54));
        LayoutSizes.Footprint(item with { Rotation = Rotation90.R180 }, size).Should().Be(new Rect2(100, 200, 54, 80));
        LayoutSizes.Footprint(item with { Rotation = Rotation90.R270 }, size).Should().Be(new Rect2(100, 200, 80, 54));
    }

    [Fact]
    public void Quantities_round_up_and_accessories_are_ignored()
    {
        var enc = Cabinet();
        var cat = new InMemoryArticleCatalog(new[]
        {
            new Article { Reference = "DEMO-A", Size = new Dimensions(10, 20, 30), Accessories = ValueList.Of(new ArticleAccessory("DEMO-B")) },
            new Article { Reference = "DEMO-B", Size = new Dimensions(500, 500, 500) },
        });
        var c = Comp(1, "K1", "2.5*DEMO-A");
        var item = Item(10, enc, LayoutItemKind.Device, c.Id, 0, 0);
        var size = LayoutSizes.Resolve(item, Ctx(new Entity[] { enc, c, item }, cat));
        (size.Width, size.Height, size.Depth).Should().Be((30.0, 20.0, 30.0));
    }

    [Fact]
    public void Device_through_a_symbol_resolves_to_its_device_identity()
    {
        var enc = Cabinet();
        var f = new Folio { Id = Id(900) };
        var k1 = Comp(1, "K1", Contactor);
        var coil = new SymbolInstance { Id = Id(5), FolioId = f.Id, SymbolKey = "k.coil", ComponentId = k1.Id };
        var viaSymbol = Item(10, enc, LayoutItemKind.Device, coil.Id, 0, 0);
        var viaComponent = Item(11, enc, LayoutItemKind.Device, k1.Id, 100, 0);
        var ctx = Ctx(new Entity[] { enc, f, k1, coil, viaSymbol, viaComponent });

        var a = ctx.Target(viaSymbol);
        var b = ctx.Target(viaComponent);
        a.Valid.Should().BeTrue();
        a.DeviceId.Should().Be(k1.Id).And.Be(b.DeviceId);
        a.Tag.Should().Be("K1");
        a.ArticleText.Should().Be(Contactor);
        LayoutSizes.Resolve(viaSymbol, ctx).Width.Should().Be(45);
    }

    [Fact]
    public void Symbol_without_component_uses_its_own_tag_and_the_smallest_symbol_id()
    {
        var enc = Cabinet();
        var f = new Folio { Id = Id(900) };
        var s1 = new SymbolInstance { Id = Id(7), FolioId = f.Id, SymbolKey = "k.coil", Tag = "K7" };
        var item = Item(10, enc, LayoutItemKind.Device, s1.Id, 0, 0);
        var info = Ctx(new Entity[] { enc, f, s1, item }).Target(item);
        info.Valid.Should().BeTrue();
        info.Tag.Should().Be("K7");
        info.DeviceId.Should().Be(s1.Id);
    }

    [Fact]
    public void G1_terminal_block_of_ten_5_2_mm_terminals_plus_end_cap_is_53_mm_computed()
    {
        var enc = Cabinet();
        var strip = new TerminalStrip { Id = Id(30), Tag = "X1", Attributes = ValueMap.Empty.With("article", EndCap) };
        var es = new List<Entity> { enc, strip };
        for (int i = 0; i < 10; i++) es.Add(new Terminal { Id = Id(100 + i), StripId = strip.Id, Number = (i + 1).ToString(), ArticleRef = TermBlock });
        var item = Item(10, enc, LayoutItemKind.TerminalStrip, strip.Id, 0, 0);
        es.Add(item);
        var size = LayoutSizes.Resolve(item, Ctx(es));
        size.Source.Should().Be(SizeSource.Computed);
        size.Width.Should().BeApproximately(53, 1e-9);
        size.Height.Should().Be(60);
        size.Depth.Should().Be(40);
    }

    [Fact]
    public void G1_terminal_without_dimension_makes_the_block_unknown()
    {
        var enc = Cabinet();
        var strip = new TerminalStrip { Id = Id(30), Tag = "X1" };
        var es = new List<Entity> { enc, strip };
        for (int i = 0; i < 3; i++) es.Add(new Terminal { Id = Id(100 + i), StripId = strip.Id, Number = (i + 1).ToString(), ArticleRef = i == 1 ? NoSize : TermBlock });
        var item = Item(10, enc, LayoutItemKind.TerminalStrip, strip.Id, 0, 0);
        es.Add(item);
        var size = LayoutSizes.Resolve(item, Ctx(es));
        size.Source.Should().Be(SizeSource.Unknown);
        size.Detail.Should().Contain(NoSize);
        LayoutSizes.Footprint(item, size).IsEmpty.Should().BeTrue();
    }

    [Fact]
    public void Terminal_without_article_or_strip_without_terminal_is_unknown()
    {
        var enc = Cabinet();
        var strip = new TerminalStrip { Id = Id(30), Tag = "X1" };
        var item = Item(10, enc, LayoutItemKind.TerminalStrip, strip.Id, 0, 0);
        LayoutSizes.Resolve(item, Ctx(new Entity[] { enc, strip, item })).Source.Should().Be(SizeSource.Unknown);
        var t = new Terminal { Id = Id(100), StripId = strip.Id, Number = "1" };
        LayoutSizes.Resolve(item, Ctx(new Entity[] { enc, strip, t, item })).Detail.Should().Contain("sans article");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("DEMO-NOSIZE")]
    [InlineData("INCONNU-1")]
    [InlineData("DEMO-CT-45; DEMO-NOSIZE")]
    public void Component_without_usable_article_is_unknown_never_defaulted(string? article)
    {
        var enc = Cabinet();
        var c = Comp(1, "K1", article);
        var item = Item(10, enc, LayoutItemKind.Device, c.Id, 0, 0);
        var size = LayoutSizes.Resolve(item, Ctx(new Entity[] { enc, c, item }));
        size.Source.Should().Be(SizeSource.Unknown);
        (size.Width, size.Height, size.Depth).Should().Be((0.0, 0.0, 0.0));
        if (article != null) size.Detail.Should().Contain(article.Split(';').Last().Trim());
    }

    [Fact]
    public void Override_wins_over_the_article_and_is_not_copied()
    {
        var enc = Cabinet();
        var c = Comp(1, "K1", Contactor);
        var item = Item(10, enc, LayoutItemKind.Device, c.Id, 0, 0, new Dimensions(7, 8, 9));
        var size = LayoutSizes.Resolve(item, Ctx(new Entity[] { enc, c, item }));
        size.Source.Should().Be(SizeSource.Override);
        (size.Width, size.Height, size.Depth).Should().Be((7.0, 8.0, 9.0));
    }

    [Fact]
    public void Plc_and_io_module_resolution()
    {
        var enc = Cabinet();
        var plc = new PlcDevice { Id = Id(40), Tag = "A1", Attributes = ValueMap.Empty.With("article", PlcCpu) };
        var io = new IoModule { Id = Id(41), PlcId = plc.Id, Tag = "A1.1" };
        var iPlc = Item(10, enc, LayoutItemKind.Plc, plc.Id, 0, 0);
        var iIo = Item(11, enc, LayoutItemKind.Plc, io.Id, 100, 0);
        var ctx = Ctx(new Entity[] { enc, plc, io, iPlc, iIo });
        LayoutSizes.Resolve(iPlc, ctx).Width.Should().Be(90);
        var ioSize = LayoutSizes.Resolve(iIo, ctx);
        ioSize.Source.Should().Be(SizeSource.Unknown);
        ctx.Target(iIo).Valid.Should().BeTrue();
        ctx.Target(iIo).Tag.Should().Be("A1.1");
    }

    [Fact]
    public void Wrong_target_type_and_missing_target_are_distinguished()
    {
        var enc = Cabinet();
        var strip = new TerminalStrip { Id = Id(30), Tag = "X1" };
        var wrong = Item(10, enc, LayoutItemKind.Device, strip.Id, 0, 0);
        var missing = Item(11, enc, LayoutItemKind.Device, Id(999), 0, 0);
        var ctx = Ctx(new Entity[] { enc, strip, wrong, missing });
        ctx.Target(wrong).Status.Should().Be(LayoutTargetStatus.Invalid);
        ctx.Target(wrong).Valid.Should().BeFalse();
        ctx.Target(missing).Status.Should().Be(LayoutTargetStatus.Missing);
        LayoutSizes.Resolve(wrong, ctx).Source.Should().Be(SizeSource.Unknown);
    }

    [Fact]
    public void Location_is_read_from_the_target_with_the_bom_rule()
    {
        var enc = Cabinet();
        var a = Comp(1, "+CAB2-K1");
        var b = Comp(2, "K2", location: "CAB3");
        var strip = new TerminalStrip { Id = Id(30), Tag = "X1", Location = "+CAB4" };
        var ia = Item(10, enc, LayoutItemKind.Device, a.Id, 0, 0);
        var ib = Item(11, enc, LayoutItemKind.Device, b.Id, 0, 0);
        var ic = Item(12, enc, LayoutItemKind.TerminalStrip, strip.Id, 0, 0);
        var ctx = Ctx(new Entity[] { enc, a, b, strip, ia, ib, ic });
        ctx.Target(ia).Location.Should().Be("CAB2");
        ctx.Target(ib).Location.Should().Be("CAB3");
        ctx.Target(ic).Location.Should().Be("CAB4");
    }

    [Fact]
    public void Duplicate_ids_and_null_entities_are_refused()
    {
        var enc = Cabinet();
        FluentActions.Invoking(() => Ctx(new Entity[] { enc, enc })).Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => Ctx(new Entity[] { enc, null! })).Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Resolution_is_unaffected_by_input_order()
    {
        var enc = Cabinet();
        var strip = new TerminalStrip { Id = Id(30), Tag = "X1" };
        var es = new List<Entity> { enc, strip };
        for (int i = 0; i < 10; i++) es.Add(new Terminal { Id = Id(100 + i), StripId = strip.Id, Number = (i + 1).ToString(), ArticleRef = TermBlock });
        var item = Item(10, enc, LayoutItemKind.TerminalStrip, strip.Id, 0, 0);
        es.Add(item);
        var a = LayoutSizes.Resolve(item, Ctx(es));
        var b = LayoutSizes.Resolve(item, Ctx(Enumerable.Reverse(es).ToList()));
        a.Should().Be(b);
    }
}
