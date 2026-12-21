using FluentAssertions;
using LammeCAD.Domain.Geometry;
using Xunit;

namespace LammeCAD.Domain.Tests;

public class OrthoRouterTests
{
    private static void Orthogonal(IReadOnlyList<Point2> pts)
    {
        for (int i = 1; i < pts.Count; i++)
            (Math.Abs(pts[i].X - pts[i - 1].X) < 1e-9 || Math.Abs(pts[i].Y - pts[i - 1].Y) < 1e-9).Should().BeTrue();
    }

    [Fact]
    public void Without_obstacles_the_route_is_a_single_l()
    {
        var (pts, routed) = OrthoRouter.Route(new Point2(0, 0), new Point2(20, 10), Array.Empty<Rect2>(), 5);
        routed.Should().BeTrue();
        pts.Should().HaveCount(3);
        pts[0].Should().Be(new Point2(0, 0));
        pts[^1].Should().Be(new Point2(20, 10));
        Orthogonal(pts);
    }

    [Fact]
    public void Aligned_points_give_a_straight_wire()
    {
        OrthoRouter.Route(new Point2(0, 0), new Point2(0, 30), Array.Empty<Rect2>(), 5).Points.Should().Equal(new Point2(0, 0), new Point2(0, 30));
    }

    [Fact]
    public void A_symbol_in_the_way_is_bypassed_by_the_shortest_clear_route()
    {
        var box = new Rect2(10, -5, 10, 10);   // en travers du trajet direct
        var (pts, routed) = OrthoRouter.Route(new Point2(0, 0), new Point2(30, 0), new[] { box }, 5);
        routed.Should().BeTrue();
        OrthoRouter.Clear(pts, new[] { box }).Should().BeTrue();
        Orthogonal(pts);
        pts[0].Should().Be(new Point2(0, 0));
        pts[^1].Should().Be(new Point2(30, 0));
        pts.Should().Contain(p => Math.Abs(p.Y) >= 5 - 1e-9, "le tracé passe au-dessus ou au-dessous du symbole");
        OrthoRouter.Cost(pts).Should().BeLessThan(30 + 10 + (4 * OrthoRouter.BendCost) + 1e-6, "contour au plus près (bord du symbole permis)");
    }

    [Fact]
    public void Running_along_an_edge_is_allowed_and_crossing_the_interior_is_not()
    {
        var box = new Rect2(0, 0, 10, 10);
        OrthoRouter.Clear(new[] { new Point2(0, -5), new Point2(0, 20) }, new[] { box }).Should().BeTrue();
        OrthoRouter.Clear(new[] { new Point2(5, -5), new Point2(5, 20) }, new[] { box }).Should().BeFalse();
    }

    [Fact]
    public void An_enclosed_target_falls_back_to_the_plain_l_and_says_so()
    {
        var walls = new[] { new Rect2(40, -100, 2, 200) };   // mur infranchissable dans la portée
        var (pts, routed) = OrthoRouter.Route(new Point2(0, 0), new Point2(60, 0), new[] { new Rect2(-200, -200, 400, 190), new Rect2(-200, 10, 400, 190), walls[0] }, 5);
        routed.Should().BeFalse();
        pts.Should().Equal(new Point2(0, 0), new Point2(60, 0));
    }
}
