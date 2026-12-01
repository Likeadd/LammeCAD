using FluentAssertions;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Layout;
using Xunit;
using static LammeCAD.TestSupport.LayoutKit;

namespace LammeCAD.Domain.Tests.Layout;

/// <summary>P23 : famille graphique, graphisme générique, encombrement inconnu, zones et nomenclature projetée sur le folio.</summary>
public class LayoutProDomainTests
{
    private static (List<Entity> Es, Enclosure Enc, Folio Folio, LayoutView View) Scene(params Entity[] more)
    {
        var enc = Cabinet();
        var folio = new Folio { Id = Id(900), Number = 1, Name = "Implantation", Kind = FolioKind.Layout };
        var view = View(500, enc, folio.Id, LayoutFace.MountingPlate, 5, 20, 20);
        var es = new List<Entity> { new ProjectInfo { Id = Id(901) }, folio, enc, view };
        es.AddRange(more);
        return (es, enc, folio, view);
    }

    private static LayoutContext Ctx(IEnumerable<Entity> es, params Article[] extra)
    {
        var catalog = ArticleCatalog();
        foreach (var a in extra) catalog.Upsert(a);
        return LayoutContext.Create(es, SymbolCatalog(), catalog);
    }

    [Theory]
    [InlineData("", "breaker", "Breaker")]
    [InlineData("Disjoncteur modulaire", "", "Breaker")]
    [InlineData("Contacteur de puissance", "", "Contactor")]
    [InlineData("Relais industriel", "", "Relay")]
    [InlineData("Bornes à vis", "", "TerminalBlock")]
    [InlineData("Alimentation 24 V", "", "PowerSupply")]
    [InlineData("Automate compact", "", "Plc")]
    [InlineData("", "power-supply", "PowerSupply")]
    [InlineData("Coffret", "", "Generic")]
    [InlineData("", "", "Generic")]
    public void Family_comes_from_the_layout_key_then_the_family_words(string family, string layoutKey, string expected)
    {
        var c = Comp(1, "Q1", "DEMO-X");
        var enc = Cabinet();
        var it = Dev(10, enc, c, 100, 100, null);
        var ctx = Ctx(new Entity[] { enc, c, it }, new Article { Reference = "DEMO-X", Family = family, LayoutKey = layoutKey, Size = new Dimensions(18, 90, 60) });
        LayoutGlyphs.FamilyOf(it, ctx).Should().Be(Enum.Parse<LayoutFamily>(expected));
    }

    [Fact]
    public void Strips_and_plcs_have_their_family_without_any_article()
    {
        var enc = Cabinet();
        var strip = new TerminalStrip { Id = Id(2000), Tag = "X1" };
        var sIt = Item(10, enc, LayoutItemKind.TerminalStrip, strip.Id, 10, 10);
        var plc = new PlcDevice { Id = Id(2001), Tag = "A1" };
        var pIt = Item(11, enc, LayoutItemKind.Plc, plc.Id, 10, 100);
        var ctx = Ctx(new Entity[] { enc, strip, plc, sIt, pIt });
        LayoutGlyphs.FamilyOf(sIt, ctx).Should().Be(LayoutFamily.TerminalBlock);
        LayoutGlyphs.FamilyOf(pIt, ctx).Should().Be(LayoutFamily.Plc);
    }

    [Fact]
    public void A_contactor_is_drawn_at_its_real_size_with_its_tag_inside_and_a_generic_glyph_of_simple_primitives()
    {
        var enc = Cabinet();
        var c = Comp(1, "K1", Contactor);
        var it = Dev(10, enc, c, 100, 100, null);
        var (es, _, _, view) = Scene(c, it);
        var scene = LayoutProjector.Project(view, Ctx(es));
        var box = scene.Primitives.OfType<GraphicShape>().Single(s => s.Kind == ShapeKind.Rect && s.Points[0] == new Point2(20 + (100 / 5.0), 20 + (100 / 5.0)));
        (box.Points[1].X - box.Points[0].X).Should().BeApproximately(45 / 5.0, 1e-9, "largeur de la fiche article");
        (box.Points[1].Y - box.Points[0].Y).Should().BeApproximately(80 / 5.0, 1e-9, "hauteur de la fiche article");
        scene.Primitives.OfType<TextItem>().Should().Contain(t => t.Text == "K1" && t.Anchor == TextAnchor.Center);
        scene.Primitives.OfType<GraphicShape>().Count(s => s.Kind == ShapeKind.Circle).Should().Be(6, "trois vis en haut et en bas");
        scene.Primitives.Select(p => p.Id).Distinct().Should().HaveCount(scene.Primitives.Count);
    }

    [Fact]
    public void An_unknown_size_is_a_dashed_marker_with_a_question_mark_and_the_tag_below_never_a_made_up_size()
    {
        var enc = Cabinet();
        var c = Comp(1, "K9", NoSize);
        var it = Dev(10, enc, c, 100, 100, null);
        var (es, _, _, view) = Scene(c, it);
        var ctx = Ctx(es);
        LayoutSizes.Resolve(it, ctx).IsKnown.Should().BeFalse();
        var scene = LayoutProjector.Project(view, ctx);
        scene.Primitives.OfType<GraphicShape>().Should().Contain(s => s.Stroke.Dash == DashStyle.Dash);
        scene.Primitives.OfType<TextItem>().Should().Contain(t => t.Text == "?").And.Contain(t => t.Text == "K9" && t.Anchor == TextAnchor.TopCenter);
        scene.Primitives.OfType<GraphicShape>().Should().NotContain(s => s.Kind == ShapeKind.Circle, "pas de graphisme de famille sans encombrement");
    }

    [Fact]
    public void A_zone_is_dashdot_titled_and_selectable_by_its_title_strip_only()
    {
        var enc = Cabinet();
        var zone = Item(20, enc, LayoutItemKind.Zone, null, 50, 50, new Dimensions(300, 200, 0), label: "Commande");
        var (es, _, _, view) = Scene(zone);
        zone.Error().Should().BeNull();
        var scene = LayoutProjector.Project(view, Ctx(es));
        scene.Primitives.OfType<GraphicShape>().Should().Contain(s => s.Stroke.Dash == DashStyle.DashDot);
        scene.Primitives.OfType<TextItem>().Should().Contain(t => t.Text == "Commande" && t.Anchor == TextAnchor.TopLeft);
        var hit = scene.Hits.Single(h => h.Source == zone.Id);
        hit.PaperBounds.Height.Should().BeLessThan(300 / 5.0 / 2, "seule la bande du titre");
    }

    [Fact]
    public void A_zone_may_have_no_depth_but_a_rail_may_not_and_a_zone_carries_no_article()
    {
        var enc = Cabinet();
        Item(1, enc, LayoutItemKind.Zone, null, 0, 0, new Dimensions(10, 10, 0)).Error().Should().BeNull();
        Item(2, enc, LayoutItemKind.Rail, null, 0, 0, new Dimensions(10, 10, 0)).Error().Should().NotBeNull();
        Item(3, enc, LayoutItemKind.Zone, null, 0, 0, new Dimensions(10, 10, 0), article: Rail).Error().Should().NotBeNull();
        Item(4, enc, LayoutItemKind.Zone, null, 0, 0, new Dimensions(10, 10, -1)).Error().Should().NotBeNull();
    }

    [Fact]
    public void List_is_drawn_to_the_right_of_the_views_with_the_real_sizes_and_is_deterministic()
    {
        var enc = Cabinet();
        var c1 = Comp(1, "K1", Contactor);
        var c2 = Comp(2, "K2", NoSize);
        var (es, _, folio, view) = Scene(c1, c2, Dev(10, enc, c1, 100, 100, null), Dev(11, enc, c2, 200, 100, null), Item(20, enc, LayoutItemKind.Zone, null, 50, 50, new Dimensions(30, 30, 0), label: "Z"));
        var ctx = Ctx(es);
        var list = LayoutProjector.ProjectList(folio, new[] { view }, ctx);
        list.Should().NotBeEmpty();
        LayoutProjector.ProjectList(folio, new[] { view }, ctx).Should().Equal(list);
        var texts = list.OfType<TextItem>().Select(t => t.Text).ToList();
        texts.Should().Contain("Nomenclature d'implantation").And.Contain("K1").And.Contain("K2").And.Contain("45 × 80 × 75").And.Contain("?");
        texts.Should().NotContain("Z", "les zones ne figurent pas dans la nomenclature");
        var rightOfView = view.Origin.X + (enc.PlateWidth / 5) + 14;
        list.OfType<TextItem>().Should().OnlyContain(t => t.Position.X >= rightOfView - 1e-9);
        list.Select(p => p.Id).Distinct().Should().HaveCount(list.Count);
        LayoutProjector.ProjectList(folio, Array.Empty<LayoutView>(), ctx).Should().BeEmpty();
    }

    [Fact]
    public void A_list_that_does_not_fit_is_truncated_with_an_explicit_line_and_never_leaves_the_frame()
    {
        var enc = Cabinet();
        var es = new List<Entity>();
        for (int i = 1; i <= 80; i++)
        {
            var c = Comp(i, "K" + i, Contactor);
            es.Add(c);
            es.Add(Dev(100 + i, enc, c, 10 + (i % 10), 10, null));
        }
        var (all, _, folio, view) = Scene(es.ToArray());
        var list = LayoutProjector.ProjectList(folio, new[] { view }, Ctx(all));
        list.OfType<TextItem>().Should().Contain(t => t.Text.StartsWith("… + ", StringComparison.Ordinal));
        var inner = FolioFrame.Of(folio).Inner;
        list.OfType<TextItem>().Should().OnlyContain(t => t.Position.Y < inner.Bottom - 32 && t.Position.X < inner.Right);
    }
}
