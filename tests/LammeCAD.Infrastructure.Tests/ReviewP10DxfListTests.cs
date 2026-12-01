using FluentAssertions;
using LammeCAD.Application.Exchange;
using LammeCAD.Domain;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Reports;
using LammeCAD.Domain.Symbols;
using LammeCAD.Infrastructure.Export;
using Xunit;

namespace LammeCAD.Infrastructure.Tests;

/// <summary>Non-régressions de la revue P10 (M2, mineurs 6, 7, 8, 9, 11).</summary>
public class ReviewP10DxfListTests
{
    private static FolioDrawing Drawing(params DrawItem[] items) => new(EntityId.New(), 100, 100, items.ToValueList());

    private static List<(int Code, string Value)> Pairs(string dxf)
    {
        var lines = dxf.Split("\r\n");
        var pairs = new List<(int, string)>();
        for (int i = 0; i + 1 < lines.Length; i += 2) pairs.Add((int.Parse(lines[i]), lines[i + 1]));
        return pairs;
    }

    private static string Dxf(FolioDrawing d, out DxfReport report)
    {
        var sw = new StringWriter();
        report = DxfExport.Write(d, sw, new DxfOptions());
        return sw.ToString();
    }

    [Theory]
    [InlineData(1.0)]
    [InlineData(2.5)]
    public void M2_filled_junction_is_a_full_disc_width_equals_radius_and_vertices_at_half_radius(double radius)
    {
        var d = Drawing(new DrawCircle("VC_JUNCTION", 0xFF000000, 0, DashStyle.Solid, new Point2(10, 10), radius, true));
        var pairs = Pairs(Dxf(d, out _));
        int i = pairs.FindIndex(p => p == (0, "POLYLINE"));
        var poly = pairs.Skip(i).TakeWhile(p => p != (0, "SEQEND")).ToList();
        var w0 = double.Parse(poly.Single(p => p.Code == 40).Value, System.Globalization.CultureInfo.InvariantCulture);
        var w1 = double.Parse(poly.Single(p => p.Code == 41).Value, System.Globalization.CultureInfo.InvariantCulture);
        w0.Should().Be(radius, "la largeur de trait vaut le rayon R");
        w1.Should().Be(radius);
        var xs = poly.Where(p => p.Code == 10).Skip(1).Select(p => double.Parse(p.Value, System.Globalization.CultureInfo.InvariantCulture)).ToList();
        xs.Should().Equal(10 - (radius / 2), 10 + (radius / 2));
        // couverture : (rayon de tracé ± demi-largeur) = [0, R]
        (radius / 2 - w0 / 2).Should().Be(0);
        (radius / 2 + w0 / 2).Should().Be(radius);
    }

    [Fact]
    public void M8_text_beyond_bmp_is_one_question_mark_and_noted_and_long_text_is_truncated_with_a_note()
    {
        DxfExport.Escape("a\U0001F600b").Should().Be("a?b");
        DxfExport.Escape("a\U0001F600b").Should().NotContain("\\U+D8");
        var d = Drawing(
            new DrawText("0", 0xFF000000, 0, DashStyle.Solid, new Point2(5, 5), "x\U0001F600y", 3, 0, TextAnchor.BottomLeft, false),
            new DrawText("0", 0xFF000000, 0, DashStyle.Solid, new Point2(5, 9), new string('a', 300), 3, 0, TextAnchor.BottomLeft, false));
        var dxf = Dxf(d, out var report);
        report.Notes.Should().Contain(n => n.Contains("tronqué")).And.Contain(n => n.Contains("« ? »"));
        var texts = Pairs(dxf).Where(p => p.Code == 1 && p.Value != "AC1009").Select(p => p.Value).ToList();
        texts.Should().Contain("x?y");
        texts.Should().Contain(new string('a', DxfExport.MaxValueChars));
    }

    [Fact]
    public void M8_short_ascii_text_produces_no_loss_note()
    {
        Dxf(Drawing(new DrawText("0", 0xFF000000, 0, DashStyle.Solid, new Point2(5, 5), "ok", 3, 0, TextAnchor.BottomLeft, false)), out var report);
        report.Notes.Should().NotContain(n => n.Contains("tronqué") || n.Contains("« ? »"));
    }

    [Fact]
    public void M9_user_layer_named_like_a_system_layer_is_not_merged_with_it()
    {
        var f = new Folio { Id = EntityId.New(), Name = "F", Number = 1 };
        var es = new List<Entity>
        {
            new ProjectInfo { Id = EntityId.New() }, f,
            new GraphicShape { Id = EntityId.New(), FolioId = f.Id, Kind = ShapeKind.Line, Points = ValueList.Of(new Point2(20, 20), new Point2(40, 20)), Layer = "VC_FRAME" },
            new GraphicShape { Id = EntityId.New(), FolioId = f.Id, Kind = ShapeKind.Line, Points = ValueList.Of(new Point2(20, 30), new Point2(40, 30)), Layer = "VC_JUNCTION" },
        };
        var built = FolioDrawingBuilder.Build(f, es, new InMemorySymbolCatalog(Array.Empty<SymbolDefinition>()), new DrawingInputs(null, null, null, 1, TitleBlocks.Standard));
        var pairs = Pairs(Dxf(built, out _));
        var layerTable = new List<string>();
        for (int i = 0; i < pairs.Count - 1; i++) if (pairs[i] == (0, "LAYER")) layerTable.Add(pairs[i + 1].Value);
        layerTable.Should().Contain("VC_FRAME").And.Contain("U_UTILISATEUR_VC_FRAME").And.Contain("U_UTILISATEUR_VC_JUNCTION");
        // la ligne utilisateur (Y papier 20 → hauteur − 20) est sur le calque utilisateur, pas sur le cadre
        int idx = pairs.FindIndex(p => p == (0, "LINE") ) ;
        var users = new List<string>();
        for (int i = 0; i < pairs.Count - 7; i++)
            if (pairs[i] == (0, "LINE") && pairs[i + 3].Code == 10 && pairs[i + 3].Value == "20" && pairs[i + 4].Value == DxfExport.Num(built.Height - 20)) users.Add(pairs[i + 1].Value);
        idx.Should().BeGreaterThanOrEqualTo(0);
        users.Should().Equal("U_UTILISATEUR_VC_FRAME");
    }

    private static ReportTable TerminalTable(int order, string number)
    {
        var x1 = new TerminalStrip { Id = EntityId.New(), Tag = "X1" };
        var es = new List<Entity> { new ProjectInfo { Id = EntityId.New() }, x1, new Terminal { Id = EntityId.New(), StripId = x1.Id, Number = number, Order = order } };
        return LammeCAD.Domain.Exchange.ExchangeTables.Build(LammeCAD.Domain.Exchange.ExchangeKind.Terminals, es, null, null);
    }

    [Fact]
    public void M7_negative_numbers_are_not_prefixed_in_csv_but_dangerous_text_is()
    {
        var csv = ListWorkbookExport.ToCsv(TerminalTable(-5, "-5"));
        var data = csv.Split("\r\n")[1].Split(';');
        data.Should().Contain("-5", "le nombre (Ordre) reste un nombre");
        data.Should().Contain("'-5", "le texte « -5 » (Numéro) est neutralisé");
        data.Count(c => c == "-5").Should().Be(1);
    }

    [Fact]
    public void M6_atomic_writers_write_complete_content_and_leave_no_temporary_file()
    {
        using var dir = new TempDir();
        var path = dir.File("a.bin");
        new LammeCAD.Infrastructure.Exchange.AtomicFileWriter().Write(path, s => s.Write(new byte[] { 1, 2, 3 }), overwrite: false);
        File.ReadAllBytes(path).Should().Equal(1, 2, 3);
        TableExport.AtomicWrite(dir.File("b.txt"), tmp => File.WriteAllText(tmp, "x"));
        File.ReadAllText(dir.File("b.txt")).Should().Be("x");
        Directory.GetFiles(dir.Path).Select(Path.GetFileName).Should().BeEquivalentTo(new[] { "a.bin", "b.txt" });
    }

    [Fact]
    public void M11_dxf_write_file_does_not_replace_an_existing_file_by_default()
    {
        using var dir = new TempDir();
        var path = dir.File("x.dxf");
        File.WriteAllText(path, "ancien");
        FluentActions.Invoking(() => DxfExport.WriteFile(Drawing(), path, new DxfOptions())).Should().Throw<IOException>();
        File.ReadAllText(path).Should().Be("ancien");
        DxfExport.WriteFile(Drawing(), path, new DxfOptions(), overwrite: true);
        File.ReadAllText(path).Should().NotBe("ancien");
    }
}
