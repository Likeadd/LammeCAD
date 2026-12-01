using FluentAssertions;
using SkiaSharp;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Scene;
using LammeCAD.Domain;
using LammeCAD.Domain.CrossRef;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Symbols;
using LammeCAD.TestSupport;
using Xunit;

namespace LammeCAD.Rendering.Tests;

/// <summary>
/// P19/a — tests dorés du rendu des symboles IEC retouchés (Skia raster, sans écran) : folio d'exemple puissance + commande en thème clair et
/// sombre, planche de tous les symboles retouchés. PNG : artifacts/symbol-shots/{folio-symboles-light,folio-symboles-dark,planche-symboles}.png.
/// </summary>
public class SymbolFolioRenderTests
{
    private const double Px = 4;   // 4 px/mm : numéros de bornes affichés (seuil de 4 px/mm)

    /// <summary>Broches (id@x,y) des symboles retouchés, relevées avant retouche : les projets .vcad existants restent raccordés à l'identique.</summary>
    private static readonly string[] PinsBefore =
    {
        "iec.contact.power3p|1@-10,-10;2@-10,10;3@0,-10;4@0,10;5@10,-10;6@10,10",
        "iec.conn.shielded_conductor|1@0,-10;2@0,10",
        "iec.ctrl.pb_no|13@0,-10;14@0,10",
        "iec.ctrl.pb_nc|11@0,-10;12@0,10",
        "iec.ctrl.estop|11@0,-10;12@0,10",
        "iec.ctrl.pb_lit|13@0,-10;14@0,10",
        "iec.mach.vfd|L1@-10,-15;L2@0,-15;L3@10,-15;U@-10,15;V@0,15;W@10,15",
        "iec.prot.breaker1p|1@0,-10;2@0,10",
        "iec.prot.breaker2p|1@-5,-10;2@-5,10;3@5,-10;4@5,10",
        "iec.prot.breaker3p|1@-10,-10;2@-10,10;3@0,-10;4@0,10;5@10,-10;6@10,10",
        "iec.prot.breaker4p|1@-15,-10;2@-15,10;3@-5,-10;4@-5,10;5@5,-10;6@5,10;7@15,-10;8@15,10",
        "iec.prot.breaker1pn|1@-5,-10;2@-5,10;N1@5,-10;N2@5,10",
        "iec.prot.breaker_motor3p|1@-10,-10;2@-10,10;3@0,-10;4@0,10;5@10,-10;6@10,10",
        "iec.prot.rcbo1pn|1@-5,-10;2@-5,10;N1@5,-10;N2@5,10",
        "iec.prot.rcbo2p|1@-5,-10;2@-5,10;3@5,-10;4@5,10",
        "iec.prot.rcbo4p|1@-15,-10;2@-15,10;3@-5,-10;4@-5,10;5@5,-10;6@5,10;7@15,-10;8@15,10",
        "iec.prot.rcd2p|1@-5,-10;2@-5,10;3@5,-10;4@5,10",
        "iec.prot.rcd4p|1@-15,-10;2@-15,10;3@-5,-10;4@-5,10;5@5,-10;6@5,10;7@15,-10;8@15,10",
        "iec.prot.disconnector1p|1@0,-10;2@0,10",
        "iec.prot.disconnector2p|1@-5,-10;2@-5,10;3@5,-10;4@5,10",
        "iec.prot.disconnector3p|1@-10,-10;2@-10,10;3@0,-10;4@0,10;5@10,-10;6@10,10",
        "iec.prot.disconnector4p|1@-15,-10;2@-15,10;3@-5,-10;4@-5,10;5@5,-10;6@5,10;7@15,-10;8@15,10",
        "iec.prot.switch_disconnector1p|1@0,-10;2@0,10",
        "iec.prot.switch_disconnector2p|1@-5,-10;2@-5,10;3@5,-10;4@5,10",
        "iec.prot.switch_disconnector3p|1@-10,-10;2@-10,10;3@0,-10;4@0,10;5@10,-10;6@10,10",
        "iec.prot.switch_disconnector4p|1@-15,-10;2@-15,10;3@-5,-10;4@-5,10;5@5,-10;6@5,10;7@15,-10;8@15,10",
        "iec.prot.fuse_switch1p|1@0,-10;2@0,10",
        "iec.prot.fuse_switch3p|1@-10,-10;2@-10,10;3@0,-10;4@0,10;5@10,-10;6@10,10",
        "iec.prot.fuse|1@0,-10;2@0,10",
        "iec.prot.fuse_switch2p|1@-5,-10;2@-5,10;3@5,-10;4@5,10",
        "iec.prot.fuse_switch4p|1@-15,-10;2@-15,10;3@-5,-10;4@-5,10;5@5,-10;6@5,10;7@15,-10;8@15,10",
        "iec.relay.coil_delay_on|A1@0,-10;A2@0,10",
        "iec.relay.coil_delay_off|A1@0,-10;A2@0,10",
        "iec.relay.contact_no_delay_on|17@0,-10;18@0,10",
        "iec.relay.contact_nc_delay_on|15@0,-10;16@0,10",
        "iec.relay.contact_no_delay_off|17@0,-10;18@0,10",
        "iec.relay.contact_nc_delay_off|15@0,-10;16@0,10",
        "iec.relay.contact_power_1p|1@0,-10;2@0,10",
        "iec.relay.contact_power_2p|1@-5,-10;2@-5,10;3@5,-10;4@5,10",
        "iec.relay.contact_power_3p|1@-10,-10;2@-10,10;3@0,-10;4@0,10;5@10,-10;6@10,10",
        "iec.relay.contact_power_4p|1@-15,-10;2@-15,10;3@-5,-10;4@-5,10;5@5,-10;6@5,10;7@15,-10;8@15,10",
        "iec.safe.estop_2nc|11@-5,-10;12@-5,10;21@5,-10;22@5,10",
        "iec.sens.solenoid_valve_2_2|A1@0,-10;A2@0,10",
        "iec.term.single|1@0,-10;2@0,10",
    };

    /// <summary>Symboles de la planche : retouchés + symboles de référence de l'audit (contacts, bobine, voyant, moteurs, transformateur…).</summary>
    private static readonly string[] Audited =
    {
        "iec.contact.no", "iec.contact.nc", "iec.relay.contact_co_11_12_14", "iec.protection.breaker1p", "iec.coil.contactor", "iec.signal.lamp",
        "iec.motor.3ph", "iec.mach.motor_1ph", "iec.mach.transformer_1ph", "iec.mach.smps_24v", "iec.terminal.single", "iec.earth.pe",
        "iec.flag.offpage_out", "iec.term.flag_in", "iec.sld.junction_node", "iec.prot.thermal_relay3p",
    };

    private static InMemorySymbolCatalog IecCatalog()
    {
        var catalog = new InMemorySymbolCatalog();
        foreach (var f in Directory.GetFiles(Path.Combine(RealSymbols.Root(), "assets", "symbols", "iec"), "*.json").Order(StringComparer.Ordinal))
            foreach (var s in SymbolJson.ParseLibrary(File.ReadAllText(f)).Symbols) catalog.Add(s);
        return catalog;
    }

    private static string ShotsDir()
    {
        var dir = Path.Combine(RealSymbols.Root(), "artifacts", "symbol-shots");
        Directory.CreateDirectory(dir);
        return dir;
    }

    // ---------- folio d'exemple ----------

    private sealed class Folio1
    {
        public readonly ProjectDocument Doc = ProjectDocument.CreateNew("Symboles");
        public readonly InMemorySymbolCatalog Catalog = IecCatalog();
        public readonly EntityId F;
        public readonly List<SymbolInstance> Symbols = new();
        public SymbolInstance Km1Coil = null!, Estop = null!, Ka1Coil = null!, Q0 = null!, Q2 = null!;

        public Folio1()
        {
            F = Doc.Folios.First().Id;
            var km1 = new Component { Id = EntityId.New(), Tag = "-KM1" };
            var ka1 = new Component { Id = EntityId.New(), Tag = "-KA1" };
            var wires = new List<Wire>();
            SymbolInstance S(string key, double x, double y, string tag = "", EntityId? comp = null, bool mirror = false)
            {
                var s = new SymbolInstance { Id = EntityId.New(), FolioId = F, SymbolKey = key, Position = new Point2(x, y), Tag = tag, ComponentId = comp, Mirror = mirror };
                Symbols.Add(s);
                return s;
            }
            void W(params (double X, double Y)[] p) =>
                wires.Add(new Wire { Id = EntityId.New(), FolioId = F, Points = new ValueList<Point2>(p.Select(q => new Point2(q.X, q.Y))) });

            // puissance : interrupteur-sectionneur 4P, disjoncteur moteur, contacteur, relais thermique, moteur
            Q0 = S("iec.prot.switch_disconnector4p", 60, 60, "-Q0");        // arrivée laissée libre : marqueurs discrets de bornes non raccordées
            S("iec.prot.breaker_motor3p", 55, 95, "-Q1");
            S("iec.contact.power3p", 55, 125, comp: km1.Id);
            S("iec.prot.thermal_relay3p", 55, 155, "-F1");
            S("iec.motor.3ph", 55, 190, "-M1");
            foreach (var x in new double[] { 45, 55, 65 })
            {
                W((x, 70), (x, 85)); W((x, 105), (x, 115)); W((x, 135), (x, 145)); W((x, 165), (x, 175));
            }
            W((75, 70), (75, 80), (100, 80), (100, 85));                 // neutre vers le fusible
            S("iec.prot.fuse", 100, 95, "-F2");
            W((100, 105), (100, 115));
            S("iec.terminal.single", 100, 120, "-X1");
            W((100, 125), (100, 140));
            // variateur : sectionneur-fusibles, variateur, câble blindé, moteur
            Q2 = S("iec.prot.fuse_switch3p", 140, 95, "-Q2");
            S("iec.mach.vfd", 140, 130, "-U1");
            foreach (var x in new double[] { 130, 140, 150 }) W((x, 105), (x, 115));
            S("iec.conn.shielded_conductor", 140, 160, "-W1");
            W((130, 145), (130, 180)); W((140, 145), (140, 150)); W((140, 170), (140, 180)); W((150, 145), (150, 180));
            S("iec.motor.3ph", 140, 195, "-M2");
            S("iec.earth.pe", 170, 165);
            W((170, 160), (170, 150), (150, 150));                         // PE en dérivation en T sur la phase W (démonstration de point de jonction)

            // commande : rails, arrêt d'urgence, marche avec auto-maintien, contacts, bobines, voyant, électrovanne
            S("iec.term.flag_in", 220, 40, mirror: true);
            S("iec.flag.offpage_out", 395, 40);
            W((220, 40), (395, 40));
            W((220, 250), (395, 250));
            S("iec.term.flag_in", 220, 250, mirror: true);
            Estop = S("iec.ctrl.estop", 235, 65, "-S0");
            S("iec.ctrl.pb_no", 235, 100, "-S1");
            S("iec.contact.no", 255, 100, comp: km1.Id);
            S("iec.contact.nc", 235, 140, comp: ka1.Id);
            Km1Coil = S("iec.coil.contactor", 235, 175, comp: km1.Id);
            W((235, 40), (235, 55)); W((235, 75), (235, 90)); W((235, 80), (255, 80), (255, 90));
            W((235, 110), (235, 130)); W((255, 110), (255, 120), (235, 120)); W((235, 150), (235, 165)); W((235, 185), (235, 250));
            S("iec.contact.no", 290, 100, comp: km1.Id);
            Ka1Coil = S("iec.relay.coil_delay_on", 290, 175, comp: ka1.Id);
            W((290, 40), (290, 90)); W((290, 110), (290, 165)); W((290, 185), (290, 250));
            S("iec.relay.contact_no_delay_on", 340, 100, comp: ka1.Id);
            S("iec.signal.lamp", 340, 175, "-H1");
            W((340, 40), (340, 90)); W((340, 110), (340, 165)); W((340, 185), (340, 250));
            S("iec.contact.nc", 380, 100, comp: km1.Id);
            S("iec.terminal.single", 380, 140, "-X2");
            S("iec.sens.solenoid_valve_2_2", 380, 175, "-Y1");
            W((380, 40), (380, 90)); W((380, 110), (380, 135)); W((380, 145), (380, 165)); W((380, 185), (380, 250));

            using var tx = Doc.Begin("folio d'exemple");
            tx.Add(km1); tx.Add(ka1);
            foreach (var s in Symbols) tx.Add(s);
            foreach (var w in wires) tx.Add(w);
            tx.Commit();
        }

        public PotentialResult Potentials() => new PotentialEngine(Catalog).Compute(Doc.Entities.OfType<FolioEntity>());

        public byte[] Png(Theme theme)
        {
            var pots = Potentials();
            var xr = CrossReferenceEngine.Build(Doc.Entities, Catalog, pots);
            using var index = new SceneIndex(Doc, Catalog);
            var cam = new Camera();
            cam.SetView(new Point2(0, 0), Px);
            return new SceneRenderer(Doc, index).RenderPng(F, (int)Math.Ceiling(420 * Px), (int)Math.Ceiling(297 * Px), cam,
                new RenderOptions { Theme = theme, ShowGrid = false, Potentials = pots, CrossRefs = xr });
        }
    }

    /// <summary>Pixels encrés (écart au papier &gt; 120) d'une zone monde, et parmi eux ceux qui ne sont pas d'un gris neutre.</summary>
    private static (int Ink, int Colored) Scan(SKBitmap b, Rect2 world, SKColor paper)
    {
        int ink = 0, colored = 0;
        for (int y = (int)(world.Y * Px); y < (int)(world.Bottom * Px); y++)
            for (int x = (int)(world.X * Px); x < (int)(world.Right * Px); x++)
            {
                var p = b.GetPixel(x, y);
                if (Math.Abs(p.Red - paper.Red) + Math.Abs(p.Green - paper.Green) + Math.Abs(p.Blue - paper.Blue) <= 120) continue;
                ink++;
                if (Math.Max(Math.Max(p.Red, p.Green), p.Blue) - Math.Min(Math.Min(p.Red, p.Green), p.Blue) > 40) colored++;
            }
        return (ink, colored);
    }

    [Theory]
    [InlineData("light")]
    [InlineData("dark")]
    public void Example_folio_draws_symbols_in_neutral_theme_ink_with_readable_texts(string mode)
    {
        var theme = mode == "light" ? Theme.Light : Theme.Dark;
        var f = new Folio1();
        var png = f.Png(theme);
        File.WriteAllBytes(Path.Combine(ShotsDir(), $"folio-symboles-{mode}.png"), png);
        using var b = SKBitmap.Decode(png);

        // arrêt d'urgence (lame, tête coup de poing, liaison en tirets) : encre neutre du thème, jamais de couleur (ni cyan ni rouge)
        var (ink, colored) = Scan(b, new Rect2(226, 58, 8.6, 14), theme.Paper);
        ink.Should().BeGreaterThan(60, "symbole dessiné");
        colored.Should().Be(0, "traits de symbole à l'encre neutre du thème");
        var e = f.Estop;
        using (var probe = SKBitmap.Decode(png))
        {
            var c = probe.GetPixel((int)Math.Round((e.Position.X - 7) * Px), (int)Math.Round(e.Position.Y * Px));   // plat de la tête coup de poing
            (mode == "light" ? c.Red < 110 : c.Red > 150).Should().BeTrue($"trait {(mode == "light" ? "noir" : "clair")} : {c}");
        }

        // numéro de borne « A1 » à droite du conducteur, sous l'extrémité haute de la bobine KM1 (2,5 mm de haut)
        var k = f.Km1Coil.Position;
        Scan(b, new Rect2(k.X + 0.6, k.Y - 10, 4, 3), theme.Paper).Ink.Should().BeGreaterThan(8);
        // repère « -KM1 » à gauche de la bobine, centré verticalement
        Scan(b, new Rect2(k.X - 25, k.Y - 2.5, 18, 4), theme.Paper).Ink.Should().BeGreaterThan(40);
        // tableau des contacts sous la bobine, à droite de l'axe (6 lignes : 3 pôles, 2 NO, 1 NF)
        var table = new Rect2(k.X + 1, k.Y + 10, 30, 6 * DrawPlacement.XrefRowPitch + 1);
        Scan(b, table, theme.Paper).Ink.Should().BeGreaterThan(300);
    }

    [Fact]
    public void Example_folio_is_fully_wired_and_paper_matches_screen()
    {
        var f = new Folio1();
        var pots = f.Potentials();
        var wired = f.Symbols.Where(s => s.Id != f.Q0.Id && s.Id != f.Q2.Id && s.SymbolKey is not "iec.flag.offpage_out" and not "iec.term.flag_in").Select(s => s.Id).ToHashSet();
        pots.Issues.Where(i => i.Kind == IssueKind.UnconnectedPin && wired.Contains(i.Subject.Entity))
            .Select(i => f.Doc.Get<SymbolInstance>(i.Subject.Entity)!.SymbolKey + "/" + i.Subject.Pin)
            .Should().BeEmpty("toutes les bornes retouchées raccordées restent raccordées");
        pots.JunctionsOf(f.F).Should().Contain(new Point2(150, 150)).And.Contain(new Point2(235, 80));

        // papier (FolioDrawingBuilder → DrawingPainter) et écran (SceneRenderer) partagent DrawPlacement : même dessin à 0,5 % près
        var xr = CrossReferenceEngine.Build(f.Doc.Entities, f.Catalog, pots);
        var folio = f.Doc.Get<Folio>(f.F)!;
        var drawing = FolioDrawingBuilder.Build(folio, f.Doc.Entities.ToList(), f.Catalog, new DrawingInputs(pots, xr, null, 1, TitleBlocks.Resolve(f.Doc.Info)));
        var paper = DrawingPainter.RenderPng(drawing, Px);
        using var index = new SceneIndex(f.Doc, f.Catalog);
        var cam = new Camera();
        cam.SetView(new Point2(0, 0), Px);
        var screen = new SceneRenderer(f.Doc, index).RenderPng(f.F, (int)Math.Ceiling(folio.Width * Px), (int)Math.Ceiling(folio.Height * Px), cam,
            new RenderOptions { Theme = Theme.Light with { Background = SKColors.White }, ShowGrid = false, ShowUnconnectedPins = false, Potentials = pots, CrossRefs = xr });
        using var x = SKBitmap.Decode(paper);
        using var y = SKBitmap.Decode(screen);
        int diff = 0;
        for (int j = 0; j < x.Height; j++)
            for (int i = 0; i < x.Width; i++)
            {
                SKColor p = x.GetPixel(i, j), q = y.GetPixel(i, j);
                if (Math.Abs(p.Red - q.Red) > 32 || Math.Abs(p.Green - q.Green) > 32 || Math.Abs(p.Blue - q.Blue) > 32) diff++;
            }
        ((double)diff / (x.Width * x.Height)).Should().BeLessThanOrEqualTo(0.005, $"{diff} pixels différents");
    }

    // ---------- compatibilité et planche ----------

    [Fact]
    public void Retouched_symbols_keep_their_keys_pin_ids_and_pin_positions()
    {
        var catalog = IecCatalog();
        foreach (var line in PinsBefore)
        {
            var parts = line.Split('|');
            var def = catalog.Find(parts[0]);
            def.Should().NotBeNull(parts[0]);
            var actual = string.Join(";", def!.ConnectionPoints.Select(p => FormattableString.Invariant($"{p.Id}@{p.Position.X:0.##},{p.Position.Y:0.##}")));
            actual.Should().Be(parts[1], $"{parts[0]} : broches inchangées");
        }
    }

    [Fact]
    public void Retouched_symbols_sheet_is_written_and_every_cell_is_drawn()
    {
        var catalog = IecCatalog();
        var keys = PinsBefore.Select(l => l.Split('|')[0]).Concat(Audited).ToList();
        const int cols = 8, cell = 200, caption = 22;
        int rows = (keys.Count + cols - 1) / cols;
        using var sheet = new SKBitmap(cols * cell, rows * (cell + caption));
        var doc = ProjectDocument.CreateNew("Planche");
        using var index = new SceneIndex(doc, catalog);
        var renderer = new SceneRenderer(doc, index);
        using (var c = new SKCanvas(sheet))
        using (var font = new SKFont(SKTypeface.FromFamilyName("Arial") ?? SKTypeface.Default, 11))
        using (var text = new SKPaint { Color = new SKColor(0x33, 0x33, 0x33), IsAntialias = true })
        using (var frame = new SKPaint { Color = new SKColor(0xDD, 0xDD, 0xDD), Style = SKPaintStyle.Stroke })
        {
            c.Clear(SKColors.White);
            for (int i = 0; i < keys.Count; i++)
            {
                var def = catalog.Find(keys[i]);
                def.Should().NotBeNull(keys[i]);
                using var one = new SKBitmap(cell, cell);
                using (var oc = new SKCanvas(one)) renderer.RenderSymbolPreview(oc, cell, cell, def!, Theme.Light);
                int ink = 0;
                for (int y = 0; y < cell; y += 1)
                    for (int x = 0; x < cell; x += 1)
                        if (one.GetPixel(x, y).Red < 128) ink++;
                ink.Should().BeGreaterThan(80, $"{keys[i]} dessiné");
                float ox = (i % cols) * cell, oy = (i / cols) * (cell + caption);
                c.DrawBitmap(one, ox, oy);
                c.DrawRect(ox + 0.5f, oy + 0.5f, cell - 1, cell + caption - 1, frame);
                c.DrawText(keys[i], ox + 6, oy + cell + 15, font, text);
            }
        }
        using var img = SKImage.FromBitmap(sheet);
        using var data = img.Encode(SKEncodedImageFormat.Png, 100);
        var path = Path.Combine(ShotsDir(), "planche-symboles.png");
        File.WriteAllBytes(path, data.ToArray());
        File.Exists(path).Should().BeTrue();
    }
}
