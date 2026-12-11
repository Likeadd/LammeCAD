using FluentAssertions;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Cables;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Layout;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Symbols;
using LammeCAD.Domain.Terminals;
using LammeCAD.TestSupport;
using Xunit;

namespace LammeCAD.Domain.Tests.Layout;

/// <summary>P25 : rattachement manuel d'un fil à une goulotte (attribut existant), longueur estimée via les goulottes, taux de remplissage sur le folio imprimé.</summary>
public class DuctRoutesTests
{
    private static EntityId I(int n) => LayoutKit.Id(n);
    private static readonly EntityId Folio = I(2);

    private static InMemorySymbolCatalog Symbols() => new(new[]
    {
        new SymbolDefinition
        {
            Key = "d", Role = SymbolRole.Generic, FunctionLetter = "K",
            ConnectionPoints = ValueList.Of(new ConnectionPoint { Id = "1", Position = new Point2(0, -5) }, new ConnectionPoint { Id = "2", Position = new Point2(0, 5) }),
        },
    });

    private static Wire W(int id, string number, params (double X, double Y)[] p) =>
        new() { Id = I(id), FolioId = Folio, Number = number, Points = p.Select(q => new Point2(q.X, q.Y)).ToValueList() };

    /// <summary>Même scène que <see cref="DuctFillTests"/> : K1 (120 ; 140), K2 (225 ; 140), K3 (220 ; 330), goulotte x 50-450, y 200-240 (2 400 mm²) ; fils « A1 » (K1–K2) et « A2 » (K2–K3).</summary>
    private static (List<Entity> Entities, LayoutItem Duct, Enclosure Enc) Scene(Func<LayoutItem, LayoutItem>? duct = null)
    {
        var enc = LayoutKit.Cabinet();
        var d = LayoutKit.Item(40, enc, LayoutItemKind.Duct, null, 50, 200, new Dimensions(400, 40, 60), label: "G1");
        if (duct != null) d = duct(d);
        var es = new List<Entity> { new ProjectInfo { Id = I(900) }, new Folio { Id = Folio, Number = 1 }, enc, d };
        for (int k = 1; k <= 3; k++)
        {
            es.Add(new Component { Id = I(1000 + k), Tag = "K" + k });
            es.Add(new SymbolInstance { Id = I(10 + k), FolioId = Folio, SymbolKey = "d", Position = new Point2(50 * k, 50), ComponentId = I(1000 + k), Tag = "K" + k });
        }
        es.Add(W(21, "A1", (50, 55), (50, 70), (100, 70), (100, 55)));
        es.Add(W(22, "A2", (100, 45), (100, 30), (150, 30), (150, 45)));
        es.Add(LayoutKit.Item(31, enc, LayoutItemKind.Device, I(1001), 100, 100, new Dimensions(40, 80, 50)));
        es.Add(LayoutKit.Item(32, enc, LayoutItemKind.Device, I(1002), 200, 100, new Dimensions(50, 80, 50)));
        es.Add(LayoutKit.Item(33, enc, LayoutItemKind.Device, I(1003), 200, 300, new Dimensions(40, 60, 50)));
        return (es, d, enc);
    }

    private static (LayoutContext Ctx, ConnectionReport Connections) Build(List<Entity> es)
    {
        var symbols = Symbols();
        var pot = new PotentialEngine(symbols).Compute(es.OfType<FolioEntity>());
        return (LayoutContext.Create(es, symbols, new InMemoryArticleCatalog()), ConnectionLists.Build(es, symbols, pot));
    }

    [Fact]
    public void Attached_numbers_are_sorted_deduplicated_and_removed_when_empty()
    {
        var map = DuctWires.WithAttached(ValueMap.Empty, new[] { "B2", "a1", "A1", " B2 " });
        map[DuctWires.Key].Should().Be("a1;B2");
        var duct = LayoutKit.Item(1, LayoutKit.Cabinet(), LayoutItemKind.Duct, null, 0, 0, new Dimensions(100, 40, 60)) with { Attributes = map };
        DuctWires.Attached(duct).Should().Equal("a1", "B2");
        DuctWires.WithAttached(map, Array.Empty<string>()).ContainsKey(DuctWires.Key).Should().BeFalse();
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("A;B")]
    [InlineData("A\nB")]
    public void Hostile_numbers_are_refused(string number)
    {
        DuctWires.NumberError(number).Should().NotBeNull();
        FluentActions.Invoking(() => DuctWires.WithAttached(ValueMap.Empty, new[] { number })).Should().Throw<ArgumentException>();
    }

    [Fact]
    public void A_hostile_attribute_is_read_defensively()
    {
        var duct = LayoutKit.Item(1, LayoutKit.Cabinet(), LayoutItemKind.Duct, null, 0, 0, new Dimensions(100, 40, 60)) with
        {
            Attributes = ValueMap.Empty.With(DuctWires.Key, ";;  ;A1;" + new string('x', 200) + ";a1"),
        };
        DuctWires.Attached(duct).Should().Equal("A1");    // entrée trop longue et doublon (casse) ignorés
    }

    [Fact]
    public void The_attribute_survives_serialization_with_no_new_member()
    {
        var (_, duct, _) = Scene(d => d with { Attributes = DuctWires.WithAttached(d.Attributes, new[] { "A1" }) });
        var json = DomainJson.Serialize(duct);
        DomainJson.Deserialize(json).Should().Be(duct);
        json.Should().Contain("duct.wires");
    }

    [Fact]
    public void A_manually_attached_wire_loads_the_duct_the_automatic_path_misses()
    {
        var (es, duct, _) = Scene(d => d with { Attributes = DuctWires.WithAttached(d.Attributes, new[] { "A1" }) });
        var (ctx, conn) = Build(es);
        var r = DuctFill.Compute(ctx, conn, new DuctFillSettings());
        r.Of(duct.Id)!.Wires.Should().Be(2, "A2 par le chemin en L, A1 par le rattachement manuel (K1–K2 sur la même ligne : sinon aucune goulotte)");
        r.Routed.Should().Be(2);
        r.Unrouted.Should().Be(0);
    }

    [Fact]
    public void Without_attachment_every_wire_enters_the_nearest_duct()
    {
        var (es, duct, _) = Scene();
        var (ctx, conn) = Build(es);
        var r = DuctFill.Compute(ctx, conn, new DuctFillSettings());
        r.Of(duct.Id)!.Wires.Should().Be(2, "routage par le réseau : K1, K2 et K3 sont à 80 mm de l'axe de G1");
        r.Unrouted.Should().Be(0);
    }

    [Fact]
    public void A_manual_attachment_replaces_the_automatic_path_of_that_wire()
    {
        // A2 (K2–K3) traverserait la goulotte G1 ; rattaché à une goulotte G2 hors trajet, il ne charge plus que G2
        var (es, g1, enc) = Scene();
        var g2 = LayoutKit.Item(41, enc, LayoutItemKind.Duct, null, 500, 600, new Dimensions(100, 40, 60), label: "G2") with { Attributes = DuctWires.WithAttached(ValueMap.Empty, new[] { "a2" }) };
        es.Add(g2);
        var (ctx, conn) = Build(es);
        var r = DuctFill.Compute(ctx, conn, new DuctFillSettings());
        r.Of(g1.Id)!.Wires.Should().Be(1, "A1 seul, par le réseau automatique ; A2 ne passe plus que par G2");
        r.Of(g2.Id)!.Wires.Should().Be(1, "numéro comparé sans tenir compte de la casse");
    }

    [Fact]
    public void A_duct_on_another_plate_is_ignored_by_a_manual_attachment()
    {
        var (es, g1, enc) = Scene();
        var other = LayoutKit.Item(41, enc with { Plates = 2 }, LayoutItemKind.Duct, null, 50, 200, new Dimensions(400, 40, 60)) with
        {
            Sheet = 2, Attributes = DuctWires.WithAttached(ValueMap.Empty, new[] { "A2" }),
        };
        es[es.FindIndex(e => e.Id == enc.Id)] = enc with { Plates = 2 };
        es.Add(other);
        var (ctx, conn) = Build(es);
        var r = DuctFill.Compute(ctx, conn, new DuctFillSettings());
        r.Of(other.Id)!.Wires.Should().Be(0, "les extrémités sont sur la plaque 1");
        r.Of(g1.Id)!.Wires.Should().Be(2, "repli sur le routage automatique : A1 et A2 par G1");
    }

    [Fact]
    public void Lengths_go_through_the_duct_and_are_marked_estimated()
    {
        // A1 (K1–K2) rattaché : (120 ; 140) → axe de G1 (120 ; 220) 80 + (120 → 225) 105 + (225 ; 220) → (225 ; 140) 80 = 265 + 2 × 150
        var (es, _, _) = Scene(d => d with { Attributes = DuctWires.WithAttached(d.Attributes, new[] { "A1" }) });
        var (ctx, conn) = Build(es);
        var rows = WireLengths.Estimate(ctx, conn, 150).Rows;
        var a1 = rows.Single(r => r.WireNumber == "A1");
        a1.Length.Should().BeApproximately(565, 1e-9);
        a1.ViaDucts.Should().Be(1);
        a1.Estimated.Should().BeTrue();
        var a2 = rows.Single(r => r.WireNumber == "A2");
        a2.Estimated.Should().BeTrue("routage automatique par la goulotte");
        a2.Length.Should().BeGreaterThanOrEqualTo(Math.Abs(225 - 220) + Math.Abs(140 - 330) + 300, "jamais inférieur au trajet direct");
    }

    [Fact]
    public void Without_a_duct_the_length_is_the_plain_manhattan_value_and_not_estimated()
    {
        var (es, _, _) = Scene();
        es.RemoveAll(e => e is LayoutItem { Kind: LayoutItemKind.Duct });
        var (ctx, conn) = Build(es);
        var a1 = WireLengths.Estimate(ctx, conn, 150).Rows.Single(r => r.WireNumber == "A1");
        a1.Length.Should().BeApproximately(105 + 300, 1e-9);
        a1.ViaDucts.Should().Be(0);
        a1.Estimated.Should().BeFalse();
    }

    [Fact]
    public void The_printed_folio_carries_the_same_duct_fill_text_as_the_screen_scene()
    {
        var (es, duct, enc) = Scene();
        var view = new LayoutView { Id = I(60), FolioId = Folio, EnclosureId = enc.Id, Face = LayoutFace.MountingPlate };
        es.Add(view);
        var (ctx, conn) = Build(es);
        var fill = DuctFill.Compute(ctx, conn, new DuctFillSettings());
        var screen = LayoutProjector.Project(view, ctx, null, fill).Primitives.OfType<TextItem>().Select(t => t.Text).Single(t => t.EndsWith(" %"));
        var inputs = new DrawingInputs(null, null, ctx, 1, TitleBlocks.Standard, fill);
        var folio = es.OfType<Folio>().Single();
        var printed = FolioDrawingBuilder.Build(folio, es, Symbols(), inputs).Items.OfType<DrawText>().Select(t => t.Text).Where(t => t.EndsWith(" %")).ToList();
        printed.Should().Equal(screen);
        screen.Should().Be(LayoutText.Fixed(fill.Of(duct.Id)!.Ratio * 100, 1) + " %");
        FolioDrawingBuilder.Build(folio, es, Symbols(), inputs with { DuctFill = null }).Items.OfType<DrawText>().Should().NotContain(t => t.Text.EndsWith(" %"));
    }
}
