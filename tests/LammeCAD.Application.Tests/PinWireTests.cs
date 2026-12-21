using FluentAssertions;
using LammeCAD.Application.Tools;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using Xunit;
using static LammeCAD.Application.Tests.TestEnv;

namespace LammeCAD.Application.Tests;

/// <summary>Fil depuis une broche libre avec l'outil de sélection, routage autour des symboles, guides d'alignement.</summary>
public class PinWireTests
{
    [Fact]
    public void Clicking_a_free_pin_then_another_pin_draws_a_routed_orthogonal_wire_in_one_step()
    {
        var t = new TestEnv();
        var s1 = t.Sym(100, 100);
        var s2 = t.Sym(160, 100);
        var tool = new SelectTool(t.Ctx);
        int baseline = t.Doc.UndoHistory.Count;
        Click(tool, 105, 110);                 // broche B du premier symbole
        t.Of<Wire>().Should().BeEmpty("le fil se termine au clic suivant");
        tool.PointerMove(P(150, 95));
        tool.Preview.Should().ContainSingle(p => p.Kind == ShapeKind.Polyline);
        Click(tool, 160, 90);                  // broche A du second symbole
        var w = t.Of<Wire>().Should().ContainSingle().Subject;
        w.Points[0].Should().Be(new Point2(105, 110));
        w.Points[^1].Should().Be(new Point2(160, 90));
        var boxes = new[] { s1, s2 }.Select(s => EntityGeometry.SymbolBounds(s, t.Catalog)).ToList();
        OrthoRouter.Clear(w.Points, boxes).Should().BeTrue("le fil ne traverse aucun symbole");
        t.Doc.UndoHistory.Should().HaveCount(baseline + 1);
        t.Selection.Ids.Should().BeEmpty("le clic sur une broche ne sélectionne rien");
    }

    [Fact]
    public void A_pin_already_wired_selects_the_symbol_as_before_and_escape_abandons_a_started_wire()
    {
        var t = new TestEnv();
        var s = t.Sym(100, 100);
        t.Wire(1, (105, 110), (105, 140));
        var tool = new SelectTool(t.Ctx);
        Click(tool, 105, 110);
        t.Of<Wire>().Should().HaveCount(1);
        t.Selection.Ids.Should().NotBeEmpty("broche raccordée : sélection habituelle");

        Click(tool, 100, 90);                  // broche A, libre
        tool.KeyDown(ToolKey.Escape);
        Click(tool, 200, 200);
        t.Of<Wire>().Should().HaveCount(1, "Échap abandonne le fil commencé");
        t.Doc.Get<SymbolInstance>(s.Id).Should().NotBeNull();
    }

    [Fact]
    public void Moving_a_symbol_shows_dashed_guides_to_aligned_pins()
    {
        var t = new TestEnv();
        var moving = t.Sym(100, 100);
        t.Sym(160, 130);                       // broche A en (160,120)
        t.Selection.Set(new[] { moving.Id });
        var tool = new SelectTool(t.Ctx);
        tool.PointerDown(P(100, 100));
        tool.PointerMove(P(100, 115));
        tool.PointerMove(P(100, 130));         // broche B du symbole déplacé en (105,140), A en (100,120) : alignée sur (160,120)
        tool.Preview.Should().Contain(p => p.Kind == ShapeKind.Line && p.Dashed && p.Color == AlignmentGuides.Color
            && p.Points.Contains(new Point2(160, 120)) && p.Points.Contains(new Point2(100, 120)));
        tool.PointerUp(P(100, 130));
    }
}
