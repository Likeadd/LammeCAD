using FluentAssertions;
using LammeCAD.Application.Potentials;
using LammeCAD.Application.Tools;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Potentials;
using Xunit;
using static LammeCAD.Application.Tests.TestEnv;

namespace LammeCAD.Application.Tests;

/// <summary>Retenue de câblage : symbole de test en (100,100) ; broche A = (100,90), broche B = (105,110).</summary>
public class RubberBandTests
{
    private static void MoveSym(SelectTool tool, double dx, double dy)
    {
        tool.PointerDown(P(100, 100));
        tool.PointerMove(P(100 + (dx / 2), 100 + (dy / 2)));
        tool.PointerMove(P(100 + dx, 100 + dy));
        tool.Preview.Should().NotBeEmpty();
        tool.PointerUp(P(100 + dx, 100 + dy));
    }

    [Fact]
    public void Mouse_moves_within_one_grid_step_neither_recompute_nor_repaint_and_the_result_is_unchanged()
    {
        var t = new TestEnv();
        var s = t.Sym(100, 100);
        var w = t.Wire(1, (105, 110), (105, 140));
        t.Selection.Set(new[] { s.Id });
        var tool = new SelectTool(t.Ctx);
        int repaints = 0;
        t.Ctx.Invalidated += () => repaints++;
        tool.PointerDown(P(100, 100));
        tool.PointerMove(P(100, 110));
        var first = tool.Preview.Select(p => string.Join(";", p.Points)).ToList();
        int after = repaints;
        after.Should().BeGreaterThan(0, "le premier décalage s'affiche");
        tool.PointerMove(P(100.1, 110.1));          // même pas de grille : même décalage
        tool.PointerMove(P(99.9, 110.05));
        repaints.Should().Be(after, "un mouvement qui ne change pas le décalage ne redessine pas");
        tool.Preview.Select(p => string.Join(";", p.Points)).Should().Equal(first);
        tool.PointerMove(P(100, 120));              // nouveau pas : aperçu mis à jour
        repaints.Should().BeGreaterThan(after);
        tool.PointerUp(P(100, 120));
        t.Doc.Get<SymbolInstance>(s.Id)!.Position.Should().Be(new Point2(100, 120));
        t.Doc.Get<Wire>(w.Id)!.Points.Should().Equal(new Point2(105, 130), new Point2(105, 140));
    }

    [Fact]
    public void Wire_end_follows_pin_along_wire_axis_without_elbow()
    {
        var t = new TestEnv();
        var s = t.Sym(100, 100);
        var w = t.Wire(1, (105, 110), (105, 140));
        t.Selection.Set(new[] { s.Id });
        MoveSym(new SelectTool(t.Ctx), 0, 10);
        t.Doc.Get<Wire>(w.Id)!.Points.Should().Equal(new Point2(105, 120), new Point2(105, 140));
    }

    [Fact]
    public void Perpendicular_move_inserts_an_elbow_and_keeps_orthogonality()
    {
        var t = new TestEnv();
        var s = t.Sym(100, 100);
        var w = t.Wire(1, (105, 110), (105, 140));
        t.Selection.Set(new[] { s.Id });
        MoveSym(new SelectTool(t.Ctx), 10, 0);
        var pts = t.Doc.Get<Wire>(w.Id)!.Points;
        pts.Should().Equal(new Point2(115, 110), new Point2(105, 110), new Point2(105, 140));
        Wire.IsOrthogonal(pts).Should().BeTrue();
    }

    [Fact]
    public void Horizontal_segment_moved_vertically_gets_elbow_at_old_end()
    {
        var t = new TestEnv();
        var s = t.Sym(100, 100);
        var w = t.Wire(1, (150, 110), (105, 110));        // extrémité mobile = dernier point
        t.Selection.Set(new[] { s.Id });
        MoveSym(new SelectTool(t.Ctx), 0, 10);
        var pts = t.Doc.Get<Wire>(w.Id)!.Points;
        pts.Should().Equal(new Point2(150, 110), new Point2(105, 110), new Point2(105, 120));
        Wire.IsOrthogonal(pts).Should().BeTrue();
    }

    [Fact]
    public void Diagonal_move_on_multi_segment_wire_stays_orthogonal()
    {
        var t = new TestEnv();
        var s = t.Sym(100, 100);
        var w = t.Wire(1, (105, 110), (105, 130), (160, 130));
        t.Selection.Set(new[] { s.Id });
        MoveSym(new SelectTool(t.Ctx), 20, 10);
        var pts = t.Doc.Get<Wire>(w.Id)!.Points;
        Wire.IsOrthogonal(pts).Should().BeTrue();
        pts[0].Should().Be(new Point2(125, 120));
        pts[^1].Should().Be(new Point2(160, 130));
    }

    [Fact]
    public void Single_undo_step_restores_symbol_and_wire_and_preview_shows_the_wire()
    {
        var t = new TestEnv();
        var s = t.Sym(100, 100);
        var w = t.Wire(1, (105, 110), (105, 140));
        t.Selection.Set(new[] { s.Id });
        int steps = t.Doc.UndoHistory.Count;
        var tool = new SelectTool(t.Ctx);
        tool.PointerDown(P(100, 100)); tool.PointerMove(P(105, 100)); tool.PointerMove(P(110, 100));
        tool.Preview.Should().HaveCount(2, "le symbole et le fil retenu");
        t.Doc.Get<Wire>(w.Id).Should().Be(w, "aperçu seulement : le document n'est pas modifié");
        tool.PointerUp(P(110, 100));
        t.Doc.UndoHistory.Count.Should().Be(steps + 1);
        t.Doc.Undo();
        t.Doc.Get<Wire>(w.Id).Should().Be(w);
        t.Doc.Get<SymbolInstance>(s.Id).Should().Be(s);
    }

    [Fact]
    public void Escape_leaves_the_wire_untouched_and_clears_the_preview()
    {
        var t = new TestEnv();
        var s = t.Sym(100, 100);
        var w = t.Wire(1, (105, 110), (105, 140));
        t.Selection.Set(new[] { s.Id });
        var tool = new SelectTool(t.Ctx);
        tool.PointerDown(P(100, 100)); tool.PointerMove(P(110, 100)); tool.PointerMove(P(120, 100));
        tool.KeyDown(ToolKey.Escape);
        tool.Preview.Should().BeEmpty();
        t.Doc.Get<Wire>(w.Id).Should().Be(w);
    }

    [Fact]
    public void Wire_between_two_selected_symbols_does_not_bend_and_selected_wire_translates_whole()
    {
        var t = new TestEnv();
        var a = t.Sym(100, 100);
        var b = t.Sym(105, 130);                          // broche A de b = (105,120)
        var link = t.Wire(1, (105, 110), (105, 120));
        t.Selection.Set(new[] { a.Id, b.Id });
        MoveSym(new SelectTool(t.Ctx), 10, 5);
        t.Doc.Get<Wire>(link.Id)!.Points.Should().Equal(new Point2(115, 115), new Point2(115, 125));

        var t2 = new TestEnv();
        var s2 = t2.Sym(100, 100);
        var w2 = t2.Wire(1, (105, 110), (105, 140));
        t2.Selection.Set(new[] { s2.Id, w2.Id });
        MoveSym(new SelectTool(t2.Ctx), 10, 0);
        t2.Doc.Get<Wire>(w2.Id)!.Points.Should().Equal(new Point2(115, 110), new Point2(115, 140));
    }

    [Fact]
    public void Unrelated_wires_are_not_touched()
    {
        var t = new TestEnv();
        var s = t.Sym(100, 100);
        var far = t.Wire(1, (200, 110), (200, 140));
        var near = t.Wire(2, (105, 112), (105, 140));      // à 2 mm de la broche : pas connecté
        t.Selection.Set(new[] { s.Id });
        MoveSym(new SelectTool(t.Ctx), 10, 0);
        t.Doc.Get<Wire>(far.Id).Should().Be(far);
        t.Doc.Get<Wire>(near.Id).Should().Be(near);
    }

    [Fact]
    public void Pin_stays_connected_for_the_potential_engine_after_move_and_undo()
    {
        var t = new TestEnv();
        var s = t.Sym(100, 100);
        t.Wire(1, (105, 110), (105, 140));
        using var svc = new PotentialService(t.Doc, t.Catalog);
        bool Bad() => svc.Result.Issues.Any(i => (i.Kind == IssueKind.UnconnectedPin && i.Subject == new NodeRef(s.Id, "B")) || i.Kind == IssueKind.InvalidGeometry);
        Bad().Should().BeFalse();
        t.Selection.Set(new[] { s.Id });
        MoveSym(new SelectTool(t.Ctx), 10, 10);
        Bad().Should().BeFalse();
        t.Doc.Undo();
        Bad().Should().BeFalse();
    }
}
