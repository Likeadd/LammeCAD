using FluentAssertions;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using Xunit;

namespace LammeCAD.Domain.Tests;

public class EntityTests
{
    private static readonly EntityId F = EntityId.New();

    public static IEnumerable<object[]> Samples() => new[]
    {
        new object[] { new ProjectInfo { Id = EntityId.New(), Name = "Poste", Settings = new ValueMap(new Dictionary<string, string> { ["b"] = "2", ["a"] = "1" }) } },
        new object[] { new Folio { Id = F, Name = "F1", Number = 3, Kind = FolioKind.Terminal, Width = 297, Height = 210 } },
        new object[] { new GraphicShape { Id = EntityId.New(), FolioId = F, Kind = ShapeKind.Polyline, Points = ValueList.Of(new Point2(0, 0), new Point2(10, 5.5), new Point2(20, 5.5)), Stroke = new Stroke(0.5, 0xFF112233, DashStyle.Dash), ZOrder = 4 } },
        new object[] { new GraphicShape { Id = EntityId.New(), FolioId = F, Kind = ShapeKind.Arc, Points = ValueList.Of(new Point2(3, 4)), Radius = 7, StartAngle = 15, SweepAngle = -90 } },
        new object[] { new TextItem { Id = EntityId.New(), FolioId = F, Position = new Point2(1, 2), Text = "Départ moteur é€", Height = 4, Angle = 90, Anchor = TextAnchor.Center } },
        new object[] { new SymbolInstance { Id = EntityId.New(), FolioId = F, SymbolKey = "iec.contact.no", Position = new Point2(50, 60), Rotation = Rotation90.R270, Mirror = true, Tag = "K1", ComponentId = EntityId.New(), Attributes = new ValueMap(new Dictionary<string, string> { ["x"] = "y" }) } },
        new object[] { new Wire { Id = EntityId.New(), FolioId = F, Points = ValueList.Of(new Point2(0, 0), new Point2(0, 10), new Point2(30, 10)), Number = "12", NumberLocked = true } },
        new object[] { new Component { Id = EntityId.New(), Tag = "KM1", FunctionCode = "K", ArticleRef = "ABC-123" } },
    };

    [Theory]
    [MemberData(nameof(Samples))]
    public void Json_round_trip_is_lossless_and_structurally_equal(Entity e)
    {
        var json = DomainJson.Serialize(e);
        var back = DomainJson.Deserialize(json);
        back.GetType().Should().Be(e.GetType());
        back.Should().Be(e);                       // égalité structurelle (ValueList / ValueMap compris)
        DomainJson.Serialize(back).Should().Be(json);
    }

    [Fact]
    public void ValueList_and_ValueMap_have_structural_equality()
    {
        ValueList.Of(1, 2, 3).Equals(ValueList.Of(1, 2, 3)).Should().BeTrue();
        ValueList.Of(1, 2, 3).Equals(ValueList.Of(1, 2)).Should().BeFalse();
        ValueList<int>.Empty.Equals(default(ValueList<int>)).Should().BeTrue();
        ValueList.Of(1, 2, 3).GetHashCode().Should().Be(ValueList.Of(1, 2, 3).GetHashCode());
        var m1 = new ValueMap(new Dictionary<string, string> { ["a"] = "1" });
        m1.Equals(new ValueMap(new Dictionary<string, string> { ["a"] = "1" })).Should().BeTrue();
        m1.Equals(new ValueMap(new Dictionary<string, string> { ["a"] = "2" })).Should().BeFalse();
        ValueMap.Empty.Equals(default(ValueMap)).Should().BeTrue();
    }

    [Theory]
    [InlineData(0, 0, 0, 0)]
    [InlineData(3, 5, 0, 0)]
    public void Wire_orthogonality_detects_diagonals(double x1, double y1, double x2, double y2)
    {
        var ok = Wire.IsOrthogonal(new[] { new Point2(x1, y1), new Point2(x1, y1 + 10), new Point2(x1 + 10, y1 + 10) });
        ok.Should().BeTrue();
        Wire.IsOrthogonal(new[] { new Point2(0, 0), new Point2(5, 5) }).Should().BeFalse();
        Wire.IsOrthogonal(new[] { new Point2(0, 0) }).Should().BeFalse();
        _ = (x2, y2);
    }
}

public class GeometryTests
{
    [Theory]
    [InlineData(Rotation90.R0, 10, 0, 110, 50)]
    [InlineData(Rotation90.R90, 10, 0, 100, 60)]
    [InlineData(Rotation90.R180, 10, 0, 90, 50)]
    [InlineData(Rotation90.R270, 10, 0, 100, 40)]
    public void Transform_rotates_clockwise_on_screen(Rotation90 r, double lx, double ly, double ex, double ey)
    {
        var p = new Transform2(new Point2(100, 50), r).Apply(new Point2(lx, ly));
        p.X.Should().BeApproximately(ex, 1e-9);
        p.Y.Should().BeApproximately(ey, 1e-9);
    }

    [Fact]
    public void Mirror_flips_x_before_rotation()
    {
        new Transform2(new Point2(0, 0), Rotation90.R0, true).Apply(new Point2(4, 2)).Should().Be(new Point2(-4, 2));
    }

    [Fact]
    public void Arc_sweep_membership_handles_wraparound_and_negative_sweeps()
    {
        EntityGeometry.InSweep(350, 340, 40).Should().BeTrue();
        EntityGeometry.InSweep(10, 340, 40).Should().BeTrue();
        EntityGeometry.InSweep(100, 340, 40).Should().BeFalse();
        EntityGeometry.InSweep(-10, 0, -90).Should().BeTrue();
        EntityGeometry.InSweep(45, 0, -90).Should().BeFalse();
    }

    [Fact]
    public void Distance_to_shapes()
    {
        var f = EntityId.New();
        var circle = new GraphicShape { Id = EntityId.New(), FolioId = f, Kind = ShapeKind.Circle, Points = ValueList.Of(new Point2(0, 0)), Radius = 10 };
        EntityGeometry.Distance(circle, new Point2(13, 0)).Should().BeApproximately(3, 1e-9);
        var rect = new GraphicShape { Id = EntityId.New(), FolioId = f, Kind = ShapeKind.Rect, Points = ValueList.Of(new Point2(0, 0), new Point2(10, 10)) };
        EntityGeometry.Distance(rect, new Point2(5, 5)).Should().BeApproximately(5, 1e-9);   // non plein : distance au bord
        EntityGeometry.Distance(rect with { Filled = true }, new Point2(5, 5)).Should().Be(0);
    }
}

public class QuadTreeTests
{
    [Fact]
    public void Query_matches_brute_force_after_random_inserts_moves_and_removals()
    {
        var rnd = new Random(42);
        var tree = new QuadTree<int>(new Rect2(0, 0, 1000, 1000));
        var truth = new Dictionary<int, Rect2>();
        for (int step = 0; step < 4000; step++)
        {
            int id = rnd.Next(600);
            if (rnd.Next(5) == 0) { tree.Remove(id); truth.Remove(id); continue; }
            var r = new Rect2(rnd.NextDouble() * 1100 - 50, rnd.NextDouble() * 1100 - 50, rnd.NextDouble() * (rnd.Next(10) == 0 ? 400 : 20), rnd.NextDouble() * 20);
            tree.Insert(id, r); truth[id] = r;
        }
        tree.Count.Should().Be(truth.Count);
        for (int q = 0; q < 200; q++)
        {
            var area = new Rect2(rnd.NextDouble() * 1000, rnd.NextDouble() * 1000, rnd.NextDouble() * 200, rnd.NextDouble() * 200);
            var expected = truth.Where(kv => kv.Value.Intersects(area)).Select(kv => kv.Key).OrderBy(x => x).ToList();
            tree.Query(area).OrderBy(x => x).Should().Equal(expected);
        }
    }

    /// <summary>P11 L1 : requête multi-zones = union des requêtes, sans doublon, dans l'ordre relatif de la requête simple (tri stable du rendu).</summary>
    [Fact]
    public void Multi_area_query_is_the_union_in_single_query_order()
    {
        var rnd = new Random(3);
        var tree = new QuadTree<int>(new Rect2(0, 0, 420, 297));
        for (int i = 0; i < 3000; i++) tree.Insert(i, new Rect2(rnd.NextDouble() * 400, rnd.NextDouble() * 280, rnd.NextDouble() * 15, rnd.NextDouble() * 15));
        var all = tree.Query(new Rect2(-10, -10, 500, 400)).ToList();
        var rank = all.Select((k, i) => (k, i)).ToDictionary(p => p.k, p => p.i);
        for (int q = 0; q < 50; q++)
        {
            var areas = Enumerable.Range(0, 1 + rnd.Next(3)).Select(_ => new Rect2(rnd.NextDouble() * 400, rnd.NextDouble() * 280, rnd.NextDouble() * 80, rnd.NextDouble() * 80)).ToList();
            var got = tree.Query(areas).ToList();
            got.Should().OnlyHaveUniqueItems();
            got.OrderBy(k => k).Should().Equal(areas.SelectMany(a => tree.Query(a)).Distinct().OrderBy(k => k));
            got.Select(k => rank[k]).Should().BeInAscendingOrder("même ordre de parcours que la requête simple");
        }
        tree.Query(new[] { Rect2.Empty }).Should().BeEmpty();
        tree.Query(Array.Empty<Rect2>()).Should().BeEmpty();
    }

    [Fact]
    public void Performance_25000_items_query_is_fast()
    {
        var rnd = new Random(1);
        var tree = new QuadTree<int>(new Rect2(0, 0, 420, 297));
        for (int i = 0; i < 25000; i++) tree.Insert(i, new Rect2(rnd.NextDouble() * 400, rnd.NextDouble() * 280, rnd.NextDouble() * 15, rnd.NextDouble() * 15));
        var points = Enumerable.Range(0, 1000).Select(_ => new Point2(rnd.NextDouble() * 420, rnd.NextDouble() * 297)).ToList();
        int total = 0;
        long best = long.MaxValue;
        for (int run = 0; run < 3; run++)   // meilleur de 3 : insensible à une pause de la machine pendant la suite parallèle
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            total = 0;
            foreach (var p in points) total += tree.Query(p, 1).Count();
            sw.Stop();
            best = Math.Min(best, sw.ElapsedMilliseconds);
        }
        total.Should().BeGreaterThan(0);
        best.Should().BeLessThan(500, "1000 requêtes de hit-test sur 25 000 éléments doivent rester très rapides");
    }
}
