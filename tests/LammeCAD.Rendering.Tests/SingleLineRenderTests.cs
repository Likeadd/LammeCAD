using FluentAssertions;
using SkiaSharp;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Power;
using LammeCAD.Application.Potentials;
using LammeCAD.Application.Scene;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.SingleLine;
using LammeCAD.Domain.Symbols;
using Xunit;
using ProtectionKind = LammeCAD.Domain.Entities.ProtectionKind;

namespace LammeCAD.Rendering.Tests;

/// <summary>Unifilaire généré avec les VRAIS symboles assets/symbols/iec/sld_*.json : rendu raster → PNG (artifacts/render-tests/) et chaînage des broches.</summary>
public class SingleLineRenderTests
{
    private const int W = 840, H = 594;                   // folio A3 à 2 px/mm

    private static string Root()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "LammeCAD.slnx"))) d = d.Parent;
        return d?.FullName ?? throw new DirectoryNotFoundException("racine du dépôt introuvable");
    }

    private static InMemorySymbolCatalog SldCatalog()
    {
        var catalog = new InMemorySymbolCatalog();
        foreach (var f in Directory.GetFiles(Path.Combine(Root(), "assets", "symbols", "iec"), "sld_*.json").Order(StringComparer.Ordinal))
            foreach (var s in SymbolJson.ParseLibrary(File.ReadAllText(f)).Symbols) catalog.Add(s);
        return catalog;
    }

    private static Circuit Circ(EntityId board, string tag, double kw, int n, ProtectionKind kind, LoadKind load, PhaseSet ph = PhaseSet.None) => new()
    {
        Id = EntityId.New(), BoardId = board, Tag = tag, Designation = "Départ " + tag, PhaseCount = n, Phases = ph,
        Load = new CircuitLoad { Kind = load, Power = kw },
        Protection = new CircuitProtection { Kind = kind, Rating = 16, Curve = "C", BreakingCapacity = 6 },
        Cable = new CircuitCable { Reference = "U1000 R2V", CrossSection = 2.5, Length = 20, InstallationMethod = "B1" },
    };

    [Fact]
    public void Generated_single_line_renders_to_a_non_empty_png_and_its_symbols_are_chained_by_real_library_pins()
    {
        var catalog = SldCatalog();
        var doc = ProjectDocument.CreateNew("SLD");
        var svc = new PowerService(doc);
        var td = svc.CreateBoard(new Board { Id = EntityId.New(), Tag = "TD1", Source = "TGBT", Ks = 0.8 });
        var circuits = new[]
        {
            svc.CreateCircuit(Circ(td.Id, "M1", 5.5, 3, ProtectionKind.MotorCircuitBreaker, LoadKind.Motor)),
            svc.CreateCircuit(Circ(td.Id, "PC", 3.7, 1, ProtectionKind.ResidualCurrentBreaker, LoadKind.Socket, PhaseSet.L1)),
            svc.CreateCircuit(Circ(td.Id, "EC", 1.5, 1, ProtectionKind.CircuitBreaker, LoadKind.Lighting, PhaseSet.L2)),
            svc.CreateCircuit(Circ(td.Id, "CH", 6, 3, ProtectionKind.Fuse, LoadKind.Heating)),
            svc.CreateCircuit(Circ(td.Id, "R", 0, 1, ProtectionKind.None, LoadKind.Other)),
        };
        var calc = new CircuitCalcService(doc).Results();
        var outcome = svc.GenerateSingleLine(td.Id, new SingleLineOptions(), calc);
        outcome.Success.Should().BeTrue(outcome.Message);

        var folio = doc.Folios.Single(f => f.Kind == FolioKind.SingleLine);
        var content = doc.EntitiesOf(folio.Id).ToList();
        var syms = content.OfType<SymbolInstance>().ToList();
        syms.Should().NotBeEmpty().And.OnlyContain(s => catalog.Find(s.SymbolKey) != null, "tous les symboles existent dans assets/symbols/iec/sld_*.json");
        content.OfType<Wire>().Should().BeEmpty();

        // broches chaînées : tuiles de barre jointives (1 par colonne), protection → câble → charge
        var pots = new PotentialEngine(catalog).Compute(content);
        var source = syms.Single(s => s.SymbolKey == SingleLineGenerator.Source);
        var bus = pots.OfPin(source.Id, "2");
        bus.Should().NotBeNull();
        var tiles = syms.Where(s => s.SymbolKey == SingleLineGenerator.Bus).ToList();
        tiles.Should().HaveCount(circuits.Length + 1);
        foreach (var tile in tiles) pots.OfPin(tile.Id, "1").Should().Be(bus);
        SymbolInstance Part(Circuit c, string part) => syms.Single(s => s.Attributes[SingleLineGenerator.CircuitAttribute] == c.Id.ToString() && s.Attributes[SingleLineGenerator.PartAttribute] == part);
        foreach (var c in circuits)
        {
            var cable = Part(c, "cable");
            if (c.Protection.Kind == ProtectionKind.None) pots.OfPin(cable.Id, "1").Should().Be(bus);
            else
            {
                var prot = Part(c, "protection");
                pots.OfPin(prot.Id, "1").Should().Be(bus);
                pots.OfPin(prot.Id, "2").Should().Be(pots.OfPin(cable.Id, "1")).And.NotBe(bus);
            }
            pots.OfPin(cable.Id, "2").Should().NotBeNull().And.Be(pots.OfPin(Part(c, "load").Id, "1"));
        }
        pots.Issues.Should().NotContain(i => i.Kind == IssueKind.ShortCircuit || i.Kind == IssueKind.UnknownSymbol);

        // rendu raster
        using var index = new SceneIndex(doc, catalog);
        var renderer = new SceneRenderer(doc, index);
        var cam = new Camera();
        cam.SetView(new Point2(0, 0), 2);
        var png = renderer.RenderPng(folio.Id, W, H, cam, new RenderOptions { ShowGrid = false });
        png.Length.Should().BeGreaterThan(2000);
        var dir = Path.Combine(Root(), "artifacts", "render-tests");
        Directory.CreateDirectory(dir);
        File.WriteAllBytes(Path.Combine(dir, "single-line-td1.png"), png);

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
        Ink(15, 55, 15 + 30 + 40 * (circuits.Length + 1), 75).Should().BeGreaterThan(200, "jeu de barres");
        Ink(15, 150, 200, 215).Should().BeGreaterThan(200, "cartouche de valeurs");
        foreach (var c in circuits)
        {
            double x = SingleLineGenerator.ColumnX(1 + Array.IndexOf(circuits.OrderBy(k => k.Order).ToArray(), c));
            Ink(x - 8, 70, x + 8, 150).Should().BeGreaterThan(40, $"départ {c.Tag} dessiné");
        }
    }
}
