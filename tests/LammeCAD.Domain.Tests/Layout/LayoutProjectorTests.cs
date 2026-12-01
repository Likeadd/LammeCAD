using FluentAssertions;
using FsCheck;
using FsCheck.Xunit;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Layout;
using Xunit;
using static LammeCAD.TestSupport.LayoutKit;
using Random = System.Random;

namespace LammeCAD.Domain.Tests.Layout;

/// <summary>T6 : projection d'une face sur un folio (primitives transitoires, zones de sélection, cotes recalculées).</summary>
public class LayoutProjectorTests
{
    private static LayoutContext Ctx(IEnumerable<Entity> es) => LayoutScenario.Ctx(es);

    [Property(MaxTest = 200)]
    public Property ToFace_inverts_ToPaper(DoNotSize<int> graine)
    {
        var r = new Random(graine.Item);
        var v = new LayoutView { Id = Id(1), FolioId = Id(2), EnclosureId = Id(3), ScaleDenominator = new[] { 1, 2, 5, 10, 20, 25, 50 }[r.Next(7)], Origin = new Point2(r.NextDouble() * 400, r.NextDouble() * 300) };
        var p = new Point2((r.NextDouble() - 0.5) * 2e5, (r.NextDouble() - 0.5) * 2e5);
        var back = LayoutProjector.ToFace(v, LayoutProjector.ToPaper(v, p));
        return (Math.Abs(back.X - p.X) < 1e-9 && Math.Abs(back.Y - p.Y) < 1e-9).Label($"graine {graine.Item}");
    }

    [Fact]
    public void Paper_is_origin_plus_face_over_n()
    {
        var v = View(4, Cabinet(), Id(900), LayoutFace.MountingPlate, 5, 20, 30);
        LayoutProjector.ToPaper(v, new Point2(100, 50)).Should().Be(new Point2(40, 40));
        LayoutProjector.ToFace(v, new Point2(40, 40)).Should().Be(new Point2(100, 50));
    }

    [Fact]
    public void Primitives_are_transient_derived_and_on_the_view_folio_and_layer()
    {
        var (es, enc, _, folio) = G2();
        var view = View(500, enc, folio.Id, LayoutFace.MountingPlate, 5, 20, 20);
        es.Add(view);
        var ctx = Ctx(es);
        var scene = LayoutProjector.Project(view, ctx);
        scene.Primitives.Should().OnlyContain(p => p.FolioId == folio.Id && p.Layer == LayoutProjector.Layer && (p is GraphicShape || p is TextItem));
        scene.Primitives.Select(p => p.Id).Distinct().Should().HaveCount(scene.Primitives.Count);
        es.Select(e => e.Id).Intersect(scene.Primitives.Select(p => p.Id)).Should().BeEmpty("jamais ajoutées au document");
        LayoutProjector.Project(view, ctx).Should().Be(scene, "déterministe");
        scene.Primitives.Select(p => p.ZOrder).Should().BeInAscendingOrder();
    }

    [Fact]
    public void Face_outline_overall_dimensions_and_hits()
    {
        var (es, enc, _, folio) = G2();
        var view = View(500, enc, folio.Id, LayoutFace.MountingPlate, 5, 20, 20);
        es.Add(view);
        var scene = LayoutProjector.Project(view, Ctx(es));
        var face = scene.Primitives.OfType<GraphicShape>().First();
        face.Kind.Should().Be(ShapeKind.Rect);
        face.Stroke.Width.Should().Be(0.5);
        face.Points.Should().Equal(new Point2(20, 20), new Point2(20 + 110, 20 + 150));   // plaque 550 × 750 à 1:5
        var texts = scene.Primitives.OfType<TextItem>().Select(t => t.Text).ToList();
        texts.Should().Contain("550").And.Contain("750");
        scene.Hits.Should().Contain(new LayoutHit(view.Id, new Rect2(20, 20, 110, 150)));
        scene.Hits.Select(h => h.Source).Should().Contain(new[] { Id(100), Id(11), Id(18) });
        scene.Hits.Single(h => h.Source == Id(11)).PaperBounds.Should().Be(new Rect2(20 + (512 / 5.0), 20 + 60, 10, 10));
    }

    [Fact]
    public void Dimension_values_are_recomputed_with_comma_and_thousands()
    {
        var (es, enc, _, folio) = G2();
        var view = View(500, enc, folio.Id, LayoutFace.Front, 10);
        es.Add(view);
        es.Add(new LayoutDimension { Id = Id(600), EnclosureId = enc.Id, Face = LayoutFace.Front, Start = new Point2(0, 10), End = new Point2(1234, 10) });
        es.Add(new LayoutDimension { Id = Id(601), EnclosureId = enc.Id, Face = LayoutFace.Front, Start = new Point2(5, 20), End = new Point2(5, 32.5), Offset = -5 });
        es.Add(new LayoutDimension { Id = Id(602), EnclosureId = enc.Id, Face = LayoutFace.MountingPlate, Start = new Point2(0, 0), End = new Point2(77, 0) });
        var scene = LayoutProjector.Project(view, Ctx(es));
        var texts = scene.Primitives.OfType<TextItem>().Select(t => t.Text).ToList();
        texts.Should().Contain("1 234").And.Contain("12,5").And.Contain("600").And.Contain("800");
        texts.Should().NotContain("77", "une cote d'une autre face n'est pas projetée");
        scene.Hits.Select(h => h.Source).Should().Contain(new[] { Id(600), Id(601) }).And.NotContain(Id(602));
    }

    [Fact]
    public void Rails_are_hatched_ducts_are_combed_and_labels_fit_or_are_omitted()
    {
        var enc = Cabinet();
        var folio = new Folio { Id = Id(900) };
        var rail = RailItem(5, enc, 0, 0, 200, label: "R1");
        var duct = Item(6, enc, LayoutItemKind.Duct, null, 0, 100, new Dimensions(100, 40, 60), label: "G1");
        var c = Comp(10, "K12345678901234567890", Contactor);
        var big = Item(7, enc, LayoutItemKind.Device, c.Id, 0, 200, new Dimensions(12, 40, 10));
        var c2 = Comp(11, "K1", Contactor);
        var small = Item(8, enc, LayoutItemKind.Device, c2.Id, 100, 200, new Dimensions(2, 2, 10));
        var view = View(9, enc, folio.Id, LayoutFace.MountingPlate, 1, 0, 0);
        var scene = LayoutProjector.Project(view, Ctx(new Entity[] { enc, folio, rail, duct, c, big, c2, small, view }));
        scene.Primitives.OfType<GraphicShape>().Count(s => s.Stroke.Width == 0.18 && s.Points.Count == 2 && s.Id != default).Should().BeGreaterThan(10, "hachures et dents");
        var texts = scene.Primitives.OfType<TextItem>().Select(t => t.Text).ToList();
        texts.Should().Contain("R1").And.Contain("G1");
        texts.Should().NotContain("K12345678901234567890", "le repère ne tient pas dans l'emprise");
        texts.Should().NotContain("K1", "emprise de 2 mm : omis");
        scene.Primitives.OfType<TextItem>().Single(t => t.Text == "R1").Height.Should().BeInRange(1.8, 3.5);
    }

    [Fact]
    public void Unknown_size_is_a_dashed_20_mm_square_with_a_question_mark_and_never_data()
    {
        var enc = Cabinet();
        var folio = new Folio { Id = Id(900) };
        var c = Comp(10, "K1", NoSize);
        var it = Item(20, enc, LayoutItemKind.Device, c.Id, 100, 100);
        var view = View(9, enc, folio.Id, LayoutFace.MountingPlate, 5, 0, 0);
        var scene = LayoutProjector.Project(view, Ctx(new Entity[] { enc, folio, c, it, view }));
        var box = scene.Primitives.OfType<GraphicShape>().Single(s => s.Stroke.Dash == DashStyle.Dash);
        box.Points.Should().Equal(new Point2(20, 20), new Point2(24, 24));
        scene.Primitives.OfType<TextItem>().Should().Contain(t => t.Text == "?");
        scene.Hits.Single(h => h.Source == it.Id).PaperBounds.Should().Be(new Rect2(20, 20, 4, 4));
        it.Size.Should().BeNull();
    }

    [Fact]
    public void Faulty_items_use_the_issue_color_only_when_a_report_is_given()
    {
        var (es, enc, _, folio) = G2();
        var view = View(500, enc, folio.Id, LayoutFace.MountingPlate, 5);
        es.Add(view);
        var ctx = Ctx(es);
        var report = LayoutChecker.Check(ctx);
        bool Faulty(LayoutScene s, EntityId id)
        {
            var b = s.Hits.Single(h => h.Source == id).PaperBounds;
            return s.Primitives.OfType<GraphicShape>().First(g => g.Kind == ShapeKind.Rect && g.Points[0] == new Point2(b.X, b.Y) && g.Points[1] == new Point2(b.Right, b.Bottom)).Stroke.Color == LayoutProjector.IssueColor;
        }
        var with = LayoutProjector.Project(view, ctx, report);
        var without = LayoutProjector.Project(view, ctx);
        foreach (var bad in new[] { Id(11), Id(12), Id(13), Id(14), Id(15), Id(16) }) Faulty(with, bad).Should().BeTrue();
        foreach (var good in new[] { Id(17), Id(100) }) Faulty(with, good).Should().BeFalse();
        Faulty(without, Id(11)).Should().BeFalse();
    }


    [Fact]
    public void Invariant_3_changing_the_target_changes_the_projection_without_touching_any_item()
    {
        var (es, enc, _, folio) = G2();
        var view = View(500, enc, folio.Id, LayoutFace.MountingPlate, 5);
        es.Add(view);
        var items = es.OfType<LayoutItem>().ToList();
        var before = LayoutProjector.Project(view, Ctx(es));
        var renamed = es.Select(e => e is Component c && c.Tag == "Q1" ? c with { Tag = "K99" } : e).ToList();
        var after = LayoutProjector.Project(view, Ctx(renamed));
        before.Should().NotBe(after);
        after.Primitives.OfType<TextItem>().Select(t => t.Text).Should().Contain("K99").And.NotContain("Q1");
        renamed.OfType<LayoutItem>().Should().Equal(items);
    }

    [Fact]
    public void Missing_or_invalid_enclosure_or_view_gives_an_empty_scene()
    {
        var folio = new Folio { Id = Id(900) };
        var enc = Cabinet();
        var orphan = View(9, enc, folio.Id);
        LayoutProjector.Project(orphan, Ctx(new Entity[] { folio, orphan })).Primitives.Should().BeEmpty();
        var bad = enc with { Width = -1 };
        LayoutProjector.Project(orphan, Ctx(new Entity[] { folio, bad, orphan })).Primitives.Should().BeEmpty();
        LayoutProjector.Project(orphan with { ScaleDenominator = 3 }, Ctx(new Entity[] { folio, enc, orphan })).Primitives.Should().BeEmpty();
    }

    [Fact]
    public void Two_views_of_the_same_face_on_two_folios_share_the_placements()
    {
        var (es, enc, _, folio) = G2();
        var f2 = new Folio { Id = Id(910), Number = 2, Kind = FolioKind.Layout };
        var v1 = View(500, enc, folio.Id, LayoutFace.MountingPlate, 5);
        var v2 = View(501, enc, f2.Id, LayoutFace.MountingPlate, 10, 50, 50);
        es.AddRange(new Entity[] { f2, v1, v2 });
        var ctx = Ctx(es);
        var s1 = LayoutProjector.Project(v1, ctx);
        var s2 = LayoutProjector.Project(v2, ctx);
        s1.Hits.Select(h => h.Source).Where(i => i != v1.Id).Should().BeEquivalentTo(s2.Hits.Select(h => h.Source).Where(i => i != v2.Id));
        s2.Primitives.Should().OnlyContain(p => p.FolioId == f2.Id);
    }
}
