using FluentAssertions;
using SkiaSharp;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Power;
using LammeCAD.Application.Scene;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Symbols;
using Xunit;
using ProtectionKind = LammeCAD.Domain.Entities.ProtectionKind;

namespace LammeCAD.Rendering.Tests;

/// <summary>Synoptique généré : rendu raster → PNG (artifacts/render-tests/synoptic-page1.png), non vide, bandeau et cadres dans la feuille.</summary>
public class SynopticRenderTests
{
    private const int W = 840, H = 594;                   // folio A3 à 2 px/mm

    private static string Root()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "LammeCAD.slnx"))) d = d.Parent;
        return d?.FullName ?? throw new DirectoryNotFoundException("racine du dépôt introuvable");
    }

    private static Circuit Feeder(EntityId board, string tag, double rating) => new()
    {
        Id = EntityId.New(), BoardId = board, Tag = tag, PhaseCount = 3, Load = new CircuitLoad { Kind = LoadKind.Other },
        Protection = new CircuitProtection { Kind = ProtectionKind.CircuitBreaker, Rating = rating, Curve = "C", BreakingCapacity = 10 },
        Cable = new CircuitCable { Reference = "U1000 R2V", CrossSection = 16, Length = 20, InstallationMethod = "E" },
    };

    [Fact]
    public void Generated_synoptic_renders_to_a_non_empty_png_with_banner_frames_and_links()
    {
        var doc = ProjectDocument.CreateNew("SYN");
        var svc = new PowerService(doc);
        var tgbt = svc.CreateBoard(new Board { Id = EntityId.New(), Tag = "TGBT", Description = "Tableau général", Location = "LT0" });
        var q1 = svc.CreateCircuit(Feeder(tgbt.Id, "Q1", 250));
        var q2 = svc.CreateCircuit(Feeder(tgbt.Id, "Q2", 100));
        var td1 = svc.CreateBoard(new Board { Id = EntityId.New(), Tag = "TD1", SupplyCircuit = q1.Id });
        svc.CreateBoard(new Board { Id = EntityId.New(), Tag = "TD2", SupplyCircuit = q2.Id });
        var q11 = svc.CreateCircuit(Feeder(td1.Id, "Q11", 63));
        svc.CreateBoard(new Board { Id = EntityId.New(), Tag = "TD11", SupplyCircuit = q11.Id });
        var outcome = svc.GenerateSynoptic();
        outcome.Success.Should().BeTrue(outcome.Message);

        var folio = doc.Folios.Single(f => f.Kind == FolioKind.Synoptic);
        using var index = new SceneIndex(doc, new InMemorySymbolCatalog());
        var renderer = new SceneRenderer(doc, index);
        var cam = new Camera();
        cam.SetView(new Point2(0, 0), 2);
        var png = renderer.RenderPng(folio.Id, W, H, cam, new RenderOptions { ShowGrid = false });
        png.Length.Should().BeGreaterThan(2000);
        var dir = Path.Combine(Root(), "artifacts", "render-tests");
        Directory.CreateDirectory(dir);
        File.WriteAllBytes(Path.Combine(dir, "synoptic-page1.png"), png);

        using var bmp = SKBitmap.Decode(png);
        bmp.Width.Should().Be(W);
        bmp.Height.Should().Be(H);
        int Ink(double x0, double y0, double x1, double y1)
        {
            int n = 0;
            for (int x = (int)(x0 * 2); x < (int)(x1 * 2); x++)
                for (int y = (int)(y0 * 2); y < (int)(y1 * 2); y++)
                {
                    var p = bmp.GetPixel(x, y);
                    if (Math.Abs(p.Red - 255) + Math.Abs(p.Green - 255) + Math.Abs(p.Blue - 255) > 120) n++;
                }
            return n;
        }
        Ink(0, 0, 420, 297).Should().BeGreaterThan(2000, "le dessin n'est pas vide");
        Ink(15, 270, 270, 283).Should().BeGreaterThan(150, "bandeau d'avertissement");
        foreach (var (x, y) in new[] { (52.5, 45.0), (15.0, 110.0), (90.0, 110.0), (15.0, 175.0) })
            Ink(x, y, x + 60, y + 30).Should().BeGreaterThan(150, $"cadre en ({x}, {y})");
        Ink(40, 76, 125, 110).Should().BeGreaterThan(60, "liaisons TGBT → TD1 / TD2 étiquetées");
        Ink(300, 40, 403, 252).Should().Be(0, "rien à droite (hors cadre du folio et cartouche) : l'arbre tient dans ses trois colonnes");
    }
}
