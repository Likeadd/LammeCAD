using FluentAssertions;
using SkiaSharp;
using VoltCAD.Application.Clipboard;
using VoltCAD.Application.Documents;
using VoltCAD.Application.Macros;
using VoltCAD.Application.Scene;
using VoltCAD.Application.Tagging;
using VoltCAD.Domain.CrossRef;
using VoltCAD.Domain.Entities;
using VoltCAD.Domain.Geometry;
using VoltCAD.Domain.Potentials;
using VoltCAD.TestSupport;
using Xunit;

namespace VoltCAD.Rendering.Tests;

/// <summary>
/// Spec 20 § 8 — rendu Skia raster (sans écran) d'un folio A3 portant deux départs moteur posés par la macro de départ, et vignettes générées des six
/// macros de départ. PNG : artifacts/macro-shots/{folio-deux-departs-moteur,vignettes-macros}.png.
/// </summary>
public class MacroRenderTests
{
    private const double Px = 4;

    private static string ShotsDir()
    {
        var dir = Path.Combine(RealSymbols.Root(), "artifacts", "macro-shots");
        Directory.CreateDirectory(dir);
        return dir;
    }

    [Fact]
    public void Folio_with_two_motor_starters_renders_both_power_and_control_circuits()
    {
        var catalog = RealSymbols.FullIec();
        var doc = ProjectDocument.CreateNew("Deux départs moteur");
        var folio = doc.Folios.First();
        var tagging = new TaggingService(doc, catalog);
        var svc = new MacroService(doc, catalog, new ClipboardService(doc, catalog, tagging, new NullClipboard()), tagging);
        var direct = StarterMacros.Find(StarterMacros.DirectStarter)!;
        svc.Insert(direct, folio.Id, new Vector2(40, 60), 0, false, new Dictionary<string, string> { ["DEPART"] = "Pompe P1" }, autoNumberWires: true).Ok.Should().BeTrue();
        svc.Insert(direct, folio.Id, new Vector2(170, 60), 0, false, new Dictionary<string, string> { ["DEPART"] = "Ventilateur V1", ["PUISSANCE"] = "0,75" }, autoNumberWires: true).Ok.Should().BeTrue();

        var pots = new PotentialEngine(catalog).Compute(doc.All<FolioEntity>());
        pots.Issues.Where(i => i.Kind == IssueKind.UnconnectedPin).Should().BeEmpty();
        var xr = CrossReferenceEngine.Build(doc.Entities, catalog, pots);
        using var index = new SceneIndex(doc, catalog);
        var cam = new Camera();
        cam.SetView(new Point2(0, 0), Px);
        var png = new SceneRenderer(doc, index).RenderPng(folio.Id, (int)Math.Ceiling(folio.Width * Px), (int)Math.Ceiling(folio.Height * Px), cam,
            new RenderOptions { Theme = Theme.Light, ShowGrid = false, Potentials = pots, CrossRefs = xr });
        File.WriteAllBytes(Path.Combine(ShotsDir(), "folio-deux-departs-moteur.png"), png);

        using var bmp = SKBitmap.Decode(png);
        bmp.Width.Should().Be((int)Math.Ceiling(folio.Width * Px));
        // chaque départ (puissance x 40-60 / 170-190 mm, commande x 90-105 / 220-235 mm) est encré
        foreach (var x in new[] { 40.0, 90.0, 170.0, 220.0 })
            Ink(bmp, new Rect2(x - 2, 60, 24, 130)).Should().BeGreaterThan(500, $"contenu dessiné vers x = {x} mm");
    }

    [Fact]
    public void Starter_thumbnails_are_generated_without_a_stored_image()
    {
        var catalog = RealSymbols.FullIec();
        const int w = 192, h = 144;
        using var sheet = new SKBitmap(w * 3, h * 2);
        using (var canvas = new SKCanvas(sheet))
        {
            canvas.Clear(SKColors.White);
            for (int i = 0; i < StarterMacros.All.Count; i++)
            {
                var png = FragmentPreview.RenderMacroPng(StarterMacros.All[i], catalog, w, h);
                using var thumb = SKBitmap.Decode(png);
                thumb.Width.Should().Be(w);
                Ink(thumb, new Rect2(0, 0, w / Px, h / Px)).Should().BeGreaterThan(200, StarterMacros.All[i].Header.Name);
                canvas.DrawBitmap(thumb, (i % 3) * w, (i / 3) * h);
            }
        }
        using var data = sheet.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(Path.Combine(ShotsDir(), "vignettes-macros.png"), data.ToArray());
    }

    /// <summary>Pixels nettement plus sombres que le papier dans une zone monde (mm, à <see cref="Px"/> px/mm).</summary>
    private static int Ink(SKBitmap b, Rect2 world)
    {
        int n = 0;
        for (int y = Math.Max(0, (int)(world.Y * Px)); y < Math.Min(b.Height, (int)(world.Bottom * Px)); y++)
            for (int x = Math.Max(0, (int)(world.X * Px)); x < Math.Min(b.Width, (int)(world.Right * Px)); x++)
            {
                var p = b.GetPixel(x, y);
                if (p.Red + p.Green + p.Blue < 3 * 255 - 240) n++;
            }
        return n;
    }

    private sealed class NullClipboard : IClipboardPort
    {
        public bool Write(byte[] fragment, string text) => true;
        public byte[]? Read() => null;
    }
}
