using FluentAssertions;
using SkiaSharp;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Layout;
using LammeCAD.Application.Power;
using LammeCAD.Application.Potentials;
using LammeCAD.Application.Scene;
using LammeCAD.Application.Terminals;
using LammeCAD.Domain;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.CrossRef;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.SingleLine;
using LammeCAD.Domain.Symbols;
using LammeCAD.TestSupport;
using Xunit;
using ProtectionKind = LammeCAD.Domain.Entities.ProtectionKind;

namespace LammeCAD.Rendering.Tests;

/// <summary>
/// Équivalence papier / écran (ADR-0012 § 11) : le PNG de <see cref="DrawingPainter"/> (projection papier) et celui de <see cref="SceneRenderer"/>
/// (profil papier : thème clair, sans grille ni aide) à 4 px/mm ne diffèrent, sur au plus 0,5 % des pixels, que d'au plus 32 par canal.
/// </summary>
public class DrawingEquivalenceTests
{
    private const double Px = 4;
    private const double MaxDifferingShare = 0.005;
    private const int Tolerance = 32;

    private static readonly Theme PaperTheme = Theme.Light with { Background = SKColors.White };

    private static (double Share, int Diff) Compare(byte[] a, byte[] b)
    {
        using var x = SKBitmap.Decode(a);
        using var y = SKBitmap.Decode(b);
        x.Width.Should().Be(y.Width);
        x.Height.Should().Be(y.Height);
        int diff = 0;
        for (int j = 0; j < x.Height; j++)
            for (int i = 0; i < x.Width; i++)
            {
                SKColor p = x.GetPixel(i, j), q = y.GetPixel(i, j);
                if (Math.Abs(p.Red - q.Red) > Tolerance || Math.Abs(p.Green - q.Green) > Tolerance || Math.Abs(p.Blue - q.Blue) > Tolerance) diff++;
            }
        return ((double)diff / (x.Width * x.Height), diff);
    }

    private static void Check(string name, ProjectDocument doc, EntityId folioId, ISymbolCatalog catalog, LayoutService? layout = null)
    {
        var entities = doc.Entities.ToList();
        var folio = doc.Get<Folio>(folioId)!;
        var pots = new PotentialEngine(catalog).Compute(entities.OfType<FolioEntity>());
        var xr = CrossReferenceEngine.Build(entities, catalog, pots);
        var drawing = FolioDrawingBuilder.Build(folio, entities, catalog,
            new DrawingInputs(pots, xr, layout?.Context, doc.Folios.Count(), TitleBlocks.Resolve(doc.Info)));
        var paper = DrawingPainter.RenderPng(drawing, Px);

        using var index = new SceneIndex(doc, catalog) { Layout = layout };
        var cam = new Camera();
        cam.SetView(new Point2(0, 0), Px);
        var screen = new SceneRenderer(doc, index).RenderPng(folioId, (int)Math.Ceiling(folio.Width * Px), (int)Math.Ceiling(folio.Height * Px), cam,
            new RenderOptions { Theme = PaperTheme, ShowGrid = false, ShowUnconnectedPins = false, Potentials = pots, CrossRefs = xr, Layout = layout });

        var dir = Path.Combine(RealSymbols.Root(), "artifacts", "render-tests");
        Directory.CreateDirectory(dir);
        File.WriteAllBytes(Path.Combine(dir, $"equiv-{name}-paper.png"), paper);
        File.WriteAllBytes(Path.Combine(dir, $"equiv-{name}-screen.png"), screen);
        var (share, diff) = Compare(paper, screen);
        share.Should().BeLessThanOrEqualTo(MaxDifferingShare, $"{name} : {diff} pixels différents");
    }

    [Fact]
    public void Schematic_with_tags_wire_numbers_cross_references_and_junctions()
    {
        var doc = ProjectDocument.CreateNew("Équivalence");
        var catalog = RealSymbols.Catalog();
        var f1 = doc.Folios.First().Id;
        var f2 = EntityId.New();
        var comp = new Component { Id = EntityId.New(), Tag = "KM1" };
        SymbolInstance Sym(string key, EntityId f, double x, double y, int rot = 0, bool mirror = false, EntityId? c = null) => new()
        {
            Id = EntityId.New(), FolioId = f, SymbolKey = key, Position = new Point2(x, y), Rotation = (Rotation90)rot, Mirror = mirror, ComponentId = c,
        };
        using (var tx = doc.Begin("scène"))
        {
            tx.Add(new Folio { Id = f2, Name = "Folio 2", Number = 2 });
            tx.Add(comp);
            tx.Add(Sym(RealSymbols.Coil, f1, 100, 100, c: comp.Id));
            tx.Add(Sym(RealSymbols.ContactNo, f1, 200, 100, c: comp.Id));
            tx.Add(Sym(RealSymbols.ContactNo, f2, 100, 100, c: comp.Id));
            tx.Add(Sym(RealSymbols.ContactNc, f1, 260, 100, rot: 270, mirror: true));
            tx.Add(Sym(RealSymbols.Power3P, f1, 320, 100, rot: 90));
            tx.Add(new Wire { Id = EntityId.New(), FolioId = f1, Points = ValueList.Of(new Point2(100, 90), new Point2(100, 60), new Point2(200, 60)), Number = "27" });
            tx.Add(new Wire { Id = EntityId.New(), FolioId = f1, Points = ValueList.Of(new Point2(100, 110), new Point2(100, 140)), Number = "28" });
            tx.Add(new Wire { Id = EntityId.New(), FolioId = f1, Points = ValueList.Of(new Point2(100, 125), new Point2(160, 125)) });
            tx.Add(new GraphicShape { Id = EntityId.New(), FolioId = f1, Kind = ShapeKind.Rect, Points = ValueList.Of(new Point2(30, 30), new Point2(60, 50)), Filled = true, Stroke = new Stroke(0.5, 0xFFFF0000, DashStyle.Dash) });
            tx.Add(new GraphicShape { Id = EntityId.New(), FolioId = f1, Kind = ShapeKind.Arc, Points = ValueList.Of(new Point2(300, 200)), Radius = 15, StartAngle = 0, SweepAngle = -90 });
            tx.Add(new TextItem { Id = EntityId.New(), FolioId = f1, Position = new Point2(40, 200), Text = "Texte de test", Height = 4 });
            tx.Add(new TextItem { Id = EntityId.New(), FolioId = f1, Position = new Point2(60, 230), Text = "Pivoté", Height = 3.5, Angle = 90 });
            tx.Commit();
        }
        Check("schema", doc, f1, catalog);
    }

    [Fact]
    public void Generated_terminal_strip_folio()
    {
        var doc = ProjectDocument.CreateNew("Bornier");
        var catalog = ElectricalScene.Catalog();
        var pots = new PotentialService(doc, catalog);
        var terminals = new TerminalService(doc, catalog, pots);
        var cab = ElectricalScene.DrawCabling(doc, doc.Folios.First().Id, 3);
        var x1 = terminals.CreateStrip("X1");
        var ts = terminals.AddTerminals(x1.Id, 3);
        terminals.LinkSymbols(ts.Select(t => t.Id).ToList(), cab.Top.Select(s => s.Id).ToList());
        terminals.GenerateFolios(x1.Id).Should().BeGreaterThan(0);
        Check("bornier", doc, doc.Folios.Single(f => f.Kind == FolioKind.Terminal).Id, catalog);
    }

    [Fact]
    public void Generated_single_line_diagram()
    {
        var catalog = new InMemorySymbolCatalog();
        foreach (var f in Directory.GetFiles(Path.Combine(RealSymbols.Root(), "assets", "symbols", "iec"), "sld_*.json").Order(StringComparer.Ordinal))
            foreach (var s in SymbolJson.ParseLibrary(File.ReadAllText(f)).Symbols) catalog.Add(s);
        var doc = ProjectDocument.CreateNew("SLD");
        var svc = new PowerService(doc);
        var td = svc.CreateBoard(new Board { Id = EntityId.New(), Tag = "TD1", Source = "TGBT", Ks = 0.8 });
        Circuit C(string tag, double kw, int n, ProtectionKind kind, LoadKind load) => new()
        {
            Id = EntityId.New(), BoardId = td.Id, Tag = tag, Designation = "Départ " + tag, PhaseCount = n,
            Load = new CircuitLoad { Kind = load, Power = kw }, Protection = new CircuitProtection { Kind = kind, Rating = 16, Curve = "C", BreakingCapacity = 6 },
            Cable = new CircuitCable { Reference = "U1000 R2V", CrossSection = 2.5, Length = 20, InstallationMethod = "B1" },
        };
        svc.CreateCircuit(C("M1", 5.5, 3, ProtectionKind.MotorCircuitBreaker, LoadKind.Motor));
        svc.CreateCircuit(C("EC", 1.5, 1, ProtectionKind.CircuitBreaker, LoadKind.Lighting));
        svc.GenerateSingleLine(td.Id, new SingleLineOptions(), new CircuitCalcService(doc).Results()).Success.Should().BeTrue();
        Check("unifilaire", doc, doc.Folios.Single(f => f.Kind == FolioKind.SingleLine).Id, catalog);
    }

    [Fact]
    public void Layout_view_of_an_enclosure_plate()
    {
        var doc = new ProjectDocument();
        var (es, enc, _, folio) = LayoutKit.G2();
        es.Add(LayoutKit.View(500, enc, folio.Id, LayoutFace.MountingPlate, 5, 20, 20));
        doc.Load(es);
        var catalog = new InMemorySymbolCatalog();
        var layout = new LayoutService(doc, catalog, () => new InMemoryArticleCatalog());
        Check("implantation", doc, folio.Id, catalog, layout);
    }

    [Fact]
    public void Generated_layout_with_side_ducts_and_equipment_dimensions()
    {
        var doc = new ProjectDocument();
        var folio = new Folio { Id = LayoutKit.Id(900), Number = 1, Name = "Implantation", Kind = FolioKind.Layout };
        doc.Load(new Entity[] { new ProjectInfo { Id = LayoutKit.Id(901) }, folio }
            .Concat(Enumerable.Range(1, 14).Select(i => (Entity)LayoutKit.Comp(i, "K" + i, i % 3 == 0 ? LayoutKit.TermBlock : LayoutKit.Contactor))).ToList());
        var catalog = LayoutKit.SymbolCatalog();
        var articles = LayoutKit.ArticleCatalog();
        var layout = new LayoutService(doc, catalog, () => articles);
        var cmd = new LammeCAD.Application.Layout.LayoutCommands(doc, layout);
        var (enc, front, plate) = cmd.PlaceEnclosure(LayoutKit.Cabinet(), folio.Id);
        cmd.Generate(enc.Id, cmd.PlanGeneration(enc.Id), (_, _) => plate.ScaleDenominator).Should().BeGreaterThan(0);
        layout.Report.Issues.Should().BeEmpty();
        // les cotes hors-tout de la face restent dans le cadre intérieur du folio
        var inner = FolioFrame.Of(folio).Inner;
        (front.Origin.Y - (8.0 + 2.5 + 1)).Should().BeGreaterThan(inner.Y, "cote de largeur et sa valeur sous le bord du cadre");
        (front.Origin.X - (8.0 + 2.5 + 1)).Should().BeGreaterThan(inner.X, "cote de hauteur et sa valeur à droite du bord du cadre");
        Check("implantation-generee", doc, folio.Id, catalog, layout);
    }

    [Fact]
    public void Paper_png_is_deterministic_and_monochrome_has_no_color()
    {
        var doc = ProjectDocument.CreateNew("Mono");
        var catalog = new InMemorySymbolCatalog();
        var f = doc.Folios.First();
        var d = FolioDrawingBuilder.Build(f, doc.Entities.ToList(), catalog, new DrawingInputs(null, null, null, 1, TitleBlocks.Standard));
        DrawingPainter.RenderPng(d, 2).Should().Equal(DrawingPainter.RenderPng(d, 2));
        using var bmp = SKBitmap.Decode(DrawingPainter.RenderPng(d with { Items = d.Items.Concat(new DrawItem[] { new DrawLine("x", 0xFFFF0000, 1, DashStyle.Solid, new Point2(10, 10), new Point2(100, 100)) }).ToValueList() }, 2, monochrome: true));
        for (int y = 0; y < bmp.Height; y += 3)
            for (int x = 0; x < bmp.Width; x += 3)
            {
                var c = bmp.GetPixel(x, y);
                (c.Red == c.Green && c.Green == c.Blue).Should().BeTrue("monochrome : niveaux de gris uniquement");
            }
    }
}
