using FluentAssertions;
using LammeCAD.Application.Layout;
using LammeCAD.Application.Scene;
using LammeCAD.Application.Tools;
using LammeCAD.Domain;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Layout;
using Xunit;
using static LammeCAD.TestSupport.LayoutKit;

namespace LammeCAD.Application.Tests;

/// <summary>T8 : index des zones d'implantation, outil de placement et déplacement par l'outil de sélection.</summary>
public class LayoutToolTests
{
    /// <summary>Projet G2 + vue du fond à l'échelle 1:5, origine (20 ; 20) : papier = (20 + x / 5 ; 20 + y / 5).</summary>
    private sealed class Rig
    {
        public LayoutEnv Env { get; } = new();
        public LayoutView View { get; }
        public SceneIndex Index { get; }
        public Snapper Snapper { get; }
        public Selection Selection { get; } = new();
        public ToolContext Ctx { get; }

        public Rig()
        {
            View = LammeCAD.TestSupport.LayoutKit.View(500, Env.Enc, Env.Folio.Id, LayoutFace.MountingPlate, 5, 20, 20);
            Env.Add(View);
            Index = new SceneIndex(Env.Doc, SymbolCatalog()) { Layout = Env.Service };
            Snapper = new Snapper(Env.Doc, Index);
            Selection.Attach(Env.Doc);
            Ctx = new ToolContext(Env.Doc, Selection, Index, Snapper, Env.Folio.Id) { Zoom = 3, Layout = Env.Cmd };
        }

        public static PointerInfo P(double x, double y, bool shift = false) => new(new Point2(x, y), shift);
        public static Point2 Paper(double fx, double fy) => new(20 + (fx / 5), 20 + (fy / 5));

        public void Drag(Tool t, Point2 from, Point2 to)
        {
            t.PointerDown(P(from.X, from.Y));
            t.PointerMove(P((from.X + to.X) / 2, (from.Y + to.Y) / 2));
            t.PointerMove(P(to.X, to.Y));
            t.PointerUp(P(to.X, to.Y));
        }
    }

    // ---------- SceneIndex ----------

    [Fact]
    public void Index_holds_the_layout_hits_under_their_source_ids()
    {
        var rig = new Rig();
        var f = rig.Env.Folio.Id;
        rig.Index.BoundsIn(f, Id(11)).Should().Be(new Rect2(20 + (512 / 5.0), 20 + 60, 10, 10));
        rig.Index.BoundsOf(Id(11)).Should().Be(rig.Index.BoundsIn(f, Id(11)));
        rig.Index.BoundsIn(f, rig.View.Id).Should().Be(new Rect2(20, 20, 110, 150));
        rig.Index.IsLayoutSource(f, Id(100)).Should().BeTrue();
        rig.Index.LayoutViewOf(f, Id(100))!.Id.Should().Be(rig.View.Id);
        rig.Index.IsLayoutSource(f, Id(1001)).Should().BeFalse("un composant n'est pas une zone");
    }

    [Fact]
    public void HitTest_finds_items_and_only_the_outline_of_the_face()
    {
        var rig = new Rig();
        var f = rig.Env.Folio.Id;
        var c = Rig.Paper(532, 325);                                              // centre de Q1 (512–562 hors plaque, mais zone indexée)
        rig.Index.HitTest(f, c, 0.5).Should().Be(Id(11));
        rig.Index.HitTest(f, Rig.Paper(250, 650), 0.5).Should().BeNull("l'intérieur de la face ne capture rien");
        rig.Index.HitTest(f, new Point2(20.1, 80), 0.5).Should().Be(rig.View.Id, "le contour de la face");
        rig.Index.InRect(f, new Rect2(0, 0, 200, 200), crossing: false).Should().Contain(new[] { Id(16), Id(17), Id(100) });
    }

    [Fact]
    public void Index_is_rebuilt_on_item_view_target_and_catalog_changes()
    {
        var rig = new Rig();
        var f = rig.Env.Folio.Id;
        var env = rig.Env;
        // élément déplacé, puis annulation
        env.Cmd.Move(new[] { Id(11) }, new Vector2(50, 0));
        rig.Index.BoundsIn(f, Id(11)).X.Should().BeApproximately(20 + (562 / 5.0), 1e-9);
        env.Doc.Undo();
        rig.Index.BoundsIn(f, Id(11)).X.Should().BeApproximately(20 + (512 / 5.0), 1e-9);
        // échelle de la vue modifiée
        using (var tx = env.Doc.Begin("échelle")) { tx.Update(rig.View with { ScaleDenominator = 10 }); tx.Commit(); }
        rig.Index.BoundsIn(f, Id(11)).Width.Should().Be(5);
        env.Doc.Undo();
        // suppression
        env.Cmd.DeleteItems(new[] { Id(11) });
        rig.Index.IsLayoutSource(f, Id(11)).Should().BeFalse();
        rig.Index.BoundsIn(f, Id(11)).IsEmpty.Should().BeTrue();
        env.Doc.Undo();
        rig.Index.IsLayoutSource(f, Id(11)).Should().BeTrue();
        // cible modifiée (article) : l'encombrement résolu suit, sans toucher aucun élément
        var c = Comp(70, "K70", NoSize);
        env.Add(c);
        var it = env.Cmd.PlaceItem(env.Enc.Id, LayoutFace.MountingPlate, LayoutItemKind.Device, c.Id, new Point2(300, 500));
        rig.Index.BoundsIn(f, it.Id).Width.Should().BeApproximately(4, 1e-9, "marqueur de 20 mm de face à 1:5");
        using (var tx = env.Doc.Begin("article")) { tx.Update(c with { ArticleRef = Contactor }); tx.Commit(); }
        rig.Index.BoundsIn(f, it.Id).Width.Should().BeApproximately(45 / 5.0, 1e-9);
        // catalogue d'articles changé : aucune transaction
        var rev = env.Doc.Revision;
        env.Articles.Upsert(new Article { Reference = Contactor, Size = new Dimensions(100, 80, 75) });
        env.Service.InvalidateCatalog();
        rig.Index.BoundsIn(f, it.Id).Width.Should().BeApproximately(100 / 5.0, 1e-9);
        env.Doc.Revision.Should().Be(rev);
    }

    [Fact]
    public void Two_views_of_the_same_face_on_one_folio_index_the_source_once_and_a_vue_less_project_indexes_nothing()
    {
        var rig = new Rig();
        rig.Env.Add(LammeCAD.TestSupport.LayoutKit.View(501, rig.Env.Enc, rig.Env.Folio.Id, LayoutFace.MountingPlate, 10, 200, 20));
        var f = rig.Env.Folio.Id;
        rig.Index.LayoutViewOf(f, Id(11))!.Id.Should().Be(Id(500), "vue de plus petit Id");
        var bare = new LayoutEnv();
        var index = new SceneIndex(bare.Doc, SymbolCatalog()) { Layout = bare.Service };
        index.IsLayoutSource(bare.Folio.Id, Id(11)).Should().BeFalse();
        index.Query(bare.Folio.Id, new Rect2(-100, -100, 1000, 1000)).Should().BeEmpty();
    }

    // ---------- outil de placement ----------

    [Fact]
    public void Place_tool_snaps_to_the_rail_axis_and_assigns_the_rail()
    {
        var rig = new Rig();
        var c = Comp(70, "K70", Contactor);                                      // 45 × 80
        rig.Env.Add(c);
        var tool = new LayoutPlaceTool(rig.Ctx, new LayoutPlaceRequest(LayoutItemKind.Device, c.Id));
        tool.PointerMove(Rig.P(Rig.Paper(400, 117).X, Rig.Paper(400, 117).Y));    // sur le rail (y 100–135)
        tool.RailTarget.Should().Be(Id(100));
        tool.FacePosition.Y.Should().BeApproximately(117.5 - 40, 1e-9, "centre de l'emprise sur l'axe du rail");
        tool.FacePosition.X.Should().BeInRange(25, 525 - 45);
        tool.CurrentSnap!.Value.Kind.Should().Be(SnapKind.Center);
        int steps = rig.Env.Doc.UndoHistory.Count;
        tool.PointerDown(Rig.P(Rig.Paper(400, 117).X, Rig.Paper(400, 117).Y));
        rig.Env.Doc.UndoHistory.Count.Should().Be(steps + 1);
        var placed = tool.Placed!;
        placed.MountedOn.Should().Be(Id(100));
        placed.Position.Y.Should().BeApproximately(77.5, 1e-9);
        rig.Selection.Ids.Should().Equal(placed.Id);
        tool.Completed.Should().BeTrue("un objet existant n'est placé qu'une fois");
        rig.Env.Service.Report.Issues.Should().NotContain(i => i.Subject == placed.Id && i.Kind == LayoutIssueKind.NotOnRail);
    }

    [Fact]
    public void Place_tool_snaps_to_neighbour_edges_then_to_the_5_mm_face_grid()
    {
        var rig = new Rig();
        var c = Comp(70, "K70", null);
        rig.Env.Add(c);
        var req = new LayoutPlaceRequest(LayoutItemKind.Device, c.Id, Size: new Dimensions(40, 40, 20));
        var tool = new LayoutPlaceTool(rig.Ctx, req);
        // Q5 occupe (10–50 ; 600–640) : un appareil de 40 mm dont la gauche est à ~3 mm de la droite de Q5 s'y accroche (tolérance 2 mm papier = 10 mm)
        var p = Rig.Paper(53 + 20, 620);
        tool.PointerMove(Rig.P(p.X, p.Y));
        tool.CurrentSnap!.Value.Kind.Should().Be(SnapKind.Endpoint);
        tool.FacePosition.X.Should().BeApproximately(50, 1e-9);
        // loin de tout voisin : grille de 5 mm
        var q = Rig.Paper(420, 543);
        tool.PointerMove(Rig.P(q.X, q.Y));
        tool.CurrentSnap!.Value.Kind.Should().Be(SnapKind.Grid);
        (tool.FacePosition.X % 5).Should().BeApproximately(0, 1e-9);
        (tool.FacePosition.Y % 5).Should().BeApproximately(0, 1e-9);
        tool.RailTarget.Should().BeNull();
        tool.View!.Id.Should().Be(rig.View.Id);
    }

    [Fact]
    public void Place_tool_preview_rotation_and_outside_clicks()
    {
        var rig = new Rig();
        var c = Comp(70, "K70", Contactor);
        rig.Env.Add(c);
        var tool = new LayoutPlaceTool(rig.Ctx, new LayoutPlaceRequest(LayoutItemKind.Device, c.Id));
        var p = Rig.Paper(300, 500);
        tool.PointerMove(Rig.P(p.X, p.Y));
        var a = tool.Preview.Single().Points;
        Math.Abs(a[1].X - a[0].X).Should().BeApproximately(45 / 5.0, 1e-9);
        tool.KeyDown(ToolKey.Rotate);
        tool.Rotation.Should().Be(Rotation90.R90);
        var b = tool.Preview.Single().Points;
        Math.Abs(b[1].X - b[0].X).Should().BeApproximately(80 / 5.0, 1e-9, "largeur et hauteur échangées");
        // hors de toute face : rien n'est écrit
        int steps = rig.Env.Doc.UndoHistory.Count;
        tool.PointerDown(Rig.P(300, 200));
        rig.Env.Doc.UndoHistory.Count.Should().Be(steps);
        tool.LastError.Should().NotBeEmpty();
        tool.Preview.Should().BeEmpty();
        tool.Completed.Should().BeFalse();
    }

    [Fact]
    public void Place_tool_escape_writes_nothing_and_own_items_keep_the_tool_active()
    {
        var rig = new Rig();
        int steps = rig.Env.Doc.UndoHistory.Count;
        var rail = new LayoutPlaceTool(rig.Ctx, new LayoutPlaceRequest(LayoutItemKind.Rail, Size: new Dimensions(200, 35, 7.5), Article: "DEMO-RAIL-TS35", Label: "R9"));
        var p = Rig.Paper(100, 500);
        rail.PointerMove(Rig.P(p.X, p.Y));
        rail.PointerDown(Rig.P(p.X, p.Y));
        rail.PointerDown(Rig.P(p.X, p.Y + 20));
        rail.Completed.Should().BeFalse();
        rig.Env.Doc.UndoHistory.Count.Should().Be(steps + 2);
        rig.Env.Doc.All<LayoutItem>().Count(i => i.Label == "R9").Should().Be(2);
        rail.KeyDown(ToolKey.Escape);
        rail.Completed.Should().BeTrue();
        rig.Env.Doc.UndoHistory.Count.Should().Be(steps + 2);

        var esc = new LayoutPlaceTool(rig.Ctx, new LayoutPlaceRequest(LayoutItemKind.Accessory, Size: new Dimensions(20, 20, 10)));
        esc.PointerMove(Rig.P(p.X, p.Y));
        esc.KeyDown(ToolKey.Escape);
        rig.Env.Doc.UndoHistory.Count.Should().Be(steps + 2, "Échap annule sans transaction");
    }

    [Fact]
    public void Place_tool_refusal_leaves_the_document_untouched()
    {
        var rig = new Rig();
        var strip = new TerminalStrip { Id = Id(30), Tag = "X1" };
        rig.Env.Add(strip);
        int steps = rig.Env.Doc.UndoHistory.Count;
        var tool = new LayoutPlaceTool(rig.Ctx, new LayoutPlaceRequest(LayoutItemKind.Device, strip.Id));   // un bornier n'est pas un appareil
        var p = Rig.Paper(300, 500);
        tool.PointerDown(Rig.P(p.X, p.Y));
        tool.LastError.Should().Contain("ne peut pas être placé");
        tool.Completed.Should().BeFalse();
        rig.Env.Doc.UndoHistory.Count.Should().Be(steps);
    }

    // ---------- outil de sélection ----------

    [Fact]
    public void Select_tool_drag_converts_paper_to_face_millimetres_in_one_undo_step()
    {
        var rig = new Rig();
        var tool = new SelectTool(rig.Ctx);
        var before = rig.Env.Snapshot();
        int baseline = rig.Env.Doc.UndoHistory.Count;
        var q1 = Rig.Paper(537, 325);                                            // Q1 (512–562 ; 300–350)
        rig.Drag(tool, q1, new Point2(q1.X - 10, q1.Y + 5));                     // papier (−10 ; +5) → face (−50 ; +25)
        rig.Env.Get<LayoutItem>(Id(11)).Position.Should().Be(new Point2(462, 325));
        rig.Env.Doc.UndoHistory.Should().HaveCount(baseline + 1);
        rig.Env.Doc.Undo();
        rig.Env.Snapshot().Should().Equal(before);
    }

    [Fact]
    public void Select_tool_drag_of_a_rail_drags_its_devices_and_of_a_device_updates_its_rail()
    {
        var rig = new Rig();
        var tool = new SelectTool(rig.Ctx);
        int baseline = rig.Env.Doc.UndoHistory.Count;
        var rail = Rig.Paper(450, 117);                                           // sur le rail, loin des appareils
        rig.Drag(tool, rail, new Point2(rail.X, rail.Y + 10));                   // face (0 ; +50)
        rig.Env.Get<LayoutItem>(Id(100)).Position.Should().Be(new Point2(25, 150));
        rig.Env.Get<LayoutItem>(Id(16)).Position.Should().Be(new Point2(100, 155));
        rig.Env.Get<LayoutItem>(Id(16)).MountedOn.Should().Be(Id(100));
        rig.Env.Doc.UndoHistory.Should().HaveCount(baseline + 1);

        rig.Selection.Clear();
        var q6 = Rig.Paper(120, 185);                                             // Q6 (100–140 ; 155–215)
        rig.Drag(tool, q6, new Point2(q6.X + 10, q6.Y));                         // glisse le long du rail : conservé
        rig.Env.Get<LayoutItem>(Id(16)).Position.Should().Be(new Point2(150, 155));
        rig.Env.Get<LayoutItem>(Id(16)).MountedOn.Should().Be(Id(100));
        rig.Selection.Clear();
        var q6b = Rig.Paper(170, 185);
        rig.Drag(tool, q6b, new Point2(q6b.X, q6b.Y + 30));                      // quitte le rail : remis à nul dans la même étape
        rig.Env.Get<LayoutItem>(Id(16)).MountedOn.Should().BeNull();
        rig.Env.Doc.UndoHistory.Should().HaveCount(baseline + 3);
        rig.Env.Doc.Undo();
        rig.Env.Get<LayoutItem>(Id(16)).MountedOn.Should().Be(Id(100));
    }

    [Fact]
    public void Select_tool_window_selection_and_preview_include_layout_items()
    {
        var rig = new Rig();
        var tool = new SelectTool(rig.Ctx);
        tool.PointerDown(Rig.P(15, 15));
        tool.PointerMove(Rig.P(60, 60));
        tool.PointerUp(Rig.P(60, 60));
        rig.Selection.Ids.Should().Contain(new[] { Id(16), Id(17) });
        var c = Rig.Paper(132, 135);
        tool.PointerDown(Rig.P(c.X, c.Y));
        tool.PointerMove(Rig.P(c.X + 5, c.Y));
        tool.PointerMove(Rig.P(c.X + 10, c.Y));
        tool.Preview.Should().NotBeEmpty();
        tool.Cancel();
    }

    [Fact]
    public void Dragging_a_layout_item_without_layout_commands_is_inert()
    {
        var rig = new Rig();
        rig.Ctx.Layout = null;
        var tool = new SelectTool(rig.Ctx);
        var q1 = Rig.Paper(537, 325);
        rig.Drag(tool, q1, new Point2(q1.X - 10, q1.Y));
        rig.Env.Get<LayoutItem>(Id(11)).Position.Should().Be(new Point2(512, 300));
    }
}
