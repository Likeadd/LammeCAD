using LammeCAD.Domain.Exchange;
using System.IO.Compression;
using System.Text;
using ClosedXML.Excel;
using FluentAssertions;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Plc;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Symbols;
using LammeCAD.Domain.Terminals;
using LammeCAD.Infrastructure.Export;
using LammeCAD.Infrastructure.Import;
using Xunit;

namespace LammeCAD.Infrastructure.Tests;

public sealed class ExportImportTests
{
    private static readonly string[] Comments =
    [
        "Départ moteur « M1 »", "a;b", "dit \"oui\"", "ligne1\nligne2", "=1+1", "+cmd", "-2+3", "@SUM(A1)", "'déjà", "'=littéral", "  espaces  ",
    ];

    /// <summary>Automate A1 avec une carte 8 DI, adresses calculées par le moteur, signaux/commentaires posés.</summary>
    private static List<Entity> Plc(bool withText)
    {
        var plc = new PlcDevice { Id = EntityId.New(), Tag = "A1" };
        var tpl = new PlcModuleTemplate { Key = "t", Blocks = ValueList.Of(new IoBlock(IoType.DI, 11)) };
        var (module, points) = tpl.Instantiate(plc.Id, 0, 1);
        var all = new List<Entity> { plc, module };
        all.AddRange(points);
        var planned = PlcAddressing.Plan(all).ApplyTo(all).ToList();
        if (!withText) return planned;
        int i = 0;
        return planned.Select(e => e is IoPoint p ? p with { Signal = $"S{i}", Comment = Comments[i++] } : e).ToList();
    }

    private static IoTable Table(IEnumerable<Entity> e) => IoTable.Build(e, new InMemorySymbolCatalog(), PotentialResult.Empty);

    private static void AssertRoundTrip(TabularData data, List<Entity> bare, List<Entity> filled)
    {
        data.Errors.Should().BeEmpty();
        var res = IoCommentImporter.Plan(data, bare);
        res.Errors.Should().BeEmpty();
        res.Changes.Should().HaveCount(11);
        foreach (var c in res.Changes)
        {
            var want = filled.OfType<IoPoint>().Single(p => p.Id == c.Original.Id);
            c.Updated.Signal.Should().Be(want.Signal);
            c.Updated.Comment.Should().Be(want.Comment.Trim());
        }
    }

    [Fact]
    public void Csv_round_trip_keeps_quotes_newlines_accents_and_formula_lookalikes()
    {
        using var dir = new TempDir();
        var filled = Plc(true);
        var bare = filled.Select(e => e is IoPoint p ? p with { Signal = "", Comment = "" } : e).ToList();
        var file = dir.File("io.csv");
        TableExport.WriteCsv(TableExport.FromIoTable(Table(filled)), file);

        var bytes = File.ReadAllBytes(file);
        bytes.Take(3).Should().Equal(0xEF, 0xBB, 0xBF);
        var text = Encoding.UTF8.GetString(bytes);
        text.Should().Contain("'=1+1").And.Contain("\"a;b\"").And.Contain("\"dit \"\"oui\"\"\"").And.Contain("\"ligne1\nligne2\"");
        text.Should().Contain("Automate;Carte;Adresse");

        AssertRoundTrip(TabularReader.Read(file), bare, filled);
    }

    [Fact]
    public void Excel_round_trip_and_formatting()
    {
        using var dir = new TempDir();
        var filled = Plc(true);
        var bare = filled.Select(e => e is IoPoint p ? p with { Signal = "", Comment = "" } : e).ToList();
        var file = dir.File("io.xlsx");
        TableExport.WriteExcel([TableExport.FromIoTable(Table(filled))], file);

        using (var wb = new XLWorkbook(file))
        {
            var ws = wb.Worksheet(1);
            ws.SheetView.SplitRow.Should().Be(1);
            ws.AutoFilter.IsEnabled.Should().BeTrue();
            ws.Cell(1, 1).Style.Font.Bold.Should().BeTrue();
            ws.CellsUsed().Should().OnlyContain(c => !c.HasFormula);
        }
        AssertRoundTrip(TabularReader.Read(file), bare, filled);
        Directory.GetFiles(dir.Path).Should().ContainSingle();
    }

    [Theory]
    [InlineData("=1+1", "'=1+1")]
    [InlineData("+1", "'+1")]
    [InlineData("-1", "'-1")]
    [InlineData("@x", "'@x")]
    [InlineData("'=x", "''=x")]
    [InlineData("＝1", "'＝1")]
    [InlineData(" =1", "' =1")]
    [InlineData("abc", "abc")]
    [InlineData("", "")]
    public void Sanitize_prefixes_formula_starters(string input, string expected) => TableExport.Sanitize(input).Should().Be(expected);

    [Fact]
    public void Connection_report_exports_one_sheet_per_strip_and_cable()
    {
        var strip = new TerminalStrip { Id = EntityId.New(), Tag = "X1" };
        var t1 = new Terminal { Id = EntityId.New(), StripId = strip.Id, Number = "1" };
        var t2 = new Terminal { Id = EntityId.New(), StripId = strip.Id, Number = "2", Reserved = true };
        var cable = new Cable { Id = EntityId.New(), Tag = "W1", CoreCount = 2, CrossSection = 1.5 };
        var cores = new[] { "BU", "BN" }.Select((c, i) => new CableCore { Id = EntityId.New(), CableId = cable.Id, Index = i + 1, Color = c });
        var entities = new List<Entity> { strip, t1, t2, cable };
        entities.AddRange(cores);
        var report = ConnectionLists.Build(entities, new InMemorySymbolCatalog(), PotentialResult.Empty);

        var sheets = TableExport.FromReport(report);
        sheets.Should().HaveCountGreaterOrEqualTo(2);
        sheets.Select(s => s.Name).Should().Contain(new[] { report.Strips[0].Title, report.Cables[0].Title });

        using var dir = new TempDir();
        var file = dir.File("cx.xlsx");
        TableExport.WriteExcel(sheets, file);
        using var wb = new XLWorkbook(file);
        wb.Worksheets.Count.Should().Be(sheets.Count);
        wb.Worksheets.Select(w => w.Name).Should().OnlyHaveUniqueItems();
        var cableSheet = TableExport.FromConnectionList(report.Cables[0]);
        cableSheet.Rows.Should().HaveCount(2);
        cableSheet.Rows.Select(r => r[8]).Should().Equal("BU", "BN");
        cableSheet.Rows[0][9].Should().Be("1.5"); // culture invariante
    }

    [Fact]
    public void Sheet_names_are_made_valid_and_unique()
    {
        var cols = new[] { "A" };
        var rows = new List<IReadOnlyList<string>>();
        var sheets = new[] { "a/b:c", "a/b:c", new string('x', 50), new string('x', 50), "" }.Select(n => new ExportSheet(n, cols, rows)).ToList();
        using var dir = new TempDir();
        TableExport.WriteExcel(sheets, dir.File("n.xlsx"));
        using var wb = new XLWorkbook(dir.File("n.xlsx"));
        wb.Worksheets.Count.Should().Be(5);
        wb.Worksheets.Should().OnlyContain(w => w.Name.Length <= 31);
    }

    // ------------------------------------------------------------------ fichiers hostiles / lecture

    [Fact]
    public void Excel_formula_cell_is_refused_not_evaluated()
    {
        using var dir = new TempDir();
        var file = dir.File("f.xlsx");
        using (var wb = new XLWorkbook())
        {
            var ws = wb.AddWorksheet("s");
            ws.Cell(1, 1).Value = "Adresse"; ws.Cell(1, 2).Value = "Commentaire";
            ws.Cell(2, 1).Value = "%IX0.0"; ws.Cell(2, 2).FormulaA1 = "1+1";
            ws.Cell(3, 1).Value = "%IX0.1"; ws.Cell(3, 2).Value = "ok";
            wb.SaveAs(file);
        }
        var data = TabularReader.Read(file);
        data.Errors.Should().ContainSingle().Which.Line.Should().Be(2);
        data.Rows.Should().ContainSingle().Which.Line.Should().Be(3);
    }

    [Fact]
    public void Zip_bomb_is_rejected()
    {
        using var dir = new TempDir();
        var file = dir.File("bomb.xlsx");
        using (var zip = ZipFile.Open(file, ZipArchiveMode.Create))
        using (var s = zip.CreateEntry("xl/big.bin", CompressionLevel.SmallestSize).Open())
        {
            var chunk = new byte[1 << 20];
            for (int i = 0; i < 250; i++) s.Write(chunk);
        }
        new FileInfo(file).Length.Should().BeLessThan(1_000_000);
        var act = () => TabularReader.Read(file);
        act.Should().Throw<ImportException>().WithMessage("*décompress*");
    }

    [Fact]
    public void Xml_entity_bomb_in_sheet_is_rejected_quickly()
    {
        using var dir = new TempDir();
        var file = dir.File("xml.xlsx");
        using (var wb = new XLWorkbook()) { wb.AddWorksheet("s").Cell(1, 1).Value = "x"; wb.SaveAs(file); }
        using (var zip = ZipFile.Open(file, ZipArchiveMode.Update))
        {
            zip.GetEntry("xl/worksheets/sheet1.xml")!.Delete();
            using var w = new StreamWriter(zip.CreateEntry("xl/worksheets/sheet1.xml").Open());
            w.Write("<?xml version=\"1.0\"?><!DOCTYPE l [<!ENTITY a \"aaaaaaaaaa\"><!ENTITY b \"&a;&a;&a;&a;&a;&a;&a;&a;&a;&a;\"><!ENTITY c \"&b;&b;&b;&b;&b;&b;&b;&b;&b;&b;\">]>"
                + "<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><sheetData><row r=\"1\"><c r=\"A1\" t=\"inlineStr\"><is><t>&c;</t></is></c></row></sheetData></worksheet>");
        }
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var act = () => TabularReader.Read(file);
        act.Should().Throw<ImportException>();
        sw.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public void Garbage_with_xlsx_extension_and_unknown_extension_and_missing_file_are_refused()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("a.xlsx"), "pas un zip");
        File.WriteAllText(dir.File("a.pdf"), "x");
        new[] { dir.File("a.xlsx"), dir.File("a.pdf"), dir.File("absent.csv") }
            .Select(p => (Action)(() => TabularReader.Read(p))).Should().OnlyContain(a => ThrowsImport(a));
    }

    private static bool ThrowsImport(Action a)
    {
        try { a(); return false; }
        catch (ImportException) { return true; }
    }

    [Fact]
    public void Oversized_file_is_refused()
    {
        using var dir = new TempDir();
        using (var fs = File.Create(dir.File("big.csv"))) fs.SetLength(TabularReader.MaxFileBytes + 1);
        var act = () => TabularReader.Read(dir.File("big.csv"));
        act.Should().Throw<ImportException>().WithMessage("*trop gros*");
    }

    [Fact]
    public void Too_many_rows_and_huge_cells_and_binary_and_open_quote_are_refused_with_line_numbers()
    {
        using var dir = new TempDir();
        var rows = new StringBuilder("Adresse;Signal\n");
        for (int i = 0; i < TabularReader.MaxRows + 2; i++) rows.Append("a;b\n");
        File.WriteAllText(dir.File("rows.csv"), rows.ToString());
        ((Action)(() => TabularReader.Read(dir.File("rows.csv")))).Should().Throw<ImportException>().WithMessage("*lignes*");

        File.WriteAllText(dir.File("cell.csv"), "Adresse;Signal\nx;y\nz;" + new string('A', 5000) + "\n");
        ((Action)(() => TabularReader.Read(dir.File("cell.csv")))).Should().Throw<ImportException>().Which.Line.Should().Be(3);

        File.WriteAllBytes(dir.File("bin.csv"), [0x41, 0x3B, 0x00, 0x01, 0x02]);
        ((Action)(() => TabularReader.Read(dir.File("bin.csv")))).Should().Throw<ImportException>();

        File.WriteAllText(dir.File("q.csv"), "Adresse;Signal\nx;\"ouvert\nsuite\n");
        ((Action)(() => TabularReader.Read(dir.File("q.csv")))).Should().Throw<ImportException>().Which.Line.Should().Be(2);

        File.WriteAllText(dir.File("empty.csv"), "\n\n");
        ((Action)(() => TabularReader.Read(dir.File("empty.csv")))).Should().Throw<ImportException>();
    }

    [Fact]
    public void Csv_encodings_and_delimiters_are_detected()
    {
        using var dir = new TempDir();
        const string csv = "Repère;Âmes\r\nW1;4\r\n";
        File.WriteAllText(dir.File("utf8.csv"), csv, new UTF8Encoding(false));
        File.WriteAllText(dir.File("bom.csv"), csv, new UTF8Encoding(true));
        File.WriteAllText(dir.File("u16.csv"), csv, Encoding.Unicode);
        File.WriteAllBytes(dir.File("ansi.csv"), Encoding.Latin1.GetBytes(csv));
        File.WriteAllText(dir.File("comma.csv"), csv.Replace(';', ','), new UTF8Encoding(false));
        File.WriteAllText(dir.File("tab.csv"), csv.Replace(';', '\t'), new UTF8Encoding(false));
        foreach (var n in new[] { "utf8", "bom", "u16", "ansi", "comma", "tab" })
        {
            var d = TabularReader.Read(dir.File(n + ".csv"));
            d.Header.Should().Equal("Repère", "Âmes");
            d.Rows.Should().ContainSingle().Which.Cells.Should().Equal("W1", "4");
            d.Column("repere").Should().Be(0);
            d.Column("AMES").Should().Be(1);
        }
    }

    // ------------------------------------------------------------------ import des E/S

    [Fact]
    public void Io_import_reports_bad_lines_and_proposes_changes_without_touching_entities()
    {
        var ents = Plc(false);
        var before = ents.OfType<IoPoint>().ToList();
        using var dir = new TempDir();
        File.WriteAllText(dir.File("i.csv"),
            "Adresse;Signal;Commentaire\n"
            + $"{before[0].Address};START;Marche\n"      // 2 ok
            + "%IX9.9;X;inconnue\n"                      // 3 inconnue
            + ";X;vide\n"                                // 4 vide
            + $"{before[0].Address.ToLowerInvariant()};DOUBLON;encore\n" // 5 doublon
            + $"{before[1].Address};;\n"                 // 6 rien à changer
            + $"{before[2].Address};{new string('s', 1001)};x\n", // 7 trop long
            new UTF8Encoding(false));
        var res = IoCommentImporter.Plan(TabularReader.Read(dir.File("i.csv")), ents);
        res.Changes.Should().ContainSingle().Which.Updated.Should().Match<IoPoint>(p => p.Signal == "START" && p.Comment == "Marche");
        res.Errors.Select(e => e.Line).Should().Equal(3, 4, 5, 7);
        ents.OfType<IoPoint>().Should().Equal(before);
    }

    [Fact]
    public void Io_import_requires_columns_and_disambiguates_plcs()
    {
        var a = Plc(false);
        var b = Plc(false).Select(e => e is PlcDevice p ? p with { Tag = "A2" } : e).ToList();
        var all = a.Concat(b).ToList();
        var addr = a.OfType<IoPoint>().First().Address;
        var d = new TabularData(["Adresse", "Signal"], [new TabularRow(2, [addr, "S"])], []);
        IoCommentImporter.Plan(d, all).Errors.Should().ContainSingle().Which.Message.Should().Contain("ambiguë");
        var d2 = new TabularData(["Automate", "Adresse", "Signal"], [new TabularRow(2, ["A2", addr, "S"])], []);
        IoCommentImporter.Plan(d2, all).Changes.Should().ContainSingle();
        ((Action)(() => IoCommentImporter.Plan(new TabularData(["Signal"], [], []), all))).Should().Throw<ImportException>();
        ((Action)(() => IoCommentImporter.Plan(new TabularData(["Adresse"], [], []), all))).Should().Throw<ImportException>();
    }

    // ------------------------------------------------------------------ création en masse

    [Fact]
    public void Bulk_terminals_creates_levels_and_rejects_duplicates()
    {
        var x1 = new TerminalStrip { Id = EntityId.New(), Tag = "X1" };
        var x2 = new TerminalStrip { Id = EntityId.New(), Tag = "X2" };
        var old = new Terminal { Id = EntityId.New(), StripId = x1.Id, Number = "9", Order = 4 };
        var csv = new TabularData(["Numéro", "Niveau", "Pont", "Repère", "Type"],
        [
            new TabularRow(2, ["1", "", "P1", "X1", ""]),
            new TabularRow(3, ["2", "A", "P1", "X1", "Protective"]),
            new TabularRow(4, ["2", "B", "", "X1", ""]),          // 2e niveau
            new TabularRow(5, ["1", "", "", "X1", ""]),            // doublon
            new TabularRow(6, ["9", "", "", "X1", ""]),            // existe déjà
            new TabularRow(7, ["1", "", "", "X2", ""]),            // autre bornier : ok
            new TabularRow(8, ["3", "", "", "X3", ""]),            // bornier inconnu
            new TabularRow(9, ["", "", "", "X1", ""]),             // à numéroter
            new TabularRow(10, ["4", "", "", "X1", "Magique"]),    // type inconnu
        ], []);
        var res = BulkCreateImporter.Terminals(csv, [x1, x2, old]);
        res.Errors.Select(e => e.Line).Should().Equal(5, 6, 8, 10);
        res.Items.Should().HaveCount(4);
        res.Items[0].Should().Match<Terminal>(t => t.Number == "1" && t.Order == 5 && t.Levels[0].Bridge == "P1");
        res.Items[1].Should().Match<Terminal>(t => t.Kind == TerminalKind.Protective && t.Levels.Count == 2 && t.Levels[1].Name == "B");
        res.Items[2].StripId.Should().Be(x2.Id);
        res.Items[3].Number.Should().BeEmpty();
        res.Items.Select(t => t.Id).Should().OnlyHaveUniqueItems();
        // défaut sans colonne Repère
        var d = BulkCreateImporter.Terminals(new TabularData(["Numéro"], [new TabularRow(2, ["1"])], []), [x1], x1);
        d.Items.Should().ContainSingle().Which.StripId.Should().Be(x1.Id);
        BulkCreateImporter.Terminals(new TabularData(["Numéro"], [new TabularRow(2, ["1"])], []), [x1]).Errors.Should().ContainSingle();
    }

    [Fact]
    public void Bulk_cables_parses_colors_sections_and_reports_errors()
    {
        var existing = new Cable { Id = EntityId.New(), Tag = "W9" };
        var csv = new TabularData(["Repère", "Âmes", "Couleurs", "Section", "Type", "Longueur"],
        [
            new TabularRow(2, ["W1", "4", "gn/ye bn bk gy", "2,5", "H07RN-F", "12,5"]),
            new TabularRow(3, ["W2", "", "", "", "", ""]),
            new TabularRow(4, ["W3", "3", "vert", "1.5", "", ""]),
            new TabularRow(5, ["W1", "2", "", "", "", ""]),
            new TabularRow(6, ["W9", "2", "", "", "", ""]),
            new TabularRow(7, ["W4", "2", "BU", "", "", ""]),
            new TabularRow(8, ["W5", "2", "", "-1", "", ""]),
            new TabularRow(9, ["W6", "1001", "", "", "", ""]),
            new TabularRow(10, ["", "2", "", "", "", ""]),
            new TabularRow(11, ["W7", "2", "", "NaN", "", ""]),
            new TabularRow(12, ["W8", "", "BU BN", "", "", ""]),
        ], []);
        var res = BulkCreateImporter.Cables(csv, [existing]);
        res.Errors.Select(e => e.Line).Should().Equal(4, 5, 6, 7, 8, 9, 10, 11);
        res.Items.Select(i => i.Cable.Tag).Should().Equal("W1", "W2", "W8");
        var w1 = res.Items[0];
        w1.Cable.Should().Match<Cable>(c => c.CoreCount == 4 && c.CrossSection == 2.5 && c.HasProtectiveCore && c.Length == 12.5 && c.Type == "H07RN-F");
        w1.Cores.Select(c => c.Color).Should().Equal("GNYE", "BN", "BK", "GY");
        w1.Cores.Select(c => c.Index).Should().Equal(1, 2, 3, 4);
        w1.Cores.Should().OnlyContain(c => c.CableId == w1.Cable.Id);
        res.Items[1].Cores.Select(c => c.Color).Should().Equal("BK");
        res.Items[2].Cable.CoreCount.Should().Be(2);
    }

    [Fact]
    public void Bulk_import_from_excel_file_end_to_end()
    {
        using var dir = new TempDir();
        var file = dir.File("cables.xlsx");
        TableExport.WriteExcel([new ExportSheet("Câbles", ["Repère", "Âmes", "Couleurs", "Section"],
            [["W1", "3", "BU BN BK", "1,5"], ["=W2", "2", "", ""]])], file);
        var res = BulkCreateImporter.Cables(TabularReader.Read(file), []);
        res.Items.Should().HaveCount(2);
        res.Items[1].Cable.Tag.Should().Be("=W2"); // texte conservé, jamais évalué
    }
}
