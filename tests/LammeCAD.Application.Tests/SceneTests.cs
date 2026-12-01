using FluentAssertions;
using LammeCAD.Application.Tools;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Symbols;
using Xunit;

namespace LammeCAD.Application.Tests;

public class SceneTests
{
    private static readonly Rect2 Everything = new(-90, -90, 700, 600);

    private static void AssertIndexMatchesBruteForce(TestEnv t)
    {
        var expected = t.Doc.EntitiesOf(t.Folio)
            .Where(e => EntityGeometry.Bounds(e, t.Catalog) is { IsEmpty: false } b && b.Intersects(Everything))
            .Select(e => e.Id).OrderBy(i => i.Value).ToList();
        t.Index.Query(t.Folio, Everything).OrderBy(i => i.Value).Should().Equal(expected);
        foreach (var e in t.Doc.EntitiesOf(t.Folio))
            t.Index.BoundsOf(e.Id).Should().Be(EntityGeometry.Bounds(e, t.Catalog));
        foreach (var r in new[] { new Rect2(0, 0, 50, 50), new Rect2(95, 95, 20, 20), new Rect2(300, 200, 100, 80) })
        {
            var exp = t.Doc.EntitiesOf(t.Folio).Where(e => EntityGeometry.Bounds(e, t.Catalog).Intersects(r)).Select(e => e.Id).OrderBy(i => i.Value);
            t.Index.Query(t.Folio, r).OrderBy(i => i.Value).Should().Equal(exp);
        }
    }

    [Fact]
    public void Index_stays_consistent_after_add_update_remove_undo_redo()
    {
        var t = new TestEnv();
        var l1 = t.Line(0, 0, 40, 0);
        var s = t.Sym(100, 100);
        var w = t.Wire(1, (300, 200), (350, 200), (350, 250));
        AssertIndexMatchesBruteForce(t);

        using (var tx = t.Doc.Begin("move")) { tx.Update(l1 with { Points = ValueList.Of(new Point2(200, 10), new Point2(260, 10)) }); tx.Update(s with { Rotation = Rotation90.R90, Position = new Point2(20, 20) }); tx.Commit(); }
        AssertIndexMatchesBruteForce(t);
        using (var tx = t.Doc.Begin("del")) { tx.Remove(w.Id); tx.Commit(); }
        AssertIndexMatchesBruteForce(t);
        t.Index.Query(t.Folio, Everything).Should().NotContain(w.Id);

        t.Doc.Undo(); AssertIndexMatchesBruteForce(t);
        t.Index.Query(t.Folio, Everything).Should().Contain(w.Id);
        t.Doc.Undo(); AssertIndexMatchesBruteForce(t);
        t.Doc.Redo(); AssertIndexMatchesBruteForce(t);
        t.Doc.Redo(); AssertIndexMatchesBruteForce(t);
        t.Doc.Undo(); t.Doc.Undo(); t.Doc.Undo(); t.Doc.Undo(); t.Doc.Undo();
        AssertIndexMatchesBruteForce(t);
        t.Index.Query(t.Folio, Everything).Should().BeEmpty();
    }

    [Fact]
    public void Index_follows_catalog_change_and_load()
    {
        var t = new TestEnv();
        var s = t.Sym(100, 100);
        var before = t.Index.BoundsOf(s.Id);
        t.Index.SetCatalog(new InMemorySymbolCatalog());   // symbole inconnu : boîte 10x10 par défaut
        t.Index.BoundsOf(s.Id).Should().NotBe(before);
        t.Index.SetCatalog(t.Catalog);
        t.Index.BoundsOf(s.Id).Should().Be(before);
        t.Doc.Load(new Entity[] { new Folio { Id = t.Folio, Name = "F" } });
        t.Index.Query(t.Folio, Everything).Should().BeEmpty();
    }

    [Fact]
    public void HitTest_respects_distance_and_tolerance()
    {
        var t = new TestEnv();
        var l = t.Line(0, 0, 100, 0);
        t.Index.HitTest(t.Folio, new Point2(50, 1.5), 2).Should().Be(l.Id);
        t.Index.HitTest(t.Folio, new Point2(50, 3), 2).Should().BeNull();
        t.Index.HitTest(t.Folio, new Point2(101, 0), 2).Should().Be(l.Id);
        t.Index.HitTest(t.Folio, new Point2(150, 0), 2).Should().BeNull();
    }

    [Fact]
    public void HitTest_prefers_nearest_then_highest_z()
    {
        var t = new TestEnv();
        var low = t.Line(0, 0, 100, 0, z: 1);
        var high = t.Line(0, 0, 100, 0, z: 5);
        t.Index.HitTest(t.Folio, new Point2(50, 0), 2).Should().Be(high.Id);
        var near = t.Line(0, 1, 100, 1, z: 0);
        t.Index.HitTest(t.Folio, new Point2(50, 0.9), 2).Should().Be(near.Id, "la distance prime sur le Z");
        low.Id.Should().NotBe(high.Id);
    }

    [Fact]
    public void InRect_window_needs_full_containment_capture_needs_contact()
    {
        var t = new TestEnv();
        var inside = t.Line(10, 10, 20, 10);
        var straddle = t.Line(40, 10, 80, 10);
        var outside = t.Line(200, 200, 210, 200);
        var rect = new Rect2(0, 0, 50, 50);
        t.Index.InRect(t.Folio, rect, crossing: false).Should().BeEquivalentTo(new[] { inside.Id });
        t.Index.InRect(t.Folio, rect, crossing: true).Should().BeEquivalentTo(new[] { inside.Id, straddle.Id });
        t.Index.InRect(t.Folio, rect, true).Should().NotContain(outside.Id);
    }

    [Fact]
    public void Snapper_objects_beat_grid_and_fall_back_to_grid()
    {
        var t = new TestEnv();
        t.Line(13, 7, 63, 7);                                         // extrémités hors grille
        var s = t.Snapper.Snap(new Point2(13.5, 7.5), t.Folio);
        s.Kind.Should().Be(SnapKind.Endpoint);
        s.Point.Should().Be(new Point2(13, 7));
        var mid = t.Snapper.Snap(new Point2(38.4, 7.9), t.Folio);
        mid.Kind.Should().Be(SnapKind.Midpoint);
        mid.Point.Should().Be(new Point2(38, 7));
        var g = t.Snapper.Snap(new Point2(101.2, 52.6), t.Folio);
        g.Kind.Should().Be(SnapKind.Grid);
        g.Point.Should().Be(new Point2(100, 55));
        t.Snapper.ObjectSnapEnabled = false;
        t.Snapper.Snap(new Point2(13.5, 7.5), t.Folio).Kind.Should().Be(SnapKind.Grid);
        t.Snapper.GridEnabled = false;
        t.Snapper.Snap(new Point2(13.5, 7.5), t.Folio).Should().Be(new SnapResult(new Point2(13.5, 7.5), SnapKind.None));
    }

    [Fact]
    public void Snapper_excludes_given_entities()
    {
        var t = new TestEnv();
        var l = t.Line(13, 7, 63, 7);
        t.Snapper.Snap(new Point2(13.2, 7.2), t.Folio, new[] { l.Id }).Kind.Should().Be(SnapKind.Grid);
    }

    [Theory]
    [InlineData(Rotation90.R0, false, 100, 90, 105, 110)]
    [InlineData(Rotation90.R90, false, 110, 100, 90, 105)]
    [InlineData(Rotation90.R180, false, 100, 110, 95, 90)]
    [InlineData(Rotation90.R270, false, 90, 100, 110, 95)]
    [InlineData(Rotation90.R0, true, 100, 90, 95, 110)]
    [InlineData(Rotation90.R90, true, 110, 100, 90, 95)]
    public void Snapper_snaps_symbol_pins_with_rotation_and_mirror(Rotation90 rot, bool mirror, double ax, double ay, double bx, double by)
    {
        var t = new TestEnv();
        t.Sym(100, 100, rot, mirror);
        var a = t.Snapper.Snap(new Point2(ax + 0.5, ay - 0.5), t.Folio);
        a.Kind.Should().Be(SnapKind.Pin);
        a.Point.Should().Be(new Point2(ax, ay));
        var b = t.Snapper.Snap(new Point2(bx - 0.5, by + 0.5), t.Folio);
        b.Kind.Should().Be(SnapKind.Pin);
        b.Point.Should().Be(new Point2(bx, by));
    }

    [Fact]
    public void Snapper_snaps_symbol_center_and_wire_ends_only()
    {
        var t = new TestEnv();
        t.Sym(100, 100);
        t.Snapper.Snap(new Point2(100.5, 100.5), t.Folio).Kind.Should().Be(SnapKind.Center);
        t.Wire(0, (200, 50), (203, 50), (203, 80));
        t.Snapper.Snap(new Point2(203.4, 80.4), t.Folio).Should().Be(new SnapResult(new Point2(203, 80), SnapKind.Endpoint));
        t.Snapper.Snap(new Point2(203.4, 65), t.Folio).Kind.Should().Be(SnapKind.Grid);
    }

    [Fact]
    public void Selection_purges_removed_entities_and_clears_on_load()
    {
        var t = new TestEnv();
        var a = t.Line(0, 0, 10, 0);
        var b = t.Line(0, 5, 10, 5);
        t.Selection.Set(new[] { a.Id, b.Id });
        int events = 0;
        t.Selection.Changed += (_, _) => events++;
        using (var tx = t.Doc.Begin("del")) { tx.Remove(a.Id); tx.Commit(); }
        t.Selection.Ids.Should().BeEquivalentTo(new[] { b.Id });
        events.Should().Be(1);
        t.Doc.Undo();
        t.Selection.Count.Should().Be(1, "l'annulation ne ressuscite pas la sélection");
        t.Doc.Undo();   // retire b
        t.Selection.Count.Should().Be(0);
        t.Selection.Set(new[] { a.Id });
        t.Doc.Load(Array.Empty<Entity>());
        t.Selection.Count.Should().Be(0);
    }

    [Fact]
    public void Selection_set_add_toggle_clear_events()
    {
        var t = new TestEnv();
        var a = EntityId.New(); var b = EntityId.New();
        int n = 0;
        t.Selection.Changed += (_, _) => n++;
        t.Selection.Set(new[] { a }); t.Selection.Set(new[] { a }); n.Should().Be(1, "Set identique : pas d'événement");
        t.Selection.Add(new[] { a, b }); n.Should().Be(2);
        t.Selection.Add(new[] { a }); n.Should().Be(2);
        t.Selection.Toggle(a); t.Selection.Contains(a).Should().BeFalse();
        t.Selection.Clear(); t.Selection.Clear(); n.Should().Be(4);
    }
}
