using FluentAssertions;
using SkiaSharp;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Scene;
using LammeCAD.Domain;
using LammeCAD.Domain.CrossRef;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Symbols;
using LammeCAD.Rendering;
using LammeCAD.TestSupport;
using Xunit;

namespace LammeCAD.Rendering.Tests;

/// <summary>Rendu des repères, numéros de fils et renvois croisés avec de vrais symboles : PNG dans artifacts/render-tests/.</summary>
public class TagRenderTests
{
    private const int W = 900, H = 700;
    private const double Zoom = 5;

    private sealed class Scene
    {
        public ProjectDocument Doc = ProjectDocument.CreateNew("X");
        public InMemorySymbolCatalog Catalog = RealSymbols.Catalog();
        public EntityId F1, F2;
        public SymbolInstance Coil = null!, No = null!, NoOther = null!, Out = null!;
        public Wire Wire = null!;

        public Scene()
        {
            F1 = Doc.Folios.First().Id;
            F2 = EntityId.New();
            var comp = new Component { Id = EntityId.New(), Tag = "KM1" };
            Coil = Sym(RealSymbols.Coil, F1, 100, 100, comp.Id);
            No = Sym(RealSymbols.ContactNo, F1, 200, 100, comp.Id);
            NoOther = Sym(RealSymbols.ContactNo, F2, 100, 100, comp.Id);
            Out = Sym(RealSymbols.OffPageOut, F1, 160, 150, null, ValueMap.Empty.With("label", "L1"));
            Wire = new Wire { Id = EntityId.New(), FolioId = F1, Points = ValueList.Of(new Point2(100, 90), new Point2(100, 60), new Point2(200, 60)), Number = "27" };
            using var tx = Doc.Begin("scene");
            tx.Add(new Folio { Id = F2, Name = "Folio 2", Number = 2 });
            tx.Add(comp);
            foreach (var s in new[] { Coil, No, NoOther, Out }) tx.Add(s);
            tx.Add(Wire);
            tx.Commit();
        }

        private SymbolInstance Sym(string key, EntityId folio, double x, double y, EntityId? comp, ValueMap? attrs = null) => new()
        {
            Id = EntityId.New(), FolioId = folio, SymbolKey = key, Position = new Point2(x, y), ComponentId = comp, Attributes = attrs ?? ValueMap.Empty,
        };

        public byte[] Png(RenderOptions o)
        {
            var cam = new Camera();
            cam.SetView(new Point2(60, 40), Zoom);
            var index = new SceneIndex(Doc, Catalog);
            return new SceneRenderer(Doc, index).RenderPng(F1, W, H, cam, o);
        }

        public RenderOptions Options(bool tags, bool wires, bool xrefs) => new()
        {
            ShowGrid = false, ShowTags = tags, ShowWireNumbers = wires, ShowCrossRefs = xrefs,
            CrossRefs = CrossReferenceEngine.Build(Doc.Entities, Catalog),
        };

        public Rect2 Bounds(SymbolInstance s) => EntityGeometry.SymbolBounds(s, Catalog);
    }

    private static int Ink(SKBitmap b, Rect2 world, int ox = 60, int oy = 40)
    {
        int n = 0;
        var paper = Theme.Light.Paper;
        for (int y = Math.Max(0, (int)((world.Y - oy) * Zoom)); y < Math.Min(H, (int)((world.Bottom - oy) * Zoom)); y++)
            for (int x = Math.Max(0, (int)((world.X - ox) * Zoom)); x < Math.Min(W, (int)((world.Right - ox) * Zoom)); x++)
            {
                var p = b.GetPixel(x, y);
                if (Math.Abs(p.Red - paper.Red) + Math.Abs(p.Green - paper.Green) + Math.Abs(p.Blue - paper.Blue) > 90) n++;
            }
        return n;
    }

    private static void Save(string name, byte[] png)
    {
        var dir = Path.Combine(RealSymbols.Root(), "artifacts", "render-tests");
        Directory.CreateDirectory(dir);
        File.WriteAllBytes(Path.Combine(dir, name + ".png"), png);
    }

    [Fact]
    public void Component_tag_is_drawn_next_to_the_symbol_even_when_the_symbol_has_no_tag_of_its_own()
    {
        var s = new Scene();
        var on = s.Png(s.Options(true, false, false));
        var off = s.Png(s.Options(false, false, false));
        Save("11-tags-on", on); Save("11-tags-off", off);
        var b = s.Bounds(s.Coil);
        var zone = new Rect2(b.X - 22, b.Center.Y - 3, 21, 5);   // repère centré verticalement sur la boîte (DrawPlacement.TagPosition)
        using var bOn = SKBitmap.Decode(on); using var bOff = SKBitmap.Decode(off);
        Ink(bOn, zone).Should().BeGreaterThan(Ink(bOff, zone) + 30, "« KM1 » (repère du composant) à gauche de la bobine");
    }

    [Fact]
    public void Wire_number_sits_at_the_middle_of_the_longest_segment()
    {
        var s = new Scene();
        var on = s.Png(s.Options(false, true, false));
        var off = s.Png(s.Options(false, false, false));
        Save("12-wire-number-on", on);
        var zone = new Rect2(145, 55, 10, 4.5);      // milieu du segment (100,60)-(200,60), au-dessus du trait
        using var bOn = SKBitmap.Decode(on); using var bOff = SKBitmap.Decode(off);
        Ink(bOn, zone).Should().BeGreaterThan(Ink(bOff, zone) + 15);
        Ink(bOn, new Rect2(102, 62, 10, 6)).Should().Be(Ink(bOff, new Rect2(102, 62, 10, 6)), "rien ailleurs sur le fil");
    }

    [Fact]
    public void Cross_references_list_contacts_under_the_coil_and_the_coil_location_beside_each_contact()
    {
        var s = new Scene();
        var on = s.Png(s.Options(false, false, true));
        var off = s.Png(s.Options(false, false, false));
        Save("13-crossrefs-on", on); Save("13-crossrefs-off", off);
        using var bOn = SKBitmap.Decode(on); using var bOff = SKBitmap.Decode(off);
        var c = s.Bounds(s.Coil);
        var under = new Rect2(c.Center.X + 1, c.Bottom, 32, 9);   // tableau à droite de l'axe : « 13 ⌐ 14  /1.10 » et « 13 ⌐ 14  /2.5 »
        Ink(bOn, under).Should().BeGreaterThan(Ink(bOff, under) + 60);
        var n = s.Bounds(s.No);
        var beside = new Rect2(n.X - 15, n.Center.Y + 2, 14, 3.5);   // « /1.5 » : emplacement de la bobine, sous le repère (à gauche)
        Ink(bOn, beside).Should().BeGreaterThan(Ink(bOff, beside) + 20);
        var o = s.Bounds(s.Out);
        Ink(bOn, new Rect2(o.Right, o.Y, 14, 6)).Should().Be(Ink(bOff, new Rect2(o.Right, o.Y, 14, 6)), "renvoi sans correspondant : rien à afficher");
    }

    [Fact]
    public void Cross_reference_text_matches_the_engine_output()
    {
        var s = new Scene();
        var xr = CrossReferenceEngine.Build(s.Doc.Entities, s.Catalog);
        var entry = xr.ForTag("KM1")!;
        entry.Contacts.Select(CrossRefText.Contact).Should().Equal("13-14 /1.10", "13-14 /2.5");
        CrossRefText.Location(xr.ForSymbol(s.No.Id)!.Location).Should().Be("/1.5");
    }

    [Fact]
    public void Options_off_render_exactly_like_no_data_and_all_on_snapshot_is_saved()
    {
        var s = new Scene();
        var none = s.Png(new RenderOptions { ShowGrid = false, ShowTags = false, ShowWireNumbers = false, ShowCrossRefs = false });
        s.Png(s.Options(false, false, false)).Should().Equal(none);
        var all = s.Png(s.Options(true, true, true));
        Save("14-tags-wires-crossrefs", all);
        all.Should().NotEqual(none);
    }
}
