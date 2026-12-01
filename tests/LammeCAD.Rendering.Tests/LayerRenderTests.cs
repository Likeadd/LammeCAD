using FluentAssertions;
using SkiaSharp;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Layers;
using LammeCAD.Application.Scene;
using LammeCAD.Domain;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Symbols;
using Xunit;

namespace LammeCAD.Rendering.Tests;

/// <summary>Spec P14 L4-e : calques au rendu (écran raster → PNG et dessin papier) — masqué, couleur, image inchangée sans calque.</summary>
public class LayerRenderTests
{
    private const double Px = 4;
    private static readonly Theme PaperTheme = Theme.Light with { Background = SKColors.White };

    private sealed class Rig : IDisposable
    {
        public ProjectDocument Doc = ProjectDocument.CreateNew("Calques");
        public InMemorySymbolCatalog Catalog = new();
        public SceneIndex Index;
        public EntityId Folio;
        public GraphicShape Black, Blue;
        public TextItem Text;

        public Rig()
        {
            Folio = Doc.Folios.First().Id;
            Index = new SceneIndex(Doc, Catalog);
            Black = Add(Line(30, 100, 130, 100, 0xFF000000, "Dessin"));
            Blue = Add(Line(30, 150, 130, 150, 0xFF0000FF, "Dessin"));
            Text = Add(new TextItem { Id = EntityId.New(), FolioId = Folio, Layer = "Annotations", Position = new Point2(200, 100), Text = "WWW", Height = 12 });
        }

        private GraphicShape Line(double x0, double y0, double x1, double y1, uint color, string layer) => new()
        {
            Id = EntityId.New(), FolioId = Folio, Layer = layer, Kind = ShapeKind.Line, Points = ValueList.Of(new Point2(x0, y0), new Point2(x1, y1)), Stroke = new Stroke(1.5, color),
        };

        private T Add<T>(T e) where T : Entity { using var tx = Doc.Begin("a"); tx.Add(e); tx.Commit(); return e; }

        public byte[] Screen()
        {
            var folio = Doc.Get<Folio>(Folio)!;
            var cam = new Camera();
            cam.SetView(new Point2(0, 0), Px);
            return new SceneRenderer(Doc, Index).RenderPng(Folio, (int)Math.Ceiling(folio.Width * Px), (int)Math.Ceiling(folio.Height * Px), cam,
                new RenderOptions { Theme = PaperTheme, ShowGrid = false, ShowUnconnectedPins = false });
        }

        public FolioDrawing Paper() =>
            FolioDrawingBuilder.Build(Doc.Get<Folio>(Folio)!, Doc.Entities.ToList(), Catalog, new DrawingInputs(null, null, null, 1, TitleBlocks.Resolve(Doc.Info)));

        public void Update(string layer, bool? visible = null, uint? color = null)
        {
            var svc = new LayerService(Doc);
            svc.Apply(svc.PlanUpdate(layer, visible, null, color, false), "Calque");
        }

        public void Dispose() => Index.Dispose();
    }

    private static SKColor Pixel(byte[] png, double xMm, double yMm)
    {
        using var b = SKBitmap.Decode(png);
        return b.GetPixel((int)(xMm * Px), (int)(yMm * Px));
    }

    private static bool InkIn(byte[] png, Rect2 mm)
    {
        using var b = SKBitmap.Decode(png);
        for (int x = (int)(mm.X * Px); x < (int)(mm.Right * Px); x++)
            for (int y = (int)(mm.Y * Px); y < (int)(mm.Bottom * Px); y++)
                if (b.GetPixel(x, y).Red < 200 || b.GetPixel(x, y).Green < 200) return true;
        return false;
    }

    [Fact]
    public void E1_hidden_layer_is_absent_from_screen_and_paper_and_undo_restores_bytes()
    {
        using var r = new Rig();
        var area = new Rect2(195, 85, 70, 30);
        var initial = r.Screen();
        InkIn(initial, area).Should().BeTrue();
        r.Paper().Items.OfType<DrawText>().Should().Contain(t => t.Text == "WWW");

        r.Update("Annotations", visible: false);
        var hidden = r.Screen();
        InkIn(hidden, area).Should().BeFalse();
        InkIn(hidden, new Rect2(30, 98, 100, 4)).Should().BeTrue("les autres calques restent dessinés");
        r.Paper().Items.OfType<DrawText>().Should().NotContain(t => t.Text == "WWW");
        r.Paper().Items.Should().Contain(i => i.Layer == "VC_FRAME", "cadre et cartouche ne sont jamais masqués");

        r.Doc.Undo();
        r.Screen().Should().Equal(initial);
    }

    [Fact]
    public void E2_locked_layer_is_still_drawn()
    {
        using var r = new Rig();
        var initial = r.Screen();
        var svc = new LayerService(r.Doc);
        svc.Apply(svc.PlanUpdate("Annotations", null, true, null, false), "Calque");
        r.Screen().Should().Equal(initial);
        r.Paper().Items.OfType<DrawText>().Should().Contain(t => t.Text == "WWW");
    }

    [Fact]
    public void E7_layer_color_replaces_default_black_only_and_does_not_rewrite_entities()
    {
        using var r = new Rig();
        var before = r.Doc.Entities.ToDictionary(e => e.Id);
        r.Update("Dessin", color: 0xFFFF0000);
        var png = r.Screen();
        var black = Pixel(png, 80, 100);
        (black.Red > 200 && black.Green < 80 && black.Blue < 80).Should().BeTrue($"forme noire dessinée en rouge ({black})");
        var blue = Pixel(png, 80, 150);
        (blue.Blue > 200 && blue.Red < 80).Should().BeTrue($"forme bleue inchangée ({blue})");
        var items = r.Paper().Items.OfType<DrawLine>().ToList();
        items.Should().Contain(l => l.Color == 0xFFFF0000);
        items.Should().Contain(l => l.Color == 0xFF0000FF);
        r.Doc.Entities.Where(e => e is not LayerDefinition && e is not ProjectInfo).Should().OnlyContain(e => before[e.Id].Equals(e));
    }

    [Fact]
    public void E9_a_project_without_effective_layers_is_drawn_identically()
    {
        using var r = new Rig();
        var screen = r.Screen();
        var paper = r.Paper();
        var svc = new LayerService(r.Doc);
        svc.Apply(svc.PlanDefine("Vide", true, false, null, ""), "Calque");   // visible, déverrouillé, sans couleur : aucun effet
        r.Screen().Should().Equal(screen);
        r.Paper().Should().Be(paper);
    }
}
