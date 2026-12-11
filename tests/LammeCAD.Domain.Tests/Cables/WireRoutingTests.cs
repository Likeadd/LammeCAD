using FluentAssertions;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Cables;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Layout;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Symbols;
using LammeCAD.Domain.Terminals;
using LammeCAD.TestSupport;
using Xunit;

namespace LammeCAD.Domain.Tests.Cables;

/// <summary>Routage des fils du schéma dans les goulottes de la plaque (même scène que <see cref="WireLengthsTests"/>).</summary>
public class WireRoutingTests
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

    private static Wire W(int id, params (double X, double Y)[] p) => new() { Id = I(id), FolioId = Folio, Points = p.Select(q => new Point2(q.X, q.Y)).ToValueList() };

    /// <summary>K1 centre (120 ; 140), K2 (225 ; 140), K3 (220 ; 330), K4 non placé ; K1:2–K2:2, K2:1–K3:1, K3:2–K4:2.</summary>
    private static WireRouteReport Run(bool duct)
    {
        var enc = LayoutKit.Cabinet();
        var es = new List<Entity> { new ProjectInfo { Id = I(900) }, new Folio { Id = Folio, Number = 1 }, enc };
        for (int k = 1; k <= 4; k++)
        {
            es.Add(new Component { Id = I(1000 + k), Tag = "K" + k });
            es.Add(new SymbolInstance { Id = I(10 + k), FolioId = Folio, SymbolKey = "d", Position = new Point2(50 * k, 50), ComponentId = I(1000 + k), Tag = "K" + k });
        }
        es.Add(W(21, (50, 55), (50, 70), (100, 70), (100, 55)));
        es.Add(W(22, (100, 45), (100, 30), (150, 30), (150, 45)));
        es.Add(W(23, (150, 55), (150, 70), (200, 70), (200, 55)));
        es.Add(LayoutKit.Item(31, enc, LayoutItemKind.Device, I(1001), 100, 100, new Dimensions(40, 80, 50)));
        es.Add(LayoutKit.Item(32, enc, LayoutItemKind.Device, I(1002), 200, 100, new Dimensions(50, 80, 50)));
        es.Add(LayoutKit.Item(33, enc, LayoutItemKind.Device, I(1003), 200, 300, new Dimensions(40, 60, 50)));
        // goulotte horizontale au-dessus des appareils : (80 ; 40) 200 × 40, axe y = 60
        if (duct) es.Add(LayoutKit.Item(50, enc, LayoutItemKind.Duct, null, 80, 40, new Dimensions(200, 40, 60)));
        var symbols = Symbols();
        var pot = new PotentialEngine(symbols).Compute(es.OfType<FolioEntity>());
        return WireRouting.Compute(LayoutContext.Create(es, symbols, new InMemoryArticleCatalog()), ConnectionLists.Build(es, symbols, pot));
    }

    [Fact]
    public void Golden_wires_go_up_into_the_duct_along_it_and_down_computed_by_hand()
    {
        var r = Run(duct: true);
        r.Skipped.Should().Be(1, "K4 n'est pas placé");
        r.Routes.Select(x => (x.From, x.To, x.Length, x.Status)).Should().Equal(
            ("K1:2", "K2:2", 265.0, WireRouteStatus.Routed),     // 80 montée + 105 dans la goulotte + 80 descente
            ("K2:1", "K3:1", 355.0, WireRouteStatus.Routed));    // 80 + 5 + 270
        r.Routes[0].Path.Should().Equal(new Point2(120, 140), new Point2(120, 60), new Point2(225, 60), new Point2(225, 140));
        r.Routes.Should().OnlyContain(x => x.Ducts.SequenceEqual(new[] { I(50) }));
        r.LoadByDuct().Should().Equal(new Dictionary<EntityId, int> { [I(50)] = 2 });
    }

    [Fact]
    public void Without_duct_the_path_is_the_direct_L_and_flagged()
    {
        var r = Run(duct: false);
        r.Routes.Should().OnlyContain(x => x.Status == WireRouteStatus.NoDuct && x.Ducts.Count == 0);
        r.Routes[0].Length.Should().Be(105);
    }

    [Fact]
    public void Routes_are_drawn_on_the_plate_view_only_when_given()
    {
        var r = Run(duct: true);
        var enc = LayoutKit.Cabinet();
        var view = LayoutKit.View(60, enc, Folio);
        var ctx = LayoutContext.Create(new Entity[] { enc, view }, Symbols(), new InMemoryArticleCatalog());
        int Lines(WireRouteReport? routes) => LayoutProjector.Project(view, ctx, null, null, routes).Primitives.OfType<GraphicShape>().Count(s => s.Stroke.Color == LayoutProjector.RouteColor);
        Lines(null).Should().Be(0);
        Lines(r).Should().Be(2);
    }
}
