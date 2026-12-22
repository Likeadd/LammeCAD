using System.Text;
using FluentAssertions;
using FsCheck;
using FsCheck.Xunit;
using LammeCAD.Domain;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Symbols;
using LammeCAD.Infrastructure.Export;
using Xunit;

namespace LammeCAD.Infrastructure.Tests;

public class DxfExportTests
{
    private static string Dxf(FolioDrawing d, DxfOptions? o = null)
    {
        var sw = new StringWriter();
        DxfExport.Write(d, sw, o ?? new DxfOptions());
        return sw.ToString();
    }

    private static List<(int Code, string Value)> Pairs(string dxf)
    {
        var lines = dxf.Split("\r\n");
        lines[^1].Should().BeEmpty("le fichier se termine par une fin de ligne");
        lines = lines[..^1];
        (lines.Length % 2).Should().Be(0);
        var pairs = new List<(int, string)>();
        for (int i = 0; i < lines.Length; i += 2)
        {
            int.TryParse(lines[i], out var code).Should().BeTrue($"code de groupe entier à la ligne {i + 1} : « {lines[i]} »");
            pairs.Add((code, lines[i + 1]));
        }
        return pairs;
    }

    private static FolioDrawing Drawing(double w, double h, params DrawItem[] items) => new(EntityId.New(), w, h, items.ToValueList());

    // ---------------------------------------------------------------- G5

    private static readonly SymbolDefinition Sym = new()
    {
        Key = "t.sym", Role = SymbolRole.Generic,
        Primitives = ValueList.Of(
            new SymbolPrimitive { Kind = PrimitiveKind.Rect, Points = ValueList.Of(new Point2(-5, -8), new Point2(5, 8)) },
            new SymbolPrimitive { Kind = PrimitiveKind.Line, Points = ValueList.Of(new Point2(0, -8), new Point2(0, -12)) },
            new SymbolPrimitive { Kind = PrimitiveKind.Arc, Points = ValueList.Of(new Point2(0, 0)), Radius = 4, Start = 0, Sweep = 180 }),
        ConnectionPoints = ValueList.Of(new ConnectionPoint { Id = "1", Position = new Point2(0, -12), Label = "A1" }),
    };

    /// <summary>Folio A3 de test : symbole en miroir, 2 fils numérotés, renvoi, jonction, rectangle rouge, trait tireté, arc de 90° à sweep négatif, texte multi-ligne.</summary>
    internal static FolioDrawing G5()
    {
        var f = new Folio { Id = new EntityId(new Guid("00000000-0000-0000-0000-0000000000f1")), Name = "G5", Number = 1, Title = "Doré G5" };
        EntityId Id(int n) => new(new Guid(n, 0, 0, new byte[8]));
        var catalog = new InMemorySymbolCatalog(new[] { Sym });
        var comp = new Component { Id = Id(100), Tag = "K1" };
        var es = new List<Entity>
        {
            new ProjectInfo { Id = Id(1), Name = "Projet G5", Client = "Client" }, f, comp,
            new SymbolInstance { Id = Id(2), FolioId = f.Id, SymbolKey = "t.sym", Position = new Point2(100, 100), Mirror = true, ComponentId = comp.Id },
            new Wire { Id = Id(3), FolioId = f.Id, Points = ValueList.Of(new Point2(10, 20), new Point2(10, 60), new Point2(50, 60)), Number = "101" },
            new Wire { Id = Id(4), FolioId = f.Id, Points = ValueList.Of(new Point2(200, 20), new Point2(200, 90)), Number = "102" },
            new GraphicShape { Id = Id(5), FolioId = f.Id, Kind = ShapeKind.Rect, Points = ValueList.Of(new Point2(300, 30), new Point2(340, 60)), Stroke = new Stroke(0.5, 0xFFFF0000, DashStyle.Solid), Layer = "Câbles/Puissance" },
            new GraphicShape { Id = Id(6), FolioId = f.Id, Kind = ShapeKind.Line, Points = ValueList.Of(new Point2(20, 150), new Point2(120, 150)), Stroke = new Stroke(0.25, 0xFF000000, DashStyle.Dash) },
            new GraphicShape { Id = Id(7), FolioId = f.Id, Kind = ShapeKind.Arc, Points = ValueList.Of(new Point2(250, 150)), Radius = 20, StartAngle = 90, SweepAngle = -90, Stroke = new Stroke(0.25, 0xFF000000, DashStyle.Solid) },
            new TextItem { Id = Id(8), FolioId = f.Id, Position = new Point2(40, 200), Text = "é Ω %% \\\nsuite", Height = 3.5 },
        };
        var junction = new Point2(10, 60);
        var built = FolioDrawingBuilder.Build(f, es, catalog, new DrawingInputs(null, null, null, 1, TitleBlocks.Standard));
        return built with { Items = built.Items.Insert(built.Items.Count - 1, new DrawCircle("VC_JUNCTION", DrawPlacement.WireColor, 0, DashStyle.Solid, junction, 1, true)) };
    }

    private static string RepoRoot()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "LammeCAD.slnx"))) d = d.Parent;
        return d?.FullName ?? throw new DirectoryNotFoundException("racine du dépôt introuvable");
    }

    [Fact]
    public void G5_matches_the_versioned_reference_byte_for_byte()
    {
        var d = G5();
        var sw = new StringWriter();
        DxfExport.Write(d, sw, new DxfOptions());
        var bytes = Encoding.GetEncoding(1252).GetBytes(sw.ToString());
        var path = Path.Combine(RepoRoot(), "tests", "LammeCAD.Infrastructure.Tests", "references", "g5.dxf");
        if (Environment.GetEnvironmentVariable("LAMMECAD_UPDATE_REFERENCES") == "1")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, bytes);
        }
        File.Exists(path).Should().BeTrue("référence absente : la régénérer avec LAMMECAD_UPDATE_REFERENCES=1");
        File.ReadAllBytes(path).Should().Equal(bytes);
        using var tmp = new TempDir();
        new DxfFileWriter().WriteFile(d, tmp.File("g5.dxf"), new DxfOptions(), overwrite: false);
        File.ReadAllBytes(tmp.File("g5.dxf")).Should().Equal(bytes, "le fichier écrit est identique à la sortie du flux");
    }

    [Fact]
    public void G5_spot_checks_y_flip_unicode_percent_layer_and_arc()
    {
        var dxf = Dxf(G5());
        dxf.Should().Contain("10\r\n10\r\n20\r\n277\r\n", "le point papier (10, 20) devient (10, 277)");
        dxf.Should().Contain("\\U+03A9");
        dxf.Should().Contain("%%%%%%");
        dxf.Should().Contain("\\\\");
        dxf.Should().Contain("U_CABLES_PUISSANCE");
        dxf.Should().Contain("AC1009").And.Contain("ANSI_1252").And.Contain("arial.ttf");
        // arc papier (start 90, sweep -90) → DXF de −90 (270°) à 0°
        dxf.Should().Contain("0\r\nARC\r\n").And.Contain("50\r\n270\r\n51\r\n0\r\n");
        var pairs = Pairs(dxf);
        pairs.Count(p => p.Code == 0 && p.Value == "TEXT").Should().BeGreaterThan(5);
        pairs.Where(p => p.Code == 6).Select(p => p.Value).Distinct().Should().Contain("VC_DASH");
    }

    [Fact]
    public void Injection_attempt_in_a_text_gives_one_text_entity_and_no_extra_entity()
    {
        var d = Drawing(420, 297, new DrawText("0", 0xFF000000, 0, DashStyle.Solid, new Point2(5, 5), "x\n0\nLINE\r\n0\r\nSECTION", 3, 0, TextAnchor.BottomLeft, false));
        var pairs = Pairs(Dxf(d));
        pairs.Count(p => p.Code == 0 && p.Value == "TEXT").Should().Be(1);
        pairs.Count(p => p.Code == 0 && p.Value == "LINE").Should().Be(0);
        pairs.Single(p => p.Code == 1 && p.Value != "AC1009").Value.Should().Be("x0LINE0SECTION");
        var direct = Drawing(420, 297, new DrawText("0", 0xFF000000, 0, DashStyle.Solid, new Point2(5, 5), "\n0\nLINE", 3, 0, TextAnchor.BottomLeft, false));
        Pairs(Dxf(direct)).Count(p => p.Code == 0 && p.Value == "LINE").Should().Be(0);
    }

    [Fact]
    public void Layer_names_are_folded_prefixed_unique_and_at_most_31_characters()
    {
        DxfExport.FoldLayer("Câbles/Puissance").Should().Be("CABLES_PUISSANCE");
        DxfExport.FoldLayer(new string('a', 40)).Should().HaveLength(31);
        var d = Drawing(100, 100,
            new DrawLine("a b", 0xFF000000, 0, DashStyle.Solid, default, new Point2(1, 1)),
            new DrawLine("A_B", 0xFF000000, 0, DashStyle.Solid, default, new Point2(1, 1)),
            new DrawLine("VC_FRAME", 0xFF000000, 0, DashStyle.Solid, default, new Point2(1, 1)));
        var layers = Pairs(Dxf(d)).Where((p, i) => p.Code == 2).Select(p => p.Value).ToList();
        layers.Should().Contain(new[] { "U_A_B", "U_A_B_2", "VC_FRAME" });
    }

    [Fact]
    public void Non_finite_values_fail_before_any_output()
    {
        var d = Drawing(100, 100, new DrawLine("0", 0xFF000000, 0, DashStyle.Solid, new Point2(double.NaN, 1), new Point2(1, 1)));
        var sw = new StringWriter();
        FluentActions.Invoking(() => DxfExport.Write(d, sw, new DxfOptions())).Should().Throw<InvalidOperationException>();
        sw.ToString().Should().BeEmpty();
        using var tmp = new TempDir();
        FluentActions.Invoking(() => new DxfFileWriter().WriteFile(d, tmp.File("x.dxf"), new DxfOptions(), true)).Should().Throw<InvalidOperationException>();
        Directory.GetFiles(tmp.Path).Should().BeEmpty("aucun fichier partiel ni temporaire");
    }

    [Fact]
    public void Existing_file_is_not_replaced_without_overwrite_and_failures_leave_it_intact()
    {
        using var tmp = new TempDir();
        File.WriteAllText(tmp.File("a.dxf"), "ancien");
        var d = Drawing(100, 100);
        FluentActions.Invoking(() => new DxfFileWriter().WriteFile(d, tmp.File("a.dxf"), new DxfOptions(), false)).Should().Throw<IOException>();
        File.ReadAllText(tmp.File("a.dxf")).Should().Be("ancien");
        new DxfFileWriter().WriteFile(d, tmp.File("a.dxf"), new DxfOptions(), true);
        File.ReadAllText(tmp.File("a.dxf")).Should().StartWith("0\r\nSECTION");
        Directory.GetFiles(tmp.Path).Should().ContainSingle();
    }

    [Fact]
    public void Colors_use_aci_nearest_neighbour_and_monochrome_forces_7()
    {
        DxfExport.AciOf(0xFFFF0000).Should().Be(1);
        DxfExport.AciOf(0xFFFFFF00).Should().Be(2);
        DxfExport.AciOf(0xFF00FF00).Should().Be(3);
        DxfExport.AciOf(0xFF00FFFF).Should().Be(4);
        DxfExport.AciOf(0xFF1F2FBF).Should().Be(5);
        DxfExport.AciOf(0xFFFF00FF).Should().Be(6);
        DxfExport.AciOf(0xFF000000).Should().Be(7);
        DxfExport.AciOf(0xFFFFFFFF).Should().Be(7);
        var d = Drawing(10, 10, new DrawLine("0", 0xFFFF0000, 0, DashStyle.Solid, default, new Point2(1, 1)));
        Pairs(Dxf(d)).Where(p => p.Code == 62).Select(p => p.Value).Should().Contain("1").And.NotContain("9");
        Pairs(Dxf(d, new DxfOptions(true))).Where((p, i) => p.Code == 62 && p.Value == "1").Should().BeEmpty();
    }

    [Fact]
    public void Arcs_full_circles_filled_discs_fans_and_notes()
    {
        var convex = new DrawPolyline("0", 0x5AFF0000, 0, DashStyle.Solid, ValueList.Of(new Point2(0, 0), new Point2(10, 0), new Point2(10, 10), new Point2(0, 10)), true, true);
        var concave = new DrawPolyline("0", 0x5AFF0000, 0, DashStyle.Solid, ValueList.Of(new Point2(0, 0), new Point2(10, 0), new Point2(5, 3), new Point2(10, 10), new Point2(0, 10)), true, true);
        var d = Drawing(50, 50, convex, concave,
            new DrawArc("0", 0xFF000000, 0.35, DashStyle.Solid, new Point2(5, 5), 3, 0, 400),
            new DrawArc("0", 0xFF000000, 0.35, DashStyle.Solid, new Point2(5, 5), 3, 30, 60),
            new DrawCircle("0", 0xFF000000, 0, DashStyle.Solid, new Point2(20, 20), 2, true));
        var sw = new StringWriter();
        var report = DxfExport.Write(d, sw, new DxfOptions());
        var pairs = Pairs(sw.ToString());
        pairs.Count(p => p.Code == 0 && p.Value == "SOLID").Should().Be(2);
        pairs.Count(p => p.Code == 0 && p.Value == "CIRCLE").Should().Be(1);
        pairs.Count(p => p.Code == 0 && p.Value == "ARC").Should().Be(1);
        pairs.Count(p => p.Code == 0 && p.Value == "POLYLINE").Should().Be(1);
        pairs.Should().Contain((42, "1"));
        report.Notes.Should().Contain(n => n.Contains("non convexe")).And.Contain(n => n.Contains("épaisseurs")).And.Contain(n => n.Contains("millimètres"));
        // arc papier 30°..90° (sweep > 0) → DXF de −90 (270°) à −30 (330°)
        sw.ToString().Should().Contain("50\r\n270\r\n51\r\n330\r\n");
    }

    [Fact]
    public void Numbers_are_invariant_without_exponent_and_negative_zero_is_zero()
    {
        DxfExport.Num(-0.0000001).Should().Be("0");
        DxfExport.Num(1234567.123456789).Should().Be("1234567.123457");
        DxfExport.Num(1e-9).Should().Be("0");
        DxfExport.Num(1e21).Should().NotContain("E");
        DxfExport.Escape("a\tb\u0001%\\é€\U0001F600").Should().Be("ab%%%\\\\é€?");
    }

    [Fact]
    public void Empty_folio_gives_a_valid_file_and_empty_text_omits_the_entity()
    {
        var d = Drawing(420, 297, new DrawText("0", 0xFF000000, 0, DashStyle.Solid, new Point2(1, 1), "\u0001\u0002", 3, 0, TextAnchor.BottomLeft, false));
        var pairs = Pairs(Dxf(d));
        pairs.Should().Contain((0, "EOF"));
        pairs.Count(p => p.Code == 0 && p.Value == "TEXT").Should().Be(0);
        pairs.SkipWhile(p => p.Value != "$EXTMAX").Skip(1).Take(2).Select(p => p.Value).Should().Equal("420", "297");
    }

    [Fact]
    public void Text_alignment_and_rotation_use_dxf_codes()
    {
        var d = Drawing(100, 100,
            new DrawText("0", 0xFF000000, 0, DashStyle.Solid, new Point2(10, 10), "c", 5, 0, TextAnchor.BottomCenter, false),
            new DrawText("0", 0xFF000000, 0, DashStyle.Solid, new Point2(10, 20), "r", 5, 90, TextAnchor.BottomRight, false));
        var dxf = Dxf(d);
        dxf.Should().Contain("72\r\n1\r\n73\r\n0\r\n11\r\n10\r\n21\r\n90\r\n");
        dxf.Should().Contain("50\r\n270\r\n");
        dxf.Should().Contain("40\r\n3.58\r\n");
    }

    // ---------------------------------------------------------------- invariant 9 (FsCheck)

    [Property(MaxTest = 200)]
    public Property Invariant9_structure_is_valid_for_arbitrary_unicode_texts_and_deterministic(string text, string layer, PositiveInt seed)
    {
        var x = (seed.Get % 400) + 0.5;
        var d = Drawing(420, 297,
            new DrawText(layer ?? "", 0xFF123456, 0, DashStyle.Solid, new Point2(x, 30.25), text ?? "", 3.5, seed.Get % 360, TextAnchor.BottomLeft, false),
            new DrawLine(layer ?? "", 0xFF000000, 0.35, DashStyle.Dash, new Point2(-5, -5), new Point2(x, 400)),
            new DrawCircle("VC_JUNCTION", 0xFF000000, 0, DashStyle.Solid, new Point2(x, 10), 1, true));
        var a = Dxf(d);
        var b = Dxf(d);
        if (a != b) return false.ToProperty().Label("non déterministe");
        var lines = a.Split("\r\n");
        if (lines.Length % 2 != 1) return false.ToProperty().Label("nombre de lignes impair");
        var pairs = new List<(int, string)>();
        for (int i = 0; i < lines.Length - 1; i += 2)
        {
            if (!int.TryParse(lines[i], out var c)) return false.ToProperty().Label($"code illisible : {lines[i]}");
            if (lines[i + 1].Any(char.IsControl)) return false.ToProperty().Label("contrôle dans une valeur");
            pairs.Add((c, lines[i + 1]));
        }
        var declared = new HashSet<string>();
        bool inLayerTable = false;
        for (int i = 0; i < pairs.Count; i++)
        {
            if (pairs[i] == (2, "LAYER")) inLayerTable = true;
            if (pairs[i] == (0, "ENDTAB")) inLayerTable = false;
            if (inLayerTable && pairs[i] == (0, "LAYER") && pairs[i + 1].Item1 == 2) declared.Add(pairs[i + 1].Item2);
        }
        var used = pairs.Where(p => p.Item1 == 8).Select(p => p.Item2);
        if (used.Any(u => u != "0" && !declared.Contains(u))) return false.ToProperty().Label("calque utilisé non déclaré");
        return (pairs[^1] == (0, "EOF")).ToProperty();
    }

    [Fact]
    public void Invariant9_extent_encloses_every_coordinate()
    {
        var d = G5();
        var pairs = Pairs(Dxf(d));
        double Get(string name, int code) => double.Parse(pairs.SkipWhile(p => p.Value != name).Skip(1).First(p => p.Code == code).Value, System.Globalization.CultureInfo.InvariantCulture);
        double minX = Get("$EXTMIN", 10), minY = Get("$EXTMIN", 20), maxX = Get("$EXTMAX", 10), maxY = Get("$EXTMAX", 20);
        var ents = pairs.SkipWhile(p => p.Value != "ENTITIES").ToList();
        foreach (var (code, value) in ents.Where(p => p.Code is 10 or 11 or 12 or 13))
            double.Parse(value, System.Globalization.CultureInfo.InvariantCulture).Should().BeInRange(minX, maxX);
        foreach (var (code, value) in ents.Where(p => p.Code is 20 or 21 or 22 or 23))
            double.Parse(value, System.Globalization.CultureInfo.InvariantCulture).Should().BeInRange(minY, maxY);
    }

    [Fact]
    public void Perf_worst_case_p1_sized_folio_writes_in_under_two_seconds()
    {
        var rnd = new System.Random(1);
        var items = new List<DrawItem>();
        for (int i = 0; i < 20_000; i++)
            items.Add(new DrawLine("0", 0xFF1F2FBF, 0.4, DashStyle.Solid, new Point2(rnd.NextDouble() * 400, rnd.NextDouble() * 280), new Point2(rnd.NextDouble() * 400, rnd.NextDouble() * 280)));
        for (int i = 0; i < 5_000; i++)
        {
            items.Add(new DrawPolyline("0", 0xFF000000, 0.35, DashStyle.Solid, ValueList.Of(new Point2(i % 400, 5), new Point2(i % 400 + 5, 5), new Point2(i % 400 + 5, 15)), true, false));
            items.Add(new DrawText("0", 0xFF000000, 0, DashStyle.Solid, new Point2(i % 400, 20), "K" + i, 3, 0, TextAnchor.BottomRight, true));
        }
        var d = Drawing(420, 297, items.ToArray());
        Dxf(d);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        Dxf(d);
        sw.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(2));
    }
}
