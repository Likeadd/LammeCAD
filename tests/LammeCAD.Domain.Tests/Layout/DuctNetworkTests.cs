using FluentAssertions;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Layout;
using Xunit;

namespace LammeCAD.Domain.Tests.Layout;

/// <summary>Plus court chemin d'un fil dans le réseau de goulottes (axes, jonctions en té, entrées perpendiculaires), test doré calculé à la main.</summary>
public class DuctNetworkTests
{
    private static (LayoutItem Item, Rect2 Rect) Duct(double x, double y, double w, double h) =>
        (new LayoutItem { Id = EntityId.New(), EnclosureId = EntityId.New(), Kind = LayoutItemKind.Duct, Size = new Dimensions(w, h, 60) }, new Rect2(x, y, w, h));

    // H : (0 ; 0) 400 × 40, axe y = 20 ; V : (360 ; 40) 40 × 400, axe x = 380, posée sous H (té)
    private static readonly (LayoutItem Item, Rect2 Rect) H = Duct(0, 0, 400, 40), V = Duct(360, 40, 40, 400);

    [Fact]
    public void Golden_L_shaped_network_computed_by_hand()
    {
        var p = DuctNetwork.Route(new[] { H, V }, new Point2(100, 100), new Point2(300, 300))!;

        // A (100 ; 100) → axe H (100 ; 20) : 80 ; le long de H jusqu'au té (380 ; 20) : 280 ; descente dans V jusqu'à (380 ; 300) : 280 ; sortie vers B : 80
        p.Length.Should().Be(720);
        p.Points.Should().Equal(new Point2(100, 100), new Point2(100, 20), new Point2(380, 20), new Point2(380, 300), new Point2(300, 300));
        p.Ducts.Should().Equal(H.Item.Id, V.Item.Id);
    }

    [Fact]
    public void Two_ends_near_the_same_duct_go_along_it_only()
    {
        var p = DuctNetwork.Route(new[] { H, V }, new Point2(50, 80), new Point2(250, 70))!;
        p.Length.Should().Be(60 + 200 + 50);
        p.Ducts.Should().Equal(H.Item.Id);
    }

    [Fact]
    public void Unconnected_ducts_or_no_duct_give_no_path()
    {
        var far = Duct(0, 600, 400, 40);
        DuctNetwork.Route(new[] { H, far }, new Point2(100, 100), new Point2(100, 560)).Should().BeNull("H et la goulotte basse ne se touchent pas");
        DuctNetwork.Route(Array.Empty<(LayoutItem, Rect2)>(), new Point2(0, 0), new Point2(1, 1)).Should().BeNull();
    }

    [Fact]
    public void Ducts_laid_end_to_end_within_the_tolerance_are_joined()
    {
        var left = Duct(0, 0, 200, 40);
        var right = Duct(201.5, 0, 200, 40);
        var p = DuctNetwork.Route(new[] { left, right }, new Point2(50, 80), new Point2(350, 80))!;
        p.Ducts.Should().Equal(left.Item.Id, right.Item.Id);
        p.Length.Should().Be(60 + 300 + 60, "jonction bout à bout : 1,5 mm d'interstice compté sur l'axe");
    }
}
