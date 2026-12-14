using FluentAssertions;
using LammeCAD.Application.Tools;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using Xunit;
using static LammeCAD.Application.Tests.TestEnv;

namespace LammeCAD.Application.Tests;

public class SelectToolTests
{
    [Fact]
    public void Click_selects_shift_toggles_empty_click_clears()
    {
        var t = new TestEnv();
        var a = t.Line(10, 10, 50, 10);
        var b = t.Line(10, 40, 50, 40);
        var tool = new SelectTool(t.Ctx);
        Click(tool, 30, 11);
        t.Selection.Ids.Should().BeEquivalentTo(new[] { a.Id });
        Click(tool, 30, 40, shift: true);
        t.Selection.Ids.Should().BeEquivalentTo(new[] { a.Id, b.Id });
        Click(tool, 30, 10, shift: true);
        t.Selection.Ids.Should().BeEquivalentTo(new[] { b.Id });
        Click(tool, 200, 200);
        t.Selection.Count.Should().Be(0);
    }

    [Fact]
    public void Window_needs_containment_crossing_needs_contact_and_shift_adds()
    {
        var t = new TestEnv();
        var a = t.Line(10, 10, 50, 10);
        var b = t.Line(100, 100, 120, 100);
        var tool = new SelectTool(t.Ctx);
        Drag(tool, 0, 0, 30, 30);            // gauche -> droite : fenêtre, ne contient pas a
        t.Selection.Count.Should().Be(0);
        Drag(tool, 30, 30, 0, 0);            // droite -> gauche : capture
        t.Selection.Ids.Should().BeEquivalentTo(new[] { a.Id });
        Drag(tool, 90, 90, 130, 130);
        t.Selection.Ids.Should().BeEquivalentTo(new[] { b.Id });
        tool.PointerDown(P(0, 0, shift: true)); tool.PointerMove(P(60, 30)); tool.PointerUp(P(60, 30, shift: true));
        t.Selection.Ids.Should().BeEquivalentTo(new[] { a.Id, b.Id });
    }

    [Fact]
    public void Marquee_is_exposed_while_dragging()
    {
        var t = new TestEnv();
        var tool = new SelectTool(t.Ctx);
        tool.PointerDown(P(60, 60)); tool.PointerMove(P(20, 20));
        tool.Marquee.Should().Be(new Rect2(20, 20, 40, 40));
        tool.MarqueeCrossing.Should().BeTrue();
        tool.PointerUp(P(20, 20));
        tool.Marquee.Should().BeNull();
    }

    [Fact]
    public void Move_is_one_undo_step_and_translates_all_selected()
    {
        var t = new TestEnv();
        var a = t.Line(10, 10, 50, 10);
        var b = t.Line(10, 40, 50, 40);
        t.Selection.Set(new[] { a.Id, b.Id });
        int steps = t.Doc.UndoHistory.Count;
        var tool = new SelectTool(t.Ctx);
        tool.PointerDown(P(30, 10)); tool.PointerMove(P(40, 10)); tool.PointerMove(P(50, 20));
        tool.Preview.Should().HaveCount(2);
        tool.PointerUp(P(50, 20));
        t.Doc.UndoHistory.Count.Should().Be(steps + 1);
        t.Doc.UndoName.Should().Be("Déplacer");
        t.Doc.Get<GraphicShape>(a.Id)!.Points.Should().Equal(new Point2(30, 20), new Point2(70, 20));
        t.Doc.Get<GraphicShape>(b.Id)!.Points.Should().Equal(new Point2(30, 50), new Point2(70, 50));
        t.Doc.Undo();
        t.Doc.Get<GraphicShape>(a.Id).Should().Be(a);
        t.Doc.Get<GraphicShape>(b.Id).Should().Be(b);
    }

    [Fact]
    public void Escape_during_move_cancels_without_changing_document()
    {
        var t = new TestEnv();
        var a = t.Line(10, 10, 50, 10);
        var tool = new SelectTool(t.Ctx);
        int rev = t.Doc.Revision;
        tool.PointerDown(P(30, 10)); tool.PointerMove(P(60, 40));
        tool.Preview.Should().NotBeEmpty();
        tool.KeyDown(ToolKey.Escape);
        tool.PointerUp(P(60, 40));
        tool.Preview.Should().BeEmpty();
        t.Doc.Revision.Should().Be(rev);
        t.Doc.Get<GraphicShape>(a.Id).Should().Be(a);
    }

    [Fact]
    public void Tiny_drag_below_threshold_is_a_click_not_a_move()
    {
        var t = new TestEnv();
        t.Line(10, 10, 50, 10);
        var tool = new SelectTool(t.Ctx);
        int rev = t.Doc.Revision;
        tool.PointerDown(P(30, 10)); tool.PointerMove(P(30.2, 10)); tool.PointerUp(P(30.2, 10));
        t.Doc.Revision.Should().Be(rev);
    }

    [Fact]
    public void Escape_when_idle_clears_selection()
    {
        var t = new TestEnv();
        var a = t.Line(10, 10, 50, 10);
        t.Selection.Set(new[] { a.Id });
        new SelectTool(t.Ctx).KeyDown(ToolKey.Escape);
        t.Selection.Count.Should().Be(0);
    }
}

public class DrawToolTests
{
    private static GraphicShape Only(TestEnv t) => t.Of<GraphicShape>().Single();

    [Fact]
    public void LineTool_chains_segments_and_ortho_with_shift()
    {
        var t = new TestEnv();
        var tool = new LineTool(t.Ctx);
        Click(tool, 10, 10);
        tool.Preview.Should().HaveCount(1);
        Click(tool, 40, 10);
        Click(tool, 41, 33, shift: true);       // grille (40,35) puis orthogonal
        var lines = t.Of<GraphicShape>().OrderBy(s => s.ZOrder).ToList();
        lines.Should().HaveCount(2);
        lines[0].Kind.Should().Be(ShapeKind.Line);
        lines[0].Points.Should().Equal(new Point2(10, 10), new Point2(40, 10));
        lines[1].Points.Should().Equal(new Point2(40, 10), new Point2(40, 35));
        lines[1].ZOrder.Should().BeGreaterThan(lines[0].ZOrder);
        t.Doc.UndoName.Should().Be("Ligne");
        tool.KeyDown(ToolKey.Escape);
        tool.Preview.Should().BeEmpty();
        Click(tool, 80, 80);
        t.Of<GraphicShape>().Should().HaveCount(2, "après Échap un clic recommence un segment");
    }

    [Fact]
    public void LineTool_ignores_zero_length()
    {
        var t = new TestEnv();
        var tool = new LineTool(t.Ctx);
        Click(tool, 10, 10); Click(tool, 10, 10);
        t.Of<GraphicShape>().Should().BeEmpty();
    }

    [Fact]
    public void RectTool_produces_two_corners_and_refuses_degenerate()
    {
        var t = new TestEnv();
        var tool = new RectTool(t.Ctx);
        Click(tool, 10, 10); Click(tool, 10, 30);
        t.Of<GraphicShape>().Should().BeEmpty();
        tool.Cancel();
        Click(tool, 10, 10); Click(tool, 40, 30);
        var r = Only(t);
        r.Kind.Should().Be(ShapeKind.Rect);
        r.Points.Should().Equal(new Point2(10, 10), new Point2(40, 30));
        r.Stroke.Should().Be(new Stroke());
    }

    [Fact]
    public void CircleTool_radius_is_distance_to_second_point()
    {
        var t = new TestEnv();
        var tool = new CircleTool(t.Ctx);
        Click(tool, 50, 50); tool.PointerMove(P(60, 50));
        tool.Preview.Single().Radius.Should().BeApproximately(10, 1e-9);
        tool.PointerDown(P(60, 50));
        var c = Only(t);
        c.Kind.Should().Be(ShapeKind.Circle);
        c.Points.Should().Equal(new Point2(50, 50));
        c.Radius.Should().BeApproximately(10, 1e-9);
    }

    [Fact]
    public void ArcTool_accumulates_sweep_and_can_exceed_180()
    {
        var t = new TestEnv();
        var tool = new ArcTool(t.Ctx);
        Click(tool, 50, 50); Click(tool, 60, 50);
        foreach (var (x, y) in new[] { (60.0, 55.0), (55.0, 60.0), (50.0, 60.0) }) tool.PointerMove(P(x, y));
        tool.PointerDown(P(50, 60));
        var a = Only(t);
        a.Kind.Should().Be(ShapeKind.Arc);
        a.Points.Should().Equal(new Point2(50, 50));
        a.Radius.Should().BeApproximately(10, 1e-9);
        a.StartAngle.Should().BeApproximately(0, 1e-9);
        a.SweepAngle.Should().BeApproximately(90, 1e-9);

        var t2 = new TestEnv();
        var big = new ArcTool(t2.Ctx);
        Click(big, 50, 50); Click(big, 60, 50);
        foreach (var (x, y) in new[] { (50.0, 60.0), (40.0, 50.0), (50.0, 40.0) }) big.PointerMove(P(x, y));
        big.PointerDown(P(50, 40));
        Only(t2).SweepAngle.Should().BeApproximately(270, 1e-9);
    }

    [Fact]
    public void PolylineTool_enter_commits_escape_cancels()
    {
        var t = new TestEnv();
        var tool = new PolylineTool(t.Ctx);
        Click(tool, 10, 10); Click(tool, 30, 10); Click(tool, 30, 30);
        tool.KeyDown(ToolKey.Enter);
        var p = Only(t);
        p.Kind.Should().Be(ShapeKind.Polyline);
        p.Points.Should().Equal(new Point2(10, 10), new Point2(30, 10), new Point2(30, 30));
        Click(tool, 60, 60); Click(tool, 80, 60);
        tool.KeyDown(ToolKey.Escape);
        tool.KeyDown(ToolKey.Enter);
        t.Of<GraphicShape>().Should().HaveCount(1);
    }

    [Fact]
    public void PolylineTool_click_on_last_point_finishes()
    {
        var t = new TestEnv();
        var tool = new PolylineTool(t.Ctx);
        Click(tool, 10, 10); Click(tool, 30, 10); Click(tool, 30, 10);
        Only(t).Points.Should().HaveCount(2);
    }

    [Fact]
    public void BusTool_draws_a_thick_orthogonal_polyline_with_its_name_in_one_undo_step_and_joins_no_potential()
    {
        var t = new TestEnv();
        var tool = new BusTool(t.Ctx);
        t.Ctx.PromptText = _ => " L1-L3 ";
        Click(tool, 10, 10); Click(tool, 50, 13);
        tool.KeyDown(ToolKey.Enter);
        var bus = Only(t);
        bus.Kind.Should().Be(ShapeKind.Polyline);
        bus.Stroke.Width.Should().Be(BusTool.Width);
        bus.Points.Should().Equal(new Point2(10, 10), new Point2(50, 10));
        var name = t.Of<TextItem>().Single();
        name.Text.Should().Be("L1-L3");
        t.Of<Wire>().Should().BeEmpty("le bus est graphique : aucun conducteur ni potentiel");
        t.Doc.Undo();
        t.Of<GraphicShape>().Should().BeEmpty();
        t.Of<TextItem>().Should().BeEmpty("tracé et nom forment une seule étape");

        t.Ctx.PromptText = _ => null;
        Click(tool, 0, 0); Click(tool, 0, 40);
        tool.KeyDown(ToolKey.Enter);
        Only(t).Points.Should().Equal(new Point2(0, 0), new Point2(0, 40));
        t.Of<TextItem>().Should().BeEmpty("sans nom, seul le tracé est posé");
    }

    [Fact]
    public void TextTool_uses_prompt_style_and_snap()
    {
        var t = new TestEnv();
        t.Ctx.Style = new DrawingStyle(new Stroke(), 5, 0xFFFF0000);
        var tool = new TextTool(t.Ctx);
        Click(tool, 12, 13);
        t.Of<TextItem>().Should().BeEmpty("sans saisie fournie, rien n'est posé");
        t.Ctx.PromptText = _ => "K1";
        Click(tool, 12, 13);
        var x = t.Of<TextItem>().Single();
        x.Text.Should().Be("K1"); x.Position.Should().Be(new Point2(10, 15)); x.Height.Should().Be(5); x.Color.Should().Be(0xFFFF0000);
        t.Ctx.PromptText = _ => "  ";
        Click(tool, 50, 50);
        t.Of<TextItem>().Should().HaveCount(1);
    }
}

public class InsertSymbolToolTests
{
    [Fact]
    public void Ghost_appears_on_move_and_pins_snap_to_grid()
    {
        var t = new TestEnv();
        var tool = new InsertSymbolTool(t.Ctx, TestEnv.SymKey);
        tool.GhostSymbol.Should().BeNull();
        tool.PointerMove(P(102, 98));
        var g = tool.GhostSymbol!;
        g.SymbolKey.Should().Be(TestEnv.SymKey);
        g.Position.Should().Be(new Point2(100, 100));      // broche A (0,-10) sur (100,90)
        g.Rotation.Should().Be(Rotation90.R0);
    }

    [Fact]
    public void Rotate_cycles_and_mirror_toggles_with_pins_still_on_grid()
    {
        var t = new TestEnv();
        var tool = new InsertSymbolTool(t.Ctx, TestEnv.SymKey);
        tool.PointerMove(P(102, 98));
        tool.KeyDown(ToolKey.Rotate);
        tool.GhostSymbol!.Rotation.Should().Be(Rotation90.R90);
        var pinA = tool.GhostSymbol.Transform.Apply(new Point2(0, -10));
        pinA.X.Should().BeApproximately(Math.Round(pinA.X / 5) * 5, 1e-9);
        for (int i = 0; i < 3; i++) tool.KeyDown(ToolKey.Rotate);
        tool.GhostSymbol!.Rotation.Should().Be(Rotation90.R0);
        tool.KeyDown(ToolKey.Mirror);
        tool.GhostSymbol!.Mirror.Should().BeTrue();
        tool.KeyDown(ToolKey.Mirror);
        tool.GhostSymbol!.Mirror.Should().BeFalse();
    }

    [Fact]
    public void Pin_snaps_to_existing_object_before_grid()
    {
        var t = new TestEnv();
        t.Wire(0, (203, 47), (203, 20));
        var tool = new InsertSymbolTool(t.Ctx, TestEnv.SymKey);
        tool.PointerMove(P(203.5, 57.5));
        tool.GhostSymbol!.Position.Should().Be(new Point2(203, 57));
        tool.CurrentSnap!.Value.Kind.Should().Be(SnapKind.Endpoint);
    }

    [Fact]
    public void Click_inserts_one_transaction_and_tool_stays_active()
    {
        var t = new TestEnv();
        var tool = new InsertSymbolTool(t.Ctx, TestEnv.SymKey);
        tool.KeyDown(ToolKey.Rotate); tool.KeyDown(ToolKey.Mirror);
        Click(tool, 102, 98);
        var s = t.Of<SymbolInstance>().Single();
        s.SymbolKey.Should().Be(TestEnv.SymKey);
        s.Rotation.Should().Be(Rotation90.R90); s.Mirror.Should().BeTrue();
        t.Doc.UndoName.Should().Be("Insérer symbole");
        Click(tool, 202, 98);
        var all = t.Of<SymbolInstance>().ToList();
        all.Should().HaveCount(2);
        all.Select(a => a.ZOrder).Distinct().Should().HaveCount(2);
        tool.Completed.Should().BeFalse();
        t.Doc.Undo();
        t.Of<SymbolInstance>().Should().HaveCount(1);
    }

    [Fact]
    public void Escape_ends_the_tool_and_hides_ghost()
    {
        var t = new TestEnv();
        var tool = new InsertSymbolTool(t.Ctx, TestEnv.SymKey);
        tool.PointerMove(P(10, 10));
        tool.KeyDown(ToolKey.Escape);
        tool.Completed.Should().BeTrue();
        tool.GhostSymbol.Should().BeNull();
    }

    [Fact]
    public void Unknown_symbol_still_snaps_origin_to_grid()
    {
        var t = new TestEnv();
        var tool = new InsertSymbolTool(t.Ctx, "does.not.exist");
        tool.PointerMove(P(12, 13));
        tool.GhostSymbol!.Position.Should().Be(new Point2(10, 15));
    }
}

public class WireToolTests
{
    private static Wire Only(TestEnv t) => t.Of<Wire>().Single();

    [Fact]
    public void L_elbow_horizontal_first_then_vertical_first_with_ctrl()
    {
        var t = new TestEnv();
        var tool = new WireTool(t.Ctx);
        Click(tool, 10, 10);
        tool.PointerMove(P(40, 30));
        tool.Preview.Single().Points.Should().Equal(new Point2(10, 10), new Point2(40, 10), new Point2(40, 30));
        tool.PointerMove(P(40, 30, ctrl: true));
        tool.Preview.Single().Points.Should().Equal(new Point2(10, 10), new Point2(10, 30), new Point2(40, 30));
        tool.PointerDown(P(40, 30));
        tool.KeyDown(ToolKey.Enter);
        var w = Only(t);
        w.Points.Should().Equal(new Point2(10, 10), new Point2(40, 10), new Point2(40, 30));
        Wire.IsOrthogonal(w.Points).Should().BeTrue();
        t.Doc.UndoName.Should().Be("Fil");

        Click(tool, 100, 10); Click(tool, 130, 30, ctrl: true); tool.KeyDown(ToolKey.Enter);
        t.Of<Wire>().Single(x => x.Id != w.Id).Points.Should().Equal(new Point2(100, 10), new Point2(100, 30), new Point2(130, 30));
    }

    [Fact]
    public void Several_clicks_make_one_wire_one_transaction_with_zorder()
    {
        var t = new TestEnv();
        t.Line(0, 0, 5, 0, z: 7);
        int steps = t.Doc.UndoHistory.Count;
        var tool = new WireTool(t.Ctx);
        Click(tool, 10, 10); Click(tool, 40, 30); Click(tool, 60, 50);
        tool.KeyDown(ToolKey.Enter);
        t.Doc.UndoHistory.Count.Should().Be(steps + 1);
        var w = Only(t);
        w.Points.Should().Equal(new Point2(10, 10), new Point2(40, 10), new Point2(40, 30), new Point2(60, 30), new Point2(60, 50));
        w.ZOrder.Should().BeGreaterThan(7);
        t.Doc.Undo();
        t.Of<Wire>().Should().BeEmpty();
        t.Doc.Redo();
        Only(t).Should().Be(w);
    }

    [Fact]
    public void Collinear_points_are_merged()
    {
        var t = new TestEnv();
        var tool = new WireTool(t.Ctx);
        Click(tool, 10, 10); Click(tool, 30, 10); Click(tool, 50, 10);
        tool.KeyDown(ToolKey.Enter);
        Only(t).Points.Should().Equal(new Point2(10, 10), new Point2(50, 10));
    }

    [Fact]
    public void Zero_length_wire_is_refused()
    {
        var t = new TestEnv();
        var tool = new WireTool(t.Ctx);
        int rev = t.Doc.Revision;
        Click(tool, 10, 10); tool.KeyDown(ToolKey.Enter);
        Click(tool, 10, 10); Click(tool, 10, 10);
        t.Doc.Revision.Should().Be(rev);
        t.Of<Wire>().Should().BeEmpty();
    }

    [Fact]
    public void Click_on_wire_middle_makes_T_without_cutting_the_existing_wire()
    {
        var t = new TestEnv();
        var existing = t.Wire(0, (100, 50), (100, 150));
        var tool = new WireTool(t.Ctx);
        Click(tool, 50, 100);
        Click(tool, 100, 100);       // termine seul
        var wires = t.Of<Wire>().ToList();
        wires.Should().HaveCount(2);
        t.Doc.Get<Wire>(existing.Id).Should().Be(existing);
        wires.Single(w => w.Id != existing.Id).Points.Should().Equal(new Point2(50, 100), new Point2(100, 100));
        tool.Preview.Should().BeEmpty();
    }

    [Fact]
    public void Click_near_wire_off_grid_projects_onto_it()
    {
        var t = new TestEnv();
        var existing = t.Wire(0, (103, 50), (103, 150));
        var tool = new WireTool(t.Ctx);
        Click(tool, 50, 100);
        Click(tool, 103.8, 100);
        t.Of<Wire>().Single(w => w.Id != existing.Id).Points.Should().Equal(new Point2(50, 100), new Point2(103, 100));
    }

    [Fact]
    public void Wire_can_start_on_wire_middle()
    {
        var t = new TestEnv();
        var existing = t.Wire(0, (100, 50), (100, 150));
        var tool = new WireTool(t.Ctx);
        Click(tool, 100, 100); Click(tool, 140, 100); tool.KeyDown(ToolKey.Enter);
        t.Of<Wire>().Single(w => w.Id != existing.Id).Points.Should().Equal(new Point2(100, 100), new Point2(140, 100));
    }

    [Fact]
    public void Click_on_pin_terminates_the_wire()
    {
        var t = new TestEnv();
        t.Sym(100, 100);                    // broche A en (100,90)
        var tool = new WireTool(t.Ctx);
        Click(tool, 50, 60); Click(tool, 100, 90);
        Only(t).Points.Should().Equal(new Point2(50, 60), new Point2(100, 60), new Point2(100, 90));
    }

    [Fact]
    public void Click_on_other_wire_endpoint_terminates()
    {
        var t = new TestEnv();
        var other = t.Wire(0, (200, 50), (200, 100));
        var tool = new WireTool(t.Ctx);
        Click(tool, 150, 100); Click(tool, 200, 100);
        t.Of<Wire>().Single(w => w.Id != other.Id).Points.Should().Equal(new Point2(150, 100), new Point2(200, 100));
    }

    [Fact]
    public void Escape_cancels_then_second_escape_completes_tool()
    {
        var t = new TestEnv();
        var tool = new WireTool(t.Ctx);
        Click(tool, 10, 10); Click(tool, 40, 10);
        tool.KeyDown(ToolKey.Escape);
        tool.Preview.Should().BeEmpty();
        tool.Completed.Should().BeFalse();
        tool.KeyDown(ToolKey.Enter);
        t.Of<Wire>().Should().BeEmpty();
        tool.KeyDown(ToolKey.Escape);
        tool.Completed.Should().BeTrue();
    }

    [Fact]
    public void Straight_segment_has_no_elbow()
    {
        var t = new TestEnv();
        var tool = new WireTool(t.Ctx);
        Click(tool, 10, 10); tool.PointerMove(P(10, 40));
        tool.Preview.Single().Points.Should().Equal(new Point2(10, 10), new Point2(10, 40));
    }
}
