using FluentAssertions;
using SkiaSharp;
using LammeCAD.Application;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Layout;
using LammeCAD.Application.Scene;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Layout;
using Xunit;
using static LammeCAD.TestSupport.LayoutKit;

namespace LammeCAD.Rendering.Tests;

/// <summary>
/// T10 : rendu des vues d'implantation par Skia raster (G5). Vue du fond du projet G2 à l'échelle 1:5, 2 px/mm papier : comparée à une image de
/// référence versionnée (<c>references/layout-g2-plate-1-5.png</c>, ≤ 1 % des pixels d'encre de la référence, dont un canal diffère de plus de 32). Pour régénérer la
/// référence après un changement de rendu voulu : variable d'environnement <c>LAMMECAD_UPDATE_REFERENCES=1</c>.
/// </summary>
public class LayoutRenderTests
{
    private const int W = 840, H = 594;
    private const double Px = 2;
    /// <summary>Part maximale de pixels d'encre de la référence qui peuvent différer (1 %).</summary>
    private const double MaxInkDifference = 0.01;

    private sealed class Rig
    {
        public ProjectDocument Doc { get; } = new();
        public LayoutService Service { get; }
        public SceneIndex Index { get; }
        public SceneRenderer Renderer { get; }
        public LayoutView View { get; }
        public Folio Folio { get; }
        /// <summary>Catalogue d'articles courant du service (remplaçable : un changement de contenu se signale par InvalidateCatalog).</summary>
        public IArticleCatalog Articles { get; set; } = ArticleCatalog();

        public Rig(Func<List<Entity>, List<Entity>>? tweak = null)
        {
            Service = new LayoutService(Doc, SymbolCatalog(), () => Articles);
            var (es, enc, _, folio) = G2();
            View = LammeCAD.TestSupport.LayoutKit.View(500, enc, folio.Id, LayoutFace.MountingPlate, 5, 20, 20);
            es.Add(View);
            Folio = folio;
            Doc.Load(tweak == null ? es : tweak(es));
            Index = new SceneIndex(Doc, SymbolCatalog()) { Layout = Service };
            Renderer = new SceneRenderer(Doc, Index);
        }

        public byte[] Png(RenderOptions? o = null, Selection? sel = null)
        {
            var cam = new Camera();
            cam.SetView(new Point2(0, 0), Px);
            return Renderer.RenderPng(Folio.Id, W, H, cam, o ?? new RenderOptions { Layout = Service, ShowGrid = false }, sel);
        }

        /// <summary>Pixel écran d'un point papier.</summary>
        public static (int X, int Y) Pixel(Point2 paper) => ((int)Math.Round(paper.X * Px), (int)Math.Round(paper.Y * Px));
    }

    private static int Count(byte[] png, Rect2 paper, Func<SKColor, bool> match)
    {
        using var bmp = SKBitmap.Decode(png);
        int n = 0;
        var (x0, y0) = Rig.Pixel(new Point2(paper.X, paper.Y));
        var (x1, y1) = Rig.Pixel(new Point2(paper.Right, paper.Bottom));
        for (int y = Math.Max(0, y0); y <= Math.Min(H - 1, y1); y++)
            for (int x = Math.Max(0, x0); x <= Math.Min(W - 1, x1); x++)
                if (match(bmp.GetPixel(x, y))) n++;
        return n;
    }

    private static bool IsDark(SKColor c) => c.Red < 90 && c.Green < 90 && c.Blue < 90;
    private static bool IsPin(SKColor c) => c.Red > 190 && c.Green < 110 && c.Blue < 110;

    private static string RepoRoot()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "LammeCAD.slnx"))) d = d.Parent;
        return d?.FullName ?? throw new DirectoryNotFoundException("racine du dépôt introuvable");
    }

    private static string ReferencePath() => Path.Combine(RepoRoot(), "tests", "LammeCAD.Rendering.Tests", "references", "layout-g2-plate-1-5.png");

    private static void Save(string name, byte[] png)
    {
        var dir = Path.Combine(RepoRoot(), "artifacts", "render-tests");
        Directory.CreateDirectory(dir);
        File.WriteAllBytes(Path.Combine(dir, name + ".png"), png);
    }

    [Fact]
    public void G5_plate_view_matches_the_versioned_reference_image()
    {
        var png = new Rig().Png();
        Save("layout-g2-plate-1-5", png);
        if (Environment.GetEnvironmentVariable("LAMMECAD_UPDATE_REFERENCES") == "1")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ReferencePath())!);
            File.WriteAllBytes(ReferencePath(), png);
        }
        File.Exists(ReferencePath()).Should().BeTrue("image de référence versionnée");

        using var actual = SKBitmap.Decode(png);
        using var reference = SKBitmap.Decode(File.ReadAllBytes(ReferencePath()));
        (actual.Width, actual.Height).Should().Be((reference.Width, reference.Height));
        // Tolérance exprimée en fraction de l'ENCRE de la référence (pas de l'image entière : 0,5 % de 840 × 594 px valait 65 % de l'encre).
        long ink = 0, different = 0;
        var background = reference.GetPixel(0, 0);
        for (int y = 0; y < actual.Height; y++)
            for (int x = 0; x < actual.Width; x++)
            {
                SKColor a = actual.GetPixel(x, y), b = reference.GetPixel(x, y);
                if (Math.Abs(b.Red - background.Red) > 32 || Math.Abs(b.Green - background.Green) > 32 || Math.Abs(b.Blue - background.Blue) > 32) ink++;
                if (Math.Abs(a.Red - b.Red) > 32 || Math.Abs(a.Green - b.Green) > 32 || Math.Abs(a.Blue - b.Blue) > 32 || Math.Abs(a.Alpha - b.Alpha) > 32) different++;
            }
        ink.Should().BeGreaterThan(3000, "la référence contient bien le dessin");
        (different / (double)ink).Should().BeLessThanOrEqualTo(MaxInkDifference, $"{different} pixels diffèrent de plus de 32 sur {ink} pixels d'encre");
    }

    /// <summary>Contrôle géométrique de la hachure du rail : de l'encre dans le rail entre le bord de la plaque et Q6 (aucun appareil à cet endroit).</summary>
    [Fact]
    public void G5_rail_hatching_is_drawn_between_the_plate_edge_and_the_first_device()
    {
        var rig = new Rig();
        var png = rig.Png();
        var rail = new Rect2(20 + (30 / 5.0), 20 + (100 / 5.0) + 0.4, (65 / 5.0), (35 / 5.0) - 0.8);   // rail (25 ; 100) 500 × 35 : x de 30 à 95 mm de face, avant Q6 (100)
        Count(png, rail, c => c.Green < 200).Should().BeGreaterThan(40, "hachure du rail");
        var emptyPlate = new Rect2(20 + (300 / 5.0), 20 + (500 / 5.0), 10, 10);                         // zone vide de la plaque
        Count(png, emptyPlate, c => c.Green < 200).Should().Be(0);
    }

    [Fact]
    public void Face_outline_is_drawn_at_the_coordinates_given_by_ToPaper()
    {
        var rig = new Rig();
        var png = rig.Png();
        using var bmp = SKBitmap.Decode(png);
        bool InkNear(Point2 paper)
        {
            var (px, py) = Rig.Pixel(paper);
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                    if (bmp.GetPixel(px + dx, py + dy).Green < 200) return true;
            return false;
        }
        var tl = LayoutProjector.ToPaper(rig.View, new Point2(0, 0));
        var br = LayoutProjector.ToPaper(rig.View, new Point2(550, 750));
        tl.Should().Be(new Point2(20, 20));
        br.Should().Be(new Point2(130, 170));
        InkNear(new Point2(tl.X, 90)).Should().BeTrue("bord gauche");
        InkNear(new Point2(br.X, 90)).Should().BeTrue("bord droit");
        InkNear(new Point2(70, tl.Y)).Should().BeTrue("bord haut");
        InkNear(new Point2(70, br.Y)).Should().BeTrue("bord bas");
        InkNear(new Point2(70, 90)).Should().BeFalse("l'intérieur de la face est vide à cet endroit");
    }

    [Fact]
    public void Tags_are_ink_inside_the_item_and_faulty_items_use_the_theme_pin_color()
    {
        var rig = new Rig();
        var png = rig.Png();
        // Q7 (140 ; 105) 40 × 60, sans anomalie : repère « Q7 » en encre ; Q1 (512 ; 300) 50 × 50, hors de la plaque : repère en couleur Pin
        Rect2 Inside(double x, double y, double w, double h) => new(20 + (x / 5) + 0.6, 20 + (y / 5) + 0.6, (w / 5) - 1.2, (h / 5) - 1.2);
        var q7 = Inside(140, 105, 40, 60);
        var q1 = Inside(512, 300, 50, 50);
        Count(png, q7, IsDark).Should().BeGreaterThan(5, "repère K en encre dans l'emprise");
        Count(png, q7, IsPin).Should().Be(0);
        Count(png, q1, IsPin).Should().BeGreaterThan(5, "repère en couleur Pin");
        Count(png, q1, IsDark).Should().Be(0);
    }

    [Fact]
    public void Dark_theme_maps_the_issue_color_to_its_pin_color()
    {
        var rig = new Rig();
        var png = rig.Png(new RenderOptions { Layout = rig.Service, ShowGrid = false, Theme = Theme.Dark });
        var q1 = new Rect2(20 + (512 / 5.0) + 0.6, 20 + 60 + 0.6, 8.8, 8.8);
        Count(png, q1, c => c.Red > 100 && c.Red > c.Green * 2).Should().BeGreaterThan(5);
        Count(png, q1, c => c.Red == 0xE6 && c.Green == 0x1E && c.Blue == 0x1E).Should().Be(0, "la couleur-témoin n'est jamais dessinée telle quelle");
    }

    [Fact]
    public void Without_the_layout_service_nothing_is_drawn_and_a_selection_highlights_an_item()
    {
        var rig = new Rig();
        var bare = rig.Png(new RenderOptions { ShowGrid = false });
        var q1 = new Rect2(20 + (512 / 5.0), 80, 10, 10);
        Count(bare, q1, c => IsDark(c) || IsPin(c)).Should().Be(0, "sans service d'implantation, la vue n'est pas projetée");

        var selection = new Selection();
        selection.Set(new[] { Id(11) });
        var sel = rig.Png(null, selection);
        var plain = rig.Png();
        Count(sel, new Rect2(q1.X - 1, q1.Y - 1, 12, 12), c => c.Blue > 150 && c.Red < 120 && c.Green > 80).Should()
            .BeGreaterThan(Count(plain, new Rect2(q1.X - 1, q1.Y - 1, 12, 12), c => c.Blue > 150 && c.Red < 120 && c.Green > 80));
    }

    [Fact]
    public void Unknown_size_renders_a_dashed_marker_and_the_render_follows_a_target_change_without_a_transaction()
    {
        var comp = Comp(60, "K60", NoSize);
        var rig = new Rig(es => { es.Add(comp); es.Add(Item(260, es.OfType<Enclosure>().Single(), LayoutItemKind.Device, comp.Id, 400, 500)); return es; });
        var marker = new Rect2(20 + 80 + 0.3, 20 + 100 + 0.3, 3.4, 3.4);          // 20 mm de face à 1:5 = 4 mm papier
        var before = rig.Png();
        Count(before, new Rect2(marker.X - 0.5, marker.Y - 0.5, 4.4, 4.4), c => c.Green < 200).Should().BeGreaterThan(8, "carré tireté et « ? »");
        // le contenu du catalogue change : DEMO-NOSIZE reçoit des dimensions (40 × 40 × 30) ; aucune entité ne change
        int rev = rig.Doc.Revision;
        var changed = ArticleCatalog().All.Select(a => a.Reference == NoSize ? a with { Size = new Dimensions(40, 40, 30) } : a);
        rig.Articles = new InMemoryArticleCatalog(changed);
        rig.Service.InvalidateCatalog();
        rig.Doc.Revision.Should().Be(rev);
        var after = rig.Png();
        // cadre réel 40 × 40 mm de face = 8 mm papier, de (100 ; 120) à (108 ; 128) : son bord droit n'existait pas avec le marqueur de 4 mm
        var rightEdge = new Rect2(20 + 80 + 8 - 0.6, 20 + 100 + 1, 1.2, 6);
        Count(before, rightEdge, c => c.Green < 200).Should().Be(0, "marqueur « ? » : rien à 8 mm");
        Count(after, rightEdge, c => c.Green < 200).Should().BeGreaterThan(4, "cadre réel dessiné après le changement de catalogue");
    }

    [Fact]
    public void Two_views_of_the_same_enclosure_render_on_their_own_folios()
    {
        var rig = new Rig(es =>
        {
            var f2 = new Folio { Id = Id(910), Number = 2, Kind = FolioKind.Layout };
            es.Add(f2);
            es.Add(LammeCAD.TestSupport.LayoutKit.View(501, es.OfType<Enclosure>().Single(), f2.Id, LayoutFace.Front, 10, 40, 40));
            return es;
        });
        var cam = new Camera();
        cam.SetView(new Point2(0, 0), Px);
        var second = rig.Renderer.RenderPng(Id(910), W, H, cam, new RenderOptions { Layout = rig.Service, ShowGrid = false });
        // face avant 600 × 800 à 1:10 : contour de (40 ; 40) à (100 ; 120)
        Count(second, new Rect2(39, 60, 2, 10), c => c.Green < 200).Should().BeGreaterThan(5);
        Count(second, new Rect2(129, 60, 2, 10), IsDark).Should().Be(0, "la vue du fond n'est pas sur ce folio");
    }
    /// <summary>P23 : graphisme générique par famille, zone, repère d'un encombrement inconnu et nomenclature d'implantation sur le folio (Skia raster).</summary>
    [Fact]
    public void P23_family_glyphs_zone_unknown_marker_and_the_layout_list_are_ink_on_the_folio()
    {
        var rig = new Rig(es =>
        {
            var enc = es.OfType<Enclosure>().Single();
            es.Add(Comp(31, "F1", "DEMO-BRK"));
            es.Add(Dev(131, enc, (Component)es.Last(), 300, 450, null));
            es.Add(Comp(32, "U1", NoSize));
            es.Add(Dev(132, enc, (Component)es.Last(), 400, 450, null));
            es.Add(Item(133, enc, LayoutItemKind.Zone, null, 250, 400, new Dimensions(250, 200, 0), label: "Zone A"));
            return es;
        });
        rig.Articles = new InMemoryArticleCatalog(ArticleCatalog().All.Append(new Article { Reference = "DEMO-BRK", Family = "Disjoncteur modulaire", Size = new Dimensions(18, 90, 60) }));
        rig.Service.InvalidateCatalog();
        var png = rig.Png();
        Save("layout-p23-glyphs-zone-list", png);
        // disjoncteur F1 (300 ; 450) 18 × 90 à 1:5 : l'emprise de 3,6 × 18 mm papier contient le repère et le graphisme (vis, levier)
        Count(png, new Rect2(20 + (300 / 5.0), 20 + (450 / 5.0), 3.6, 18), c => c.Green < 200).Should().BeGreaterThan(30, "graphisme de disjoncteur");
        // zone : trait mixte sur le bord haut, intérieur vide hors titre
        Count(png, new Rect2(20 + (250 / 5.0), 20 + (400 / 5.0) - 0.3, 50, 0.6), c => c.Green < 200).Should().BeGreaterThan(20, "bord de zone");
        Count(png, new Rect2(20 + (440 / 5.0), 20 + (550 / 5.0), 8, 8), c => c.Green < 200).Should().Be(0, "l'intérieur de la zone n'est pas rempli");
        // encombrement inconnu : marqueur pointillé de 20 mm de face (4 mm papier) et repère dessous
        Count(png, new Rect2(20 + (400 / 5.0), 20 + (450 / 5.0), 4, 6), c => c.Green < 200).Should().BeGreaterThan(10, "marqueur « ? » et repère de l'appareil inconnu");
        // nomenclature : à droite de la vue du fond (x ≥ 20 + 110 + 14 + 6 = 150 mm papier), sous le haut du cadre
        var list = new Rect2(150, 40, 120, 40);
        Count(png, list, c => c.Green < 200).Should().BeGreaterThan(150, "tableau et textes de la nomenclature");
    }
}
