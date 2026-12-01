using FluentAssertions;
using SkiaSharp;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Scene;
using LammeCAD.Application.SymbolEditing;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Symbols;
using LammeCAD.TestSupport;
using Xunit;

namespace LammeCAD.Rendering.Tests;

/// <summary>
/// Spec 21 § 7 : symbole créé avec le modèle d'édition (comme à la souris : rectangle, traits, arc, broches posées sur la grille de 5 mm),
/// rendu de l'éditeur (grille, origine, broches, sélection) et du symbole posé sur un folio avec un fil. PNG : artifacts/symbol-editor-shots/.
/// </summary>
public class SymbolEditorRenderTests
{
    private static string ShotsDir()
    {
        var dir = Path.Combine(RealSymbols.Root(), "artifacts", "symbol-editor-shots");
        Directory.CreateDirectory(dir);
        return dir;
    }

    /// <summary>Relais temporisé dessiné de zéro : bobine rectangulaire, case de temporisation, deux broches A1/A2.</summary>
    internal static SymbolEditorModel Drawn()
    {
        var m = new SymbolEditorModel(UserSymbolFactory.New(_ => false, "Relais temporisé maison"));
        m.SetMetadata(s => s with { Key = "user.relay.timer", Role = SymbolRole.Coil, FunctionLetter = "K", Category = "Relais", Attributes = s.Attributes.With("name.en", "Home-made timer relay") });
        m.AddPrimitive(new SymbolPrimitive { Kind = PrimitiveKind.Rect, Points = ValueList.Of(new Point2(-6, -4), new Point2(6, 4)) });
        m.AddPrimitive(new SymbolPrimitive { Kind = PrimitiveKind.Rect, Points = ValueList.Of(new Point2(6, -4), new Point2(10, 4)) });
        m.AddPrimitive(new SymbolPrimitive { Kind = PrimitiveKind.Line, Points = ValueList.Of(new Point2(6, -4), new Point2(10, 4)) });
        m.AddPrimitive(new SymbolPrimitive { Kind = PrimitiveKind.Line, Points = ValueList.Of(new Point2(0, -10), new Point2(0, -4)) });
        m.AddPrimitive(new SymbolPrimitive { Kind = PrimitiveKind.Line, Points = ValueList.Of(new Point2(0, 4), new Point2(0, 10)) });
        m.AddPrimitive(new SymbolPrimitive { Kind = PrimitiveKind.Arc, Points = ValueList.Of(new Point2(0, 0)), Radius = 2.5, Start = 180, Sweep = 180 });
        m.AddPin(new ConnectionPoint { Id = "A1", Label = "A1", Position = new Point2(0.4, -9.7), Type = PinType.Control });
        m.AddPin(new ConnectionPoint { Id = "A2", Label = "A2", Position = new Point2(-0.3, 10.2), Type = PinType.Control });
        return m;
    }

    private static int Ink(SKBitmap b, SKColor paper)
    {
        int n = 0;
        for (int y = 0; y < b.Height; y += 2)
            for (int x = 0; x < b.Width; x += 2)
            {
                var p = b.GetPixel(x, y);
                if (Math.Abs(p.Red - paper.Red) + Math.Abs(p.Green - paper.Green) + Math.Abs(p.Blue - paper.Blue) > 120) n++;
            }
        return n;
    }

    [Fact]
    public void Editor_view_and_folio_render_the_symbol_created_in_the_editor()
    {
        var m = Drawn();
        var def = m.Symbol;
        SymbolEditorRules.Check(def).Should().BeEmpty();
        def.ConnectionPoints.Select(c => c.Position).Should().Equal(new Point2(0, -10), new Point2(0, 10));
        m.Select(new[] { SymbolItemRef.Primitive(1), SymbolItemRef.Pin(0) });

        using var editor = new SymbolEditorRenderer();
        var cam = SymbolEditorRenderer.FitCamera(def, 800, 600);
        var png = editor.RenderPng(800, 600, cam, new SymbolEditorScene(def) { Selection = m.Selection, Cursor = new Point2(5, 5) }, Theme.Light);
        File.WriteAllBytes(Path.Combine(ShotsDir(), "editeur-relais-temporise.png"), png);
        using (var bmp = SKBitmap.Decode(png))
        {
            Ink(bmp, Theme.Light.Paper).Should().BeGreaterThan(500, "symbole, broches et origine tracés");
            var (ox, oy) = cam.WorldToView(new Point2(0, 0));
            bmp.GetPixel((int)Math.Round(ox), (int)Math.Round(oy)).Should().NotBe(Theme.Light.Paper, "origine visible");
        }
        File.WriteAllBytes(Path.Combine(ShotsDir(), "editeur-relais-temporise-sombre.png"),
            editor.RenderPng(800, 600, cam, new SymbolEditorScene(def), Theme.Dark));

        // posé sur un folio, avec un fil sur A1 : même tracé que les symboles livrés
        var doc = new ProjectDocument();
        var folio = new Folio { Id = EntityId.New(), Name = "1" };
        var sym = new SymbolInstance { Id = EntityId.New(), FolioId = folio.Id, SymbolKey = def.Key, Position = new Point2(60, 50), Tag = "-K7" };
        var wire = new Wire { Id = EntityId.New(), FolioId = folio.Id, Points = ValueList.Of(new Point2(60, 20), new Point2(60, 40)) };
        using (var tx = doc.Begin("folio"))
        {
            tx.Add(folio); tx.Add(sym); tx.Add(wire);
            tx.Commit();
        }
        var catalog = new InMemorySymbolCatalog(new[] { def });
        using var index = new SceneIndex(doc, catalog);
        var folioCam = new Camera();
        folioCam.SetView(new Point2(20, 10), 8);
        var folioPng = new SceneRenderer(doc, index).RenderPng(folio.Id, 640, 640, folioCam, new RenderOptions { Theme = Theme.Light, ShowGrid = false });
        File.WriteAllBytes(Path.Combine(ShotsDir(), "folio-relais-temporise.png"), folioPng);
        using var fb = SKBitmap.Decode(folioPng);
        Ink(fb, Theme.Light.Paper).Should().BeGreaterThan(300);
        SymbolReplace.ConnectedPins(sym, def, new[] { wire }, null).Should().Equal("A1");
    }
}
