using FluentAssertions;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Exchange;
using LammeCAD.Domain;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Exchange.Dxf;
using LammeCAD.Domain.Geometry;
using LammeCAD.Infrastructure.Export;
using LammeCAD.Infrastructure.Import;
using Xunit;

namespace LammeCAD.Infrastructure.Tests;

/// <summary>Spec P15 L5-c critère X1 : aller-retour <see cref="DxfExport"/> puis import (aucun DXF de tiers : le fichier est écrit par l'export).</summary>
public sealed class DxfRoundTripTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "lammecad-rt-" + Guid.NewGuid().ToString("N"));

    public DxfRoundTripTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, true);

    private static double Norm(double a) => ((a % 360) + 360) % 360;

    private static readonly uint Red = 0xFFFF0000, Black = 0xFF000000;

    private static FolioDrawing Drawing(EntityId folio) => new(folio, 420, 297, new DrawItem[]
    {
        new DrawLine("Dessin", Red, 0.35, DashStyle.Solid, new Point2(10, 20), new Point2(110.5, 60.25)),
        new DrawPolyline("Dessin", Black, 0.25, DashStyle.Solid, ValueList.Of(new Point2(30, 30), new Point2(60, 30), new Point2(60, 70)), false, false),
        new DrawPolyline("Cadre", Black, 0.25, DashStyle.Solid, ValueList.Of(new Point2(200, 100), new Point2(250, 100), new Point2(250, 140), new Point2(200, 140)), true, false),
        new DrawCircle("Dessin", Black, 0.25, DashStyle.Solid, new Point2(100, 80), 12.5, false),
        new DrawArc("Dessin", Black, 0.25, DashStyle.Solid, new Point2(50, 150), 20, 30, 90),
        new DrawArc("Dessin", Black, 0.25, DashStyle.Solid, new Point2(150, 150), 20, 350, 20),
        new DrawText("Textes", Black, 0, DashStyle.Solid, new Point2(30, 40), "K1", 3.5, 0, TextAnchor.BottomLeft, false),
        new DrawText("Textes", Black, 0, DashStyle.Solid, new Point2(300, 200), "Moteur é", 5, 90, TextAnchor.Center, false),
        new DrawText("Textes", Black, 0, DashStyle.Solid, new Point2(310, 220), "100% \\ fin", 2.5, 0, TextAnchor.TopRight, false),
    }.ToValueList());

    [Fact]
    public void X1_export_then_import_gives_equal_shapes_and_texts_and_keeps_the_layers()
    {
        var doc = ProjectDocument.CreateNew("RT");
        var folio = doc.Folios.First();
        var path = Path.Combine(_dir, "folio.dxf");
        DxfExport.WriteFile(Drawing(folio.Id), path, new DxfOptions());

        var svc = new DxfImportService(doc, new DxfFileSource());
        var preview = svc.Preview(path, new DxfImportOptions(folio.Id, DxfPlacement.Scale, 1, new Point2(0, 297)));
        preview.Plan.IsRefused.Should().BeFalse(string.Join(";", preview.Plan.Refusals));
        preview.Plan.Warnings.Should().ContainSingle(w => w.Contains("unités"), "R12 : pas de $INSUNITS, 1 unité = 1 mm");
        svc.Apply(preview);

        var shapes = doc.EntitiesOf(folio.Id).OfType<GraphicShape>().OrderBy(s => s.ZOrder).ToList();
        shapes.Should().HaveCount(6);
        var line = shapes[0];
        line.Kind.Should().Be(ShapeKind.Line);
        line.Points[0].Near(new Point2(10, 20), 1e-3).Should().BeTrue();
        line.Points[1].Near(new Point2(110.5, 60.25), 1e-3).Should().BeTrue();
        line.Stroke.Color.Should().Be(Red);
        shapes[1].Kind.Should().Be(ShapeKind.Polyline);
        shapes[1].Points.Count.Should().Be(3);
        shapes[1].Points[2].Near(new Point2(60, 70), 1e-3).Should().BeTrue();
        shapes[2].Kind.Should().Be(ShapeKind.Polyline);
        shapes[2].Points.Count.Should().Be(5, "fermée : premier point répété");
        shapes[2].Points[4].Near(new Point2(200, 100), 1e-3).Should().BeTrue();
        var c = shapes[3];
        c.Kind.Should().Be(ShapeKind.Circle);
        c.Points[0].Near(new Point2(100, 80), 1e-3).Should().BeTrue();
        c.Radius.Should().BeApproximately(12.5, 1e-3);
        var a1 = shapes[4];
        a1.Kind.Should().Be(ShapeKind.Arc);
        a1.Points[0].Near(new Point2(50, 150), 1e-3).Should().BeTrue();
        (a1.Radius, Norm(a1.StartAngle), a1.SweepAngle).Should().BeEquivalentTo((20.0, 30.0, 90.0), o => o.Using<double>(x => x.Subject.Should().BeApproximately(x.Expectation, 1e-3)).WhenTypeIs<double>());
        Norm(shapes[5].StartAngle).Should().BeApproximately(350, 1e-3);
        shapes[5].SweepAngle.Should().BeApproximately(20, 1e-3);

        var texts = doc.EntitiesOf(folio.Id).OfType<TextItem>().OrderBy(t => t.ZOrder).ToList();
        texts.Select(t => t.Text).Should().Equal("K1", "Moteur é", "100% \\ fin");
        texts[0].Position.Near(new Point2(30, 40), 1e-3).Should().BeTrue();
        texts[0].Height.Should().BeApproximately(3.5, 1e-3);
        texts[0].Anchor.Should().Be(TextAnchor.BottomLeft);
        texts[1].Position.Near(new Point2(300, 200), 1e-3).Should().BeTrue();
        Norm(texts[1].Angle).Should().BeApproximately(90, 1e-3);
        texts[1].Anchor.Should().Be(TextAnchor.Center);
        texts[1].Height.Should().BeApproximately(5, 1e-3);
        texts[2].Anchor.Should().Be(TextAnchor.TopRight);

        // calques conservés (noms repliés par l'export : « U_<NOM> » en majuscules ASCII)
        shapes.Select(s => s.Layer).Distinct().Should().BeEquivalentTo(DxfExport.FoldLayer("U_Dessin"), DxfExport.FoldLayer("U_Cadre"));
        texts.Select(t => t.Layer).Distinct().Should().Equal(DxfExport.FoldLayer("U_Textes"));
        doc.All<LayerDefinition>().Select(l => l.Name).Should().BeEquivalentTo("U_DESSIN", "U_CADRE", "U_TEXTES");
    }

    [Fact]
    public void Imported_text_height_ratio_is_the_exporters_cap_height_ratio()
    {
        DxfLimits.CapHeightRatio.Should().Be(DxfExport.CapHeightRatio);
    }

    [Fact]
    public void Export_with_dashed_lines_and_a_system_layer_imports_with_reserved_prefix_respected()
    {
        var doc = ProjectDocument.CreateNew("RT");
        var folio = doc.Folios.First();
        var d = new FolioDrawing(folio.Id, 420, 297, new DrawItem[]
        {
            new DrawLine("VC_FRAME", Black, 0.25, DashStyle.Dash, new Point2(10, 10), new Point2(50, 10)),
            new DrawLine("gen.sld", Black, 0.25, DashStyle.DashDot, new Point2(10, 20), new Point2(50, 20)),
            new DrawLine("Autre", Black, 0.25, DashStyle.Dot, new Point2(10, 30), new Point2(50, 30)),
        }.ToValueList());
        var path = Path.Combine(_dir, "d.dxf");
        DxfExport.WriteFile(d, path, new DxfOptions());
        var svc = new DxfImportService(doc, new DxfFileSource());
        var preview = svc.Preview(path, new DxfImportOptions(folio.Id, DxfPlacement.Scale, 1, new Point2(0, 297)));
        svc.Apply(preview);
        var shapes = doc.EntitiesOf(folio.Id).OfType<GraphicShape>().OrderBy(s => s.ZOrder).ToList();
        shapes.Select(s => s.Stroke.Dash).Should().Equal(DashStyle.Dash, DashStyle.DashDot, DashStyle.Dot);
        shapes.Should().OnlyContain(s => !s.Layer.StartsWith("VC_", StringComparison.OrdinalIgnoreCase) || s.Layer.StartsWith("DXF-", StringComparison.Ordinal));
        shapes[0].Layer.Should().Be("DXF-VC_FRAME");
        doc.All<LayerDefinition>().Should().OnlyContain(l => !l.Name.StartsWith("VC_", StringComparison.OrdinalIgnoreCase) && !l.Name.StartsWith("gen.", StringComparison.Ordinal));
    }
}
