using FluentAssertions;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Exchange.Dxf;
using LammeCAD.Domain.Geometry;
using Xunit;
using static LammeCAD.TestSupport.DxfKit;

namespace LammeCAD.Domain.Tests.Exchange;

/// <summary>Spec P15 L5-c § 5.3 / critères X2, X3, X4 : planificateur d'import DXF (pur).</summary>
public class DxfImportPlannerTests
{
    private static readonly Guid Seed = new("11111111-2222-3333-4444-555555555555");
    private static readonly EntityId FolioId = new(new Guid("aaaaaaaa-0000-0000-0000-000000000001"));

    private static List<Entity> Doc(params Entity[] extra)
    {
        var l = new List<Entity> { new ProjectInfo { Id = EntityId.New() }, new Folio { Id = FolioId, Name = "Folio 1", Number = 1 } };
        l.AddRange(extra);
        return l;
    }

    private static DxfModel Read(string text)
    {
        var r = DxfReader.Read(Bytes(text));
        r.IsOk.Should().BeTrue(r.Error);
        return r.Value!;
    }

    private static DxfImportOptions Mm(Point2? origin = null) => new(FolioId, DxfPlacement.Scale, 1, origin ?? new Point2(0, 0));

    private static DxfImportPlan Plan(string dxf, DxfImportOptions o, List<Entity>? doc = null) => DxfImportPlanner.Plan(Read(dxf), doc ?? Doc(), o, Seed);

    private static IEnumerable<GraphicShape> Shapes(DxfImportPlan p) => p.Added.OfType<GraphicShape>();

    [Fact]
    public void X2_explicit_table_of_expected_entities_and_ignored_counts()
    {
        var file = File(Header("AC1015", 4), "", BlockSection(
                Block("IN", 0, 0, Line("0", 0, 0, 1, 0)),
                Block("OUT", 0, 0, Insert("0", "IN", 5, 0), Line("0", 0, 0, 0, 1))),
            Line("0", 0, 0, 10, 5),
            Ent("LWPOLYLINE", Pair(8, "0"), Pair(90, 3), Pair(70, 0), Pair(10, 0), Pair(20, 0), Pair(42, 1), Pair(10, 10), Pair(20, 0), Pair(10, 10), Pair(20, 10)),
            Circle("0", 5, 5, 3),
            Arc("0", 0, 0, 10, 0, 90),
            Ent("ELLIPSE", Pair(8, "0"), Pt(10, 20, 20), Pt(11, 10, 0), Pair(40, 0.5), Pair(41, 0), Pair(42, 2 * Math.PI)),
            TextEnt("0", 1, 2, 2.5, "K1"),
            Ent("MTEXT", Pair(8, "0"), Pt(10, 0, 50), Pair(40, 2), Pair(71, 7), Pair(1, @"A\PB")),
            Insert("Eq", "OUT", 100, 0, 2, 2, 90),
            Ent("SPLINE", Pair(8, "0")), Ent("HATCH", Pair(8, "0")));
        var plan = Plan(file, Mm(new Point2(10, 200)));
        plan.IsRefused.Should().BeFalse(string.Join(";", plan.Refusals));
        plan.IgnoredCounts.Should().BeEquivalentTo(new Dictionary<string, string> { ["SPLINE"] = "1", ["HATCH"] = "1" });
        plan.NewLayerCount.Should().Be(0);
        plan.Warnings.Should().BeEmpty();

        var shapes = Shapes(plan).ToList();
        shapes.Should().HaveCount(7);
        // 1. LINE
        shapes[0].Kind.Should().Be(ShapeKind.Line);
        shapes[0].Points.Should().Equal(new Point2(10, 200), new Point2(20, 195));
        // 2. LWPOLYLINE à renflement (demi-cercle de (0,0) à (10,0), centre (5,0), côté bas du repère DXF)
        shapes[1].Kind.Should().Be(ShapeKind.Polyline);
        shapes[1].Points[0].Should().Be(new Point2(10, 200));
        shapes[1].Points[^1].Should().Be(new Point2(20, 190));
        shapes[1].Points.Count.Should().BeInRange(6, 3 + 64);
        shapes[1].Points.Should().Contain(p => Math.Abs(p.X - 15) < 0.5 && Math.Abs(p.Y - 205) < 0.1);
        foreach (var p in shapes[1].Points.Take(shapes[1].Points.Count - 1).Skip(0).Where(p => p.Y > 200.0001)) p.DistanceTo(new Point2(15, 200)).Should().BeApproximately(5, 0.05);
        // 3. CIRCLE
        shapes[2].Kind.Should().Be(ShapeKind.Circle);
        (shapes[2].Points[0].X, shapes[2].Points[0].Y, shapes[2].Radius).Should().Be((15, 195, 3));
        // 4. ARC 0 → 90°
        shapes[3].Kind.Should().Be(ShapeKind.Arc);
        (shapes[3].Points[0].X, shapes[3].Points[0].Y, shapes[3].Radius, shapes[3].StartAngle, shapes[3].SweepAngle).Should().Be((10, 200, 10, 270, 90));
        // 5. ELLIPSE → polyligne de 72 segments, fermée par répétition du premier point
        shapes[4].Kind.Should().Be(ShapeKind.Polyline);
        shapes[4].Points.Count.Should().Be(73);
        shapes[4].Points[0].Near(shapes[4].Points[72], 1e-9).Should().BeTrue();
        shapes[4].Points[0].Near(new Point2(10 + 30, 200 - 20), 1e-9).Should().BeTrue();
        // 6. INSERT imbriqué : OUT à (100, 0), échelle 2, rotation 90° ; couche « 0 » du bloc → couche de l'INSERT
        shapes[5].Points.Should().Equal(new Point2(110, 190), new Point2(110, 188));
        shapes[6].Points.Should().Equal(new Point2(110, 200), new Point2(108, 200));
        shapes[5].Layer.Should().Be("Eq");
        shapes[6].Layer.Should().Be("Eq");
        shapes.Take(5).Should().OnlyContain(s => s.Layer == "0");

        var texts = plan.Added.OfType<TextItem>().ToList();
        texts.Should().HaveCount(3);
        texts[0].Text.Should().Be("K1");
        (texts[0].Position.X, texts[0].Position.Y).Should().Be((11, 198));
        texts[0].Height.Should().BeApproximately(2.5 / 0.716, 1e-9);
        texts[0].Anchor.Should().Be(TextAnchor.BottomLeft);
        texts[1].Text.Should().Be("A");
        texts[2].Text.Should().Be("B");
        (texts[1].Position.X, texts[1].Position.Y).Should().Be((10, 150));
        (texts[2].Position.X, texts[2].Position.Y).Should().Be((10, 153), "interligne 1,5 × hauteur vers le bas");
        texts[1].Anchor.Should().Be(TextAnchor.BottomLeft, "attache 7");
        plan.ShapeCount.Should().Be(7);
        plan.TextCount.Should().Be(3);

        plan.Added.Select(e => e.GetType()).Distinct().Should().BeEquivalentTo(new[] { typeof(GraphicShape), typeof(TextItem) }, "I20 : géométrie seulement, dans le folio cible");
        plan.Added.OfType<FolioEntity>().Should().OnlyContain(e => e.FolioId == FolioId);
        plan.Added.OfType<FolioEntity>().Select(e => e.ZOrder).Should().Equal(Enumerable.Range(0, 10), "ordre du fichier conservé, au-dessus de l'existant (vide)");
    }

    [Fact]
    public void X3_units_inch_gives_25_4_mm_and_absent_units_are_reported()
    {
        var inch = Plan(File(Header("AC1015", 1), "", "", Line("0", 0, 0, 1, 0)), Mm());
        Shapes(inch).Single().Points[1].X.Should().BeApproximately(25.4, 1e-9);
        inch.UnitMillimeters.Should().Be(25.4);
        inch.Warnings.Should().BeEmpty();

        var none = Plan(Simple(Line("0", 0, 0, 1, 0)), Mm());
        Shapes(none).Single().Points[1].X.Should().Be(1);
        none.Warnings.Should().ContainSingle(w => w.Contains("unités") && w.Contains("1 mm"));
        var two = Plan(Simple(Line("0", 0, 0, 1, 0)), Mm() with { UnitlessMillimeters = 2 });
        Shapes(two).Single().Points[1].X.Should().Be(2);

        foreach (var (code, mm) in new[] { (2, 304.8), (4, 1.0), (5, 10.0), (6, 1000.0) })
            Plan(File(Header("AC1015", code), "", "", Line("0", 0, 0, 1, 0)), Mm()).UnitMillimeters.Should().Be(mm);
        Plan(File(Header("AC1015", 9), "", "", Line("0", 0, 0, 1, 0)), Mm()).Warnings.Should().ContainSingle(w => w.Contains("INSUNITS"));
    }

    [Fact]
    public void Scale_option_multiplies_after_units()
    {
        var p = Plan(File(Header("AC1015", 1), "", "", Line("0", 0, 0, 1, 0)), Mm() with { Scale = 2 });
        Shapes(p).Single().Points[1].X.Should().BeApproximately(50.8, 1e-9);
    }

    [Fact]
    public void Fit_scales_uniformly_into_the_inner_area_and_centers()
    {
        var p = Plan(Simple(Line("0", 0, 0, 100, 50)), new DxfImportOptions(FolioId));
        var l = Shapes(p).Single();
        l.Points[0].Near(new Point2(15, 246), 1e-9).Should().BeTrue();   // A3 420 × 297, marge 15 : s = 3,9
        l.Points[1].Near(new Point2(405, 51), 1e-9).Should().BeTrue();
        p.Warnings.Should().NotContain(w => w.Contains("hors"));
        var tall = Plan(Simple(Line("0", 0, 0, 10, 100)), new DxfImportOptions(FolioId));
        Shapes(tall).Single().Points[0].Y.Should().BeApproximately(297 - 15, 1e-9);
        Shapes(tall).Single().Points[1].Y.Should().BeApproximately(15, 1e-9);
    }

    [Fact]
    public void Fit_of_a_single_point_does_not_divide_by_zero()
    {
        var p = Plan(Simple(Ent("CIRCLE", Pair(8, "0"), Pt(10, 5, 5), Pair(40, 1))), new DxfImportOptions(FolioId));
        p.IsRefused.Should().BeFalse();
        Shapes(p).Single().Radius.Should().BeGreaterThan(0);
        Plan(Simple(TextEnt("0", 5, 5, 2, "x")), new DxfImportOptions(FolioId)).IsRefused.Should().BeFalse("un texte seul : emprise nulle");
    }

    [Fact]
    public void X4_layers_new_definitions_reserved_prefixes_existing_untouched_unused_not_created()
    {
        var existing = new LayerDefinition { Id = EntityId.New(), Name = "Puissance", Visible = false, Color = 0xFF123456 };
        var file = File(Header(), LayerTable(("Murs", -1, 0), ("VC_X", 5, 0), ("Puissance", 3, 0), ("Vide", 2, 0), ("Gel", 6, 1), ("Gris", 8, 0), ("Blanc", 7, 0), ("Index", 40, 0), ("gen.sld", 4, 0)), "",
            Line("Murs", 0, 0, 10, 0), Line("VC_X", 0, 5, 10, 5), Line("Puissance", 0, 10, 10, 10), Line("Gel", 0, 15, 10, 15), Line("Gris", 0, 20, 10, 20),
            Line("Blanc", 0, 25, 10, 25), Line("Index", 0, 30, 10, 30), Line("gen.sld", 0, 35, 10, 35));
        var doc = Doc(existing);
        var plan = DxfImportPlanner.Plan(Read(file), doc, Mm(), Seed);
        plan.IsRefused.Should().BeFalse(string.Join(";", plan.Refusals));
        var defs = plan.Added.OfType<LayerDefinition>().ToDictionary(d => d.Name);
        defs.Keys.Should().BeEquivalentTo("Murs", "DXF-VC_X", "Gel", "Gris", "Blanc", "Index", "DXF-gen.sld");
        defs.Should().NotContainKey("Puissance").And.NotContainKey("Vide");
        (defs["Murs"].Visible, defs["Murs"].Color, defs["Murs"].Locked).Should().Be((false, (uint?)0xFFFF0000, false));
        defs["DXF-VC_X"].Color.Should().Be(0xFF0000FF);
        defs["Gel"].Visible.Should().BeFalse("gelé (bit 1)");
        defs["Gris"].Color.Should().Be(0xFF414141);
        defs["Blanc"].Color.Should().BeNull("ACI 7");
        defs["Index"].Color.Should().BeNull("ACI 40");
        plan.NewLayerCount.Should().Be(7);
        plan.IgnoredCounts.Should().Contain(new KeyValuePair<string, string>("COLOR", "1"));
        Shapes(plan).Select(s => s.Layer).Should().Equal("Murs", "DXF-VC_X", "Puissance", "Gel", "Gris", "Blanc", "Index", "DXF-gen.sld");
        doc.OfType<LayerDefinition>().Single().Should().Be(existing, "le document n'est pas touché");
    }

    [Fact]
    public void Existing_layer_is_matched_case_insensitively_and_keeps_its_own_casing()
    {
        var plan = Plan(Simple(Line("puissance", 0, 0, 1, 1)), Mm(), Doc(new LayerDefinition { Id = EntityId.New(), Name = "Puissance" }));
        Shapes(plan).Single().Layer.Should().Be("Puissance");
        plan.Added.OfType<LayerDefinition>().Should().BeEmpty();
    }

    [Fact]
    public void Layer_modes_prefix_single_and_invalid_names()
    {
        var file = File(Header(), LayerTable(("A", 1, 0), ("a", 2, 0), ("0", 7, 0)), "", Line("A", 0, 0, 1, 1), Line("a", 0, 0, 2, 2), Line("0", 0, 0, 3, 3));
        var keep = DxfImportPlanner.Plan(Read(file), Doc(), Mm(), Seed);
        keep.Warnings.Should().ContainSingle(w => w.Contains("fusionnés"));
        keep.Added.OfType<LayerDefinition>().Should().ContainSingle(d => d.Name == "A" && d.Color == 0xFFFF0000);
        Shapes(keep).Select(s => s.Layer).Should().Equal("A", "A", "0");

        var prefix = DxfImportPlanner.Plan(Read(file), Doc(), Mm() with { Layers = DxfLayerMode.Prefix, Prefix = "P-" }, Seed);
        Shapes(prefix).Select(s => s.Layer).Should().Equal("P-A", "P-A", "P-0");

        var single = DxfImportPlanner.Plan(Read(file), Doc(), Mm() with { Layers = DxfLayerMode.Single, SingleLayer = "Import" }, Seed);
        Shapes(single).Select(s => s.Layer).Should().OnlyContain(l => l == "Import");
        single.Added.OfType<LayerDefinition>().Should().BeEmpty("calque choisi par l'utilisateur : nom implicite");

        var reservedSingle = DxfImportPlanner.Plan(Read(file), Doc(), Mm() with { Layers = DxfLayerMode.Single, SingleLayer = "VC_X" }, Seed);
        reservedSingle.IsRefused.Should().BeTrue();

        var weird = File(Header(), "", "", Line("a\u0007b", 0, 0, 1, 1), Line("   ", 0, 0, 2, 2), Line(new string('x', 100), 0, 0, 3, 3));
        var w = DxfImportPlanner.Plan(Read(weird), Doc(), Mm(), Seed);
        Shapes(w).Select(s => s.Layer).Should().Equal("ab", "DXF-1", new string('x', 64));
    }

    [Fact]
    public void Reserved_prefixes_are_prefixed_whatever_the_case_and_the_prefix_mode_cannot_reach_them()
    {
        var file = File(Header(), "", "", Line("vc_wires", 0, 0, 1, 1), Line("GEN.sld", 0, 0, 2, 2), Line("Gen.x", 0, 0, 3, 3));
        var keep = DxfImportPlanner.Plan(Read(file), Doc(), Mm(), Seed);
        Shapes(keep).Select(s => s.Layer).Should().Equal("DXF-vc_wires", "DXF-GEN.sld", "DXF-Gen.x");
        var viaPrefix = DxfImportPlanner.Plan(Read(file), Doc(), Mm() with { Layers = DxfLayerMode.Prefix, Prefix = "VC_" }, Seed);
        Shapes(viaPrefix).Should().OnlyContain(s => s.Layer.StartsWith("DXF-VC_", StringComparison.Ordinal));
        var viaEmptyPrefix = DxfImportPlanner.Plan(Read(file), Doc(), Mm() with { Layers = DxfLayerMode.Prefix, Prefix = "" }, Seed);
        Shapes(viaEmptyPrefix).Should().OnlyContain(s => s.Layer.StartsWith("DXF-", StringComparison.Ordinal));
        foreach (var l in keep.Added.Concat(viaPrefix.Added).OfType<FolioEntity>()) LammeCAD.Domain.Layers.LayerTable.CheckName(l.Layer).Should().BeNull();
    }

    [Fact]
    public void More_than_the_layer_limit_after_import_is_refused_entirely()
    {
        var existing = Enumerable.Range(0, 999).Select(i => (Entity)new LayerDefinition { Id = EntityId.New(), Name = "L" + i }).ToArray();
        var file = File(Header(), "", "", Line("N1", 0, 0, 1, 1), Line("N2", 0, 0, 1, 1));
        var plan = DxfImportPlanner.Plan(Read(file), Doc(existing), Mm(), Seed);   // 1 (« 0 ») + 999 + 2 > 1000
        plan.IsRefused.Should().BeTrue();
        plan.Added.Should().BeEmpty();
    }

    [Fact]
    public void Colors_widths_and_line_types_follow_the_rules()
    {
        var file = File(Header(), "", BlockSection(Block("B", 0, 0, Line("0", 0, 0, 1, 0, Pair(62, 0), Pair(6, "BYBLOCK"), Pair(370, -2)))),
            Line("0", 0, 0, 1, 0),
            Line("0", 0, 1, 1, 1, Pair(62, 1), Pair(370, 100), Pair(6, "DASHED")),
            Line("0", 0, 2, 1, 2, Pair(62, 7), Pair(370, 5), Pair(6, "CENTER2")),
            Line("0", 0, 3, 1, 3, Pair(62, 40), Pair(370, 500), Pair(6, "DOT")),
            Line("0", 0, 4, 1, 4, Pair(62, 3), Pair(420, 0x123456), Pair(6, "HIDDEN")),
            Line("0", 0, 5, 1, 5, Pair(62, 8), Pair(370, -3), Pair(6, "WEIRD")),
            Insert("0", "B", 0, 6, 1, 1, 0, Pair(62, 5), Pair(370, 30), Pair(6, "DASHDOT")),
            Insert("0", "B", 0, 7));
        var p = Plan(file, Mm());
        var s = Shapes(p).ToList();
        s[0].Stroke.Should().Be(new Stroke(0.25, 0xFF000000, DashStyle.Solid), "BYLAYER : noir, 0,25, trait plein");
        s[1].Stroke.Should().Be(new Stroke(1.0, 0xFFFF0000, DashStyle.Dash));
        s[2].Stroke.Should().Be(new Stroke(0.05, 0xFF000000, DashStyle.DashDot), "ACI 7 noir ; épaisseur bornée à 0,05 ; CENTER");
        s[3].Stroke.Should().Be(new Stroke(2.0, 0xFF000000, DashStyle.Dot), "ACI 40 : noir ; épaisseur bornée à 2");
        s[4].Stroke.Should().Be(new Stroke(0.25, 0xFF123456, DashStyle.Dash), "couleur vraie prioritaire");
        s[5].Stroke.Should().Be(new Stroke(0.25, 0xFF414141, DashStyle.Solid));
        s[6].Stroke.Should().Be(new Stroke(0.3, 0xFF0000FF, DashStyle.DashDot), "BYBLOCK : couleur, épaisseur et type de l'INSERT");
        s[7].Stroke.Should().Be(new Stroke(0.25, 0xFF000000, DashStyle.Solid), "BYBLOCK d'un INSERT BYLAYER");
        p.IgnoredCounts.Should().Contain(new KeyValuePair<string, string>("COLOR", "1"));
    }

    [Fact]
    public void Text_height_is_clamped_and_reported_and_alignment_maps_to_anchors()
    {
        var file = Simple(TextEnt("0", 0, 0, 0.1, "petit"), TextEnt("0", 0, 10, 1000, "grand"),
            TextEnt("0", 0, 20, 2, "c", Pair(72, 1), Pair(73, 2), Pt(11, 5, 20)), TextEnt("0", 0, 30, 2, "tr", Pair(72, 2), Pair(73, 3), Pt(11, 9, 30)),
            TextEnt("0", 0, 40, 2, "mid", Pair(72, 4), Pair(73, 0), Pt(11, 9, 40)));
        var p = Plan(file, Mm());
        var t = p.Added.OfType<TextItem>().ToList();
        t[0].Height.Should().Be(0.5);
        t[1].Height.Should().Be(100);
        p.Warnings.Should().ContainSingle(w => w.Contains("hauteur"));
        t[2].Anchor.Should().Be(TextAnchor.Center);
        t[3].Anchor.Should().Be(TextAnchor.TopRight);
        t[4].Anchor.Should().Be(TextAnchor.Center);
        t[2].Position.X.Should().Be(5, "point d'alignement");
    }

    [Fact]
    public void Text_rotation_is_mirrored_by_the_y_flip_and_normalized()
    {
        var p = Plan(Simple(TextEnt("0", 0, 0, 2, "r", Pair(50, 330)), TextEnt("0", 0, 0, 2, "z", Pair(50, 0))), Mm());
        var t = p.Added.OfType<TextItem>().ToList();
        t[0].Angle.Should().BeApproximately(30, 1e-6);
        t[1].Angle.Should().Be(0);
    }

    [Fact]
    public void Arc_angles_follow_the_y_down_frame_and_a_full_turn_becomes_a_circle()
    {
        var p = Plan(Simple(Arc("0", 0, 0, 5, 30, 120), Arc("0", 0, 0, 5, 350, 10), Arc("0", 0, 0, 5, 0, 360), Arc("0", 0, 0, 5, 45, 45)), Mm());
        var s = Shapes(p).ToList();
        (s[0].StartAngle, s[0].SweepAngle).Should().Be((240, 90));
        (s[1].StartAngle, s[1].SweepAngle).Should().Be((350, 20));
        s[2].Kind.Should().Be(ShapeKind.Circle);
        s[3].Kind.Should().Be(ShapeKind.Circle);
    }

    [Fact]
    public void Mirrored_and_non_uniform_insert_keep_circles_or_become_polylines()
    {
        var file = File(Header(), "", BlockSection(Block("C", 0, 0, Circle("0", 1, 0, 1), Arc("0", 0, 0, 2, 0, 90))),
            Insert("0", "C", 10, 10, -1, 1, 0), Insert("0", "C", 0, 0, 2, 1, 0));
        var s = Shapes(Plan(file, Mm())).ToList();
        s[0].Kind.Should().Be(ShapeKind.Circle);
        s[0].Points[0].X.Should().BeApproximately(9, 1e-9);
        s[1].Kind.Should().Be(ShapeKind.Arc);
        // arc 0→90° miroir en X : de 90° à 180° dans le repère DXF ; centre (10, 10) → mm (10, -10)
        s[1].Points[0].X.Should().BeApproximately(10, 1e-9);
        s[2].Kind.Should().Be(ShapeKind.Polyline, "échelle non uniforme : le cercle devient une polyligne");
        s[3].Kind.Should().Be(ShapeKind.Polyline);
    }

    [Fact]
    public void Extrusion_minus_z_mirrors_x_for_object_coordinate_entities()
    {
        var p = Plan(Simple(Ent("CIRCLE", Pair(8, "0"), Pt(10, 5, 2), Pair(40, 1), Pair(210, 0), Pair(220, 0), Pair(230, -1))), Mm());
        Shapes(p).Single().Points[0].X.Should().Be(-5);
    }

    [Fact]
    public void Insert_array_cells_are_spaced_in_the_rotated_frame()
    {
        var file = File(Header(), "", BlockSection(Block("P", 0, 0, Line("0", 0, 0, 1, 0))),
            Ent("INSERT", Pair(8, "0"), Pair(2, "P"), Pt(10, 0, 0), Pair(50, 90), Pair(70, 2), Pair(71, 2), Pair(44, 10), Pair(45, 20)));
        var s = Shapes(Plan(file, Mm())).ToList();
        s.Should().HaveCount(4);
        // rotation 90° : colonne → +Y DXF, rangée → -X DXF ; (0,0) → (0,0)
        s[0].Points[0].Near(new Point2(0, 0), 1e-9).Should().BeTrue();
        s[1].Points[0].Near(new Point2(0, -10), 1e-9).Should().BeTrue();
        s[2].Points[0].Near(new Point2(-20, 0), 1e-9).Should().BeTrue();
    }

    [Fact]
    public void Attributes_are_texts_in_container_coordinates()
    {
        var file = File(Header(), "", BlockSection(Block("P", 0, 0, Line("0", 0, 0, 1, 0))),
            Ent("INSERT", Pair(8, "0"), Pair(2, "P"), Pt(10, 100, 0), Pair(41, 3), Pair(42, 3), Pair(66, 1)),
            Ent("ATTRIB", Pair(8, "0"), Pt(10, 50, 0), Pair(40, 2), Pair(1, "V")), Ent("SEQEND"));
        var p = Plan(file, Mm());
        p.Added.OfType<TextItem>().Single().Position.X.Should().Be(50);
        Shapes(p).Single().Points[1].X.Should().Be(103);
    }

    [Fact]
    public void Entities_outside_the_sheet_are_accepted_counted_and_reported()
    {
        var p = Plan(Simple(Line("0", -10, 0, 500, 0), Line("0", 5, 5, 6, 6)), Mm(new Point2(0, 100)));
        p.IsRefused.Should().BeFalse();
        p.ShapeCount.Should().Be(2);
        p.Warnings.Should().ContainSingle(w => w.Contains("hors de la feuille") && w.Contains("1 "));
    }

    [Fact]
    public void New_folio_is_created_with_defaults_kind_other_and_next_number_and_a_clean_name()
    {
        var info = new ProjectInfo { Id = EntityId.New(), Settings = new ValueMap(new[] { new KeyValuePair<string, string>("folio.width", "297"), new KeyValuePair<string, string>("folio.height", "210") }) };
        var doc = new List<Entity> { info, new Folio { Id = FolioId, Number = 7 } };
        var plan = DxfImportPlanner.Plan(Read(Simple(Line("0", 0, 0, 10, 10))), doc, new DxfImportOptions(null) { FolioName = "pl\u0007an  " }, Seed);
        plan.NewFolio.Should().BeTrue();
        var folio = (Folio)plan.Added[0];
        (folio.Kind, folio.Number, folio.Name).Should().Be((FolioKind.Other, 8, "plan"));
        plan.FolioId.Should().Be(folio.Id);
        plan.Added.OfType<FolioEntity>().Should().OnlyContain(e => e.FolioId == folio.Id);
        plan.Added.OfType<FolioEntity>().First().ZOrder.Should().Be(0);
    }

    [Fact]
    public void Z_order_goes_above_existing_content_of_the_target_folio()
    {
        var other = new TextItem { Id = EntityId.New(), FolioId = FolioId, ZOrder = 41, Text = "x" };
        var plan = Plan(Simple(Line("0", 0, 0, 1, 1)), Mm(), Doc(other));
        Shapes(plan).Single().ZOrder.Should().Be(42);
    }

    [Fact]
    public void Plan_is_pure_deterministic_and_independent_of_document_order()
    {
        var file = Simple(Line("0", 0, 0, 5, 5), Circle("N", 3, 3, 1), TextEnt("0", 1, 1, 2, "t"));
        var doc = Doc(new LayerDefinition { Id = EntityId.New(), Name = "Z" }, new TextItem { Id = EntityId.New(), FolioId = FolioId, ZOrder = 3 });
        var a = DxfImportPlanner.Plan(Read(file), doc, new DxfImportOptions(FolioId), Seed);
        var b = DxfImportPlanner.Plan(Read(file), Enumerable.Reverse(doc).ToList(), new DxfImportOptions(FolioId), Seed);
        a.Added.Should().Equal(b.Added);
        a.Should().Be(a with { Revision = 0 });
        var other = DxfImportPlanner.Plan(Read(file), doc, new DxfImportOptions(FolioId), Guid.NewGuid());
        other.Added.Select(e => e.Id).Should().NotIntersectWith(a.Added.Select(e => e.Id));
        var again = DxfImportPlanner.Plan(Read(file), doc, new DxfImportOptions(FolioId), Seed);
        again.Added.Select(e => e.Id).Should().Equal(a.Added.Select(e => e.Id));
    }

    [Fact]
    public void Refusals_leave_no_entity()
    {
        var model = Read(Simple(Line("0", 0, 0, 1, 1)));
        foreach (var o in new[]
        {
            new DxfImportOptions(EntityId.New()),                              // folio cible absent
            Mm() with { Scale = 0 }, Mm() with { Scale = double.NaN }, Mm() with { Scale = 1e9 },
            Mm() with { UnitlessMillimeters = -1 },
            Mm() with { Origin = new Point2(double.PositiveInfinity, 0) },
            Mm() with { Layers = DxfLayerMode.Single, SingleLayer = "gen.x" },
            Mm() with { Layers = DxfLayerMode.Single, SingleLayer = "" },
        })
        {
            var plan = DxfImportPlanner.Plan(model, Doc(), o, Seed);
            plan.IsRefused.Should().BeTrue(o.ToString());
            plan.Added.Should().BeEmpty();
        }
        DxfImportPlanner.Plan(Read(Simple(Ent("SPLINE", Pair(8, "0")))), Doc(), Mm(), Seed).IsRefused.Should().BeTrue("rien à importer");
        var huge = DxfImportPlanner.Plan(Read(Simple(Line("0", 0, 0, 1e9, 1e9))), Doc(), Mm() with { Scale = 1e6 }, Seed);
        huge.IsRefused.Should().BeTrue("coordonnées hors limites après placement");
    }

    [Fact]
    public void Hand_built_model_beyond_the_expansion_bounds_is_refused_by_the_planner_too()
    {
        var leaf = new DxfBlock("L", new DxfPoint(0, 0), new DxfEntity[] { new DxfLine(new DxfPoint(0, 0), new DxfPoint(1, 1)) }, new Dictionary<string, int>());
        var mid = new DxfBlock("M", new DxfPoint(0, 0), new DxfEntity[] { new DxfInsert("L", new DxfPoint(0, 0), 1, 1, 0, 100, 1, 1, 1, Array.Empty<DxfText>()) }, new Dictionary<string, int>());
        var top = new DxfBlock("T", new DxfPoint(0, 0), new DxfEntity[] { new DxfInsert("M", new DxfPoint(0, 0), 1, 1, 0, 100, 1, 1, 1, Array.Empty<DxfText>()) }, new Dictionary<string, int>());
        var model = DxfModel.Empty with
        {
            Blocks = new Dictionary<string, DxfBlock>(StringComparer.OrdinalIgnoreCase) { ["L"] = leaf, ["M"] = mid, ["T"] = top },
            Entities = new DxfEntity[] { new DxfInsert("T", new DxfPoint(0, 0), 1, 1, 0, 3, 1, 1, 1, Array.Empty<DxfText>()) },
        };
        var plan = DxfImportPlanner.Plan(model, Doc(), Mm(), Seed);   // 3 × 100 × 100 = 30 000 > 20 000
        plan.IsRefused.Should().BeTrue();
        plan.Refusals.Should().ContainSingle(r => r.Contains("20000"));
    }

    [Fact]
    public void Only_graphics_are_ever_created()
    {
        var file = Simple(Line("0", 0, 0, 1, 1), TextEnt("0", 0, 0, 2, "K1"), Circle("0", 0, 0, 1));
        var plan = Plan(file, new DxfImportOptions(null));
        plan.Added.Should().OnlyContain(e => e is Folio || e is GraphicShape || e is TextItem || e is LayerDefinition);
        plan.Added.Should().NotContain(e => e is Wire || e is SymbolInstance || e is Component);
    }

    // ---------- revue L5-c : B1 (temps borné), M1 (compteurs d'ignorés), M2 (X7/X8 sur Plan) ----------

    private static DxfInsert Ins(string block, int cols = 1, int rows = 1) =>
        new(block, new DxfPoint(0, 0), 1, 1, 0, cols, rows, 1, 1, Array.Empty<DxfText>());

    private static DxfBlock Blk(string name, IReadOnlyDictionary<string, int>? ignored, params DxfEntity[] ents) =>
        new(name, new DxfPoint(0, 0), ents, ignored ?? new Dictionary<string, int>());

    private static DxfModel Model(IEnumerable<DxfBlock> blocks, params DxfEntity[] entities)
    {
        var d = new Dictionary<string, DxfBlock>(StringComparer.OrdinalIgnoreCase);
        foreach (var b in blocks) d[b.Name] = b;
        return new DxfModel("AC1015", 4, Array.Empty<DxfLayer>(), d, entities, new Dictionary<string, int>(), Array.Empty<string>());
    }

    private static DxfImportPlan PlanModel(DxfModel m) => DxfImportPlanner.Plan(m, Doc(), Mm(), Seed);

    private static DxfModel NestedMinsert(int levels, DxfBlock leaf)
    {
        var blocks = new List<DxfBlock> { leaf };
        string prev = leaf.Name;
        for (int i = 1; i <= levels; i++)
        {
            blocks.Add(Blk("B" + i, null, Ins(prev, 1000)));
            prev = "B" + i;
        }
        return Model(blocks, new DxfLine(new DxfPoint(0, 0), new DxfPoint(1, 1)), Ins(prev, 1000));
    }

    [Theory]
    [InlineData(3)]
    [InlineData(7)]
    public void X7_nested_minsert_of_an_empty_block_is_refused_in_bounded_time(int levels)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var plan = PlanModel(NestedMinsert(levels, Blk("B0", null)));
        sw.Stop();
        plan.IsRefused.Should().BeTrue();
        plan.Added.Should().BeEmpty("refus total, sans troncature");
        plan.Refusals.Should().Contain(r => r.Contains("parcourir"));
        sw.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(2));
    }

    [Fact]
    public void X7_nested_minsert_of_a_block_with_only_ignored_entities_is_refused_in_bounded_time()
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var plan = PlanModel(NestedMinsert(7, Blk("B0", new Dictionary<string, int> { ["SPLINE"] = 1 })));
        sw.Stop();
        plan.IsRefused.Should().BeTrue();
        plan.Added.Should().BeEmpty();
        sw.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(2));
    }

    [Fact]
    public void X7_nested_minsert_of_a_missing_block_is_refused_in_bounded_time()
    {
        var blocks = new List<DxfBlock> { Blk("B1", null, Ins("ABSENT", 1000)) };
        for (int i = 2; i <= 6; i++) blocks.Add(Blk("B" + i, null, Ins("B" + (i - 1), 1000)));
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var plan = PlanModel(Model(blocks, Ins("B6", 1000)));
        sw.Stop();
        plan.IsRefused.Should().BeTrue();
        sw.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(2));
    }

    [Fact]
    public void M1_ignored_counts_are_exact_in_nested_blocks_and_for_absent_blocks()
    {
        var c = Blk("C", new Dictionary<string, int> { ["SPLINE"] = 1 }, new DxfLine(new DxfPoint(0, 0), new DxfPoint(1, 0)));
        var b = Blk("B", null, Ins("C"), Ins("MISSING"));
        var plan = PlanModel(Model(new[] { c, b }, Ins("B", 10)));
        plan.IsRefused.Should().BeFalse(string.Join(";", plan.Refusals));
        Shapes(plan).Should().HaveCount(10);
        plan.IgnoredCounts.Should().BeEquivalentTo(new Dictionary<string, string> { ["SPLINE"] = "10", ["INSERT"] = "10" });
    }

    [Fact]
    public void M1_two_levels_of_three_cells_count_nine_ignored_hatches()
    {
        var a = Blk("A", new Dictionary<string, int> { ["HATCH"] = 1 }, new DxfLine(new DxfPoint(0, 0), new DxfPoint(1, 0)));
        var mid = Blk("MID", null, Ins("A", 3));
        var plan = PlanModel(Model(new[] { a, mid }, Ins("MID", 3)));
        plan.IsRefused.Should().BeFalse(string.Join(";", plan.Refusals));
        plan.IgnoredCounts.Should().BeEquivalentTo(new Dictionary<string, string> { ["HATCH"] = "9" });
    }

    [Fact]
    public void X8_block_section_mutations_never_throw_and_plan_stays_bounded()
    {
        var rnd = new Random(7);
        string[] names = { "A", "B", "a", "", "B\u0000", new string('x', 500), "0" };
        int[] counts = { -5, 0, 1, 2, 1000, 1001, int.MaxValue, int.MinValue };
        double[] spacings = { 0, -1, 1e9, double.MaxValue / 4, 1e-300 };
        var sw = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < 2000; i++)
        {
            var blocks = new List<DxfBlock>();
            foreach (var n in new[] { "A", "B" })
            {
                var ents = new List<DxfEntity>();
                for (int k = rnd.Next(3); k >= 0; k--)
                    ents.Add(new DxfInsert(names[rnd.Next(names.Length)], new DxfPoint(rnd.Next(-5, 5), 0), spacings[rnd.Next(spacings.Length)], spacings[rnd.Next(spacings.Length)], rnd.Next(720),
                        counts[rnd.Next(counts.Length)], counts[rnd.Next(counts.Length)], spacings[rnd.Next(spacings.Length)], spacings[rnd.Next(spacings.Length)], Array.Empty<DxfText>()));
                if (rnd.Next(2) == 0) ents.Add(new DxfLine(new DxfPoint(0, 0), new DxfPoint(1, 1)));
                blocks.Add(Blk(n, rnd.Next(2) == 0 ? new Dictionary<string, int> { ["SPLINE"] = 1 } : null, ents.ToArray()));
            }
            var m = Model(blocks, Ins("A", counts[rnd.Next(counts.Length)]), Ins("B", 1, counts[rnd.Next(counts.Length)]));
            var plan = PlanModel(m);
            if (plan.IsRefused) plan.Added.Should().BeEmpty();
            else Shapes(plan).Should().OnlyContain(s => s.Points.All(p => double.IsFinite(p.X) && double.IsFinite(p.Y)));
        }
        sw.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(30));
    }
}
