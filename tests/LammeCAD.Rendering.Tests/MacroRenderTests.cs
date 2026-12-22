using FluentAssertions;
using SkiaSharp;
using LammeCAD.Application.Clipboard;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Macros;
using LammeCAD.Application.Scene;
using LammeCAD.Application.Tagging;
using LammeCAD.Domain.CrossRef;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Tagging;
using LammeCAD.TestSupport;
using Xunit;

namespace LammeCAD.Rendering.Tests;

/// <summary>
/// Spec 20 § 8, revue P20 I6 — folio A3 portant deux départs moteur posés par la macro de départ (projet neuf, gabarit « -{L}{N} ») : assertions
/// sémantiques (repères, bornes X1:1…6, libellés de câble générés, aucun numéro de fil sur une jonction) puis rendu Skia raster ; vignettes des six
/// macros de départ. PNG : artifacts/macro-shots/{folio-deux-departs-moteur,vignettes-macros}.png.
/// </summary>
public class MacroRenderTests
{
    private const double Px = 4;
    /// <summary>Distance minimale (mm) exigée entre un numéro de fil et une jonction (revue P20 I5).</summary>
    private const double JunctionClearance = 1.5;

    private static string ShotsDir()
    {
        var dir = Path.Combine(RealSymbols.Root(), "artifacts", "macro-shots");
        Directory.CreateDirectory(dir);
        return dir;
    }

    /// <summary>Jonctions en T : extrémité d'un fil posée à l'intérieur d'un segment d'un autre fil.</summary>
    private static List<Point2> Junctions(IReadOnlyList<Wire> wires)
    {
        var list = new List<Point2>();
        foreach (var w in wires)
            foreach (var p in new[] { w.Points[0], w.Points[^1] })
                foreach (var o in wires.Where(o => o.Id != w.Id))
                    for (int k = 1; k < o.Points.Count; k++)
                    {
                        Point2 a = o.Points[k - 1], b = o.Points[k];
                        bool onX = Math.Abs(a.X - b.X) < 1e-6 && Math.Abs(p.X - a.X) < 1e-6 && p.Y > Math.Min(a.Y, b.Y) + 1e-6 && p.Y < Math.Max(a.Y, b.Y) - 1e-6;
                        bool onY = Math.Abs(a.Y - b.Y) < 1e-6 && Math.Abs(p.Y - a.Y) < 1e-6 && p.X > Math.Min(a.X, b.X) + 1e-6 && p.X < Math.Max(a.X, b.X) - 1e-6;
                        if (onX || onY) list.Add(p);
                    }
        return list;
    }

    [Fact]
    public void Folio_with_two_motor_starters_has_coherent_tags_terminal_numbers_cable_labels_and_clear_wire_numbers()
    {
        var catalog = RealSymbols.FullIec();
        var doc = ProjectDocument.CreateNew("Deux départs moteur");
        using (var tx = doc.Begin("gabarit d'un projet neuf"))
        {
            tx.Update(doc.Info! with { Settings = doc.Info!.Settings.With(TagSettings.TemplateKey, TagSettings.NewProjectTemplate) });
            tx.Commit();
        }
        var folio = doc.Folios.First();
        var tagging = new TaggingService(doc, catalog);
        var svc = new MacroService(doc, catalog, new ClipboardService(doc, catalog, tagging, new NullClipboard()), tagging);
        var direct = StarterMacros.Find(StarterMacros.DirectStarter)!;
        svc.Insert(direct, folio.Id, new Vector2(40, 60), 0, false, new Dictionary<string, string> { ["DEPART"] = "Pompe P1" }, autoNumberWires: true).Ok.Should().BeTrue();
        svc.Insert(direct, folio.Id, new Vector2(170, 60), 0, false, new Dictionary<string, string> { ["DEPART"] = "Ventilateur V1", ["PUISSANCE"] = "0,75", ["SECTION"] = "1,5" },
            autoNumberWires: true).Ok.Should().BeTrue();

        // repères : même convention pour équipements, bornier et câbles ; bobine et contacts d'un contacteur au même repère
        doc.All<Component>().Select(c => c.Tag).Order(StringComparer.Ordinal).Should().Equal("-KM1", "-KM2", "-M1", "-M2", "-Q1", "-Q2", "-S1", "-S2", "-S3", "-S4");
        doc.All<TerminalStrip>().Select(s => s.Tag).Should().Equal("-X1");
        var labels = DrawPlacement.TerminalLabels(doc.Entities.ToList());
        labels.Values.Order(StringComparer.Ordinal).Should().Equal("-X1:1", "-X1:4", ":2", ":3", ":5", ":6");
        doc.All<TextItem>().Select(t => t.Text).Should().Contain(new[] { "-W1 H07RN-F 4G2,5 mm²", "-W2 H07RN-F 4G1,5 mm²" });
        doc.All<Cable>().Single(c => c.Tag == "-W2").CrossSection.Should().Be(1.5);

        var pots = new PotentialEngine(catalog).Compute(doc.All<FolioEntity>());
        pots.Issues.Where(i => i.Kind == IssueKind.UnconnectedPin).Should().BeEmpty();
        var xr = CrossReferenceEngine.Build(doc.Entities, catalog, pots);

        // numéros de fil (placement partagé écran / papier) : jamais à moins de 1,5 mm d'une jonction
        var wires = doc.All<Wire>().Where(w => w.FolioId == folio.Id).ToList();
        var junctions = Junctions(wires);
        junctions.Should().NotBeEmpty("les auto-maintiens forment des jonctions");
        var drawing = FolioDrawingBuilder.Build(folio, doc.Entities.ToList(), catalog, new DrawingInputs(pots, xr, null, 1, TitleBlocks.Resolve(doc.Info)));
        var numbers = drawing.Items.OfType<DrawText>().Where(t => t.Layer == DrawPlacement.LayerWireNumber).ToList();
        numbers.Should().HaveCount(wires.Count(w => !string.IsNullOrEmpty(w.Number)));
        foreach (var n in numbers)
            junctions.Min(j => j.DistanceTo(n.Position)).Should().BeGreaterThanOrEqualTo(JunctionClearance, $"numéro « {n.Text} »");
        drawing.Items.OfType<DrawText>().Select(t => t.Text).Should().Contain(new[] { "-X1:1", ":5", "-KM1", "-Q2" });

        using var index = new SceneIndex(doc, catalog);
        var cam = new Camera();
        cam.SetView(new Point2(0, 0), Px);
        var png = new SceneRenderer(doc, index).RenderPng(folio.Id, (int)Math.Ceiling(folio.Width * Px), (int)Math.Ceiling(folio.Height * Px), cam,
            new RenderOptions { Theme = Theme.Light, ShowGrid = false, Potentials = pots, CrossRefs = xr });
        File.WriteAllBytes(Path.Combine(ShotsDir(), "folio-deux-departs-moteur.png"), png);
        using var bmp = SKBitmap.Decode(png);
        bmp.Width.Should().Be((int)Math.Ceiling(folio.Width * Px));
        foreach (var x in new[] { 40.0, 105.0, 170.0, 235.0 })
            Ink(bmp, new Rect2(x - 2, 60, 24, 130)).Should().BeGreaterThan(500, $"contenu dessiné vers x = {x} mm");
    }

    [Fact]
    public void Starter_thumbnails_are_generated_without_a_stored_image()
    {
        var catalog = RealSymbols.FullIec();
        const int w = 192, h = 144;
        using var sheet = new SKBitmap(w * 3, h * ((StarterMacros.All.Count + 2) / 3));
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
