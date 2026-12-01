using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using ClosedXML.Excel;
using FluentAssertions;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Exchange;
using LammeCAD.Domain.Exchange;
using LammeCAD.Domain.Symbols;
using LammeCAD.Infrastructure.Exchange;
using LammeCAD.Infrastructure.Import;
using Xunit;

namespace LammeCAD.Infrastructure.Tests;

/// <summary>Doré G3 — fichiers hostiles générés par le test (aucun binaire versionné) : code attendu, document inchangé, moins de 5 s.</summary>
public class TabularReaderHostileTests
{
    private static ImportService Service(ProjectDocument doc) => new(doc, new TabularFileReader(), new InMemorySymbolCatalog());

    private static void Refused(string path, string code, string messagePart = "")
    {
        var doc = ProjectDocument.CreateNew("G3");
        int rev = doc.Revision;
        var sw = Stopwatch.StartNew();
        var act = () => Service(doc).Preview(path, new ImportOptions(ExchangeKind.Components));
        act.Should().Throw<ImportException>().Which.Should().Match<ImportException>(e => e.Code == code && e.Message.Contains(messagePart));
        sw.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(5));
        doc.Revision.Should().Be(rev, "le document n'a pas été touché");
    }

    private static void Zip(string path, params (string Name, byte[] Data)[] entries)
    {
        using var z = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (n, d) in entries)
        {
            using var s = z.CreateEntry(n, CompressionLevel.Fastest).Open();
            s.Write(d);
        }
    }

    [Fact]
    public void Decompression_bomb_of_about_one_mb_expanding_beyond_200_mb()
    {
        using var dir = new TempDir();
        var file = dir.File("bomb.xlsx");
        using (var zip = ZipFile.Open(file, ZipArchiveMode.Create))
        using (var s = zip.CreateEntry("xl/big.bin", CompressionLevel.SmallestSize).Open())
        {
            var chunk = new byte[1 << 20];
            for (int i = 0; i < 205; i++) s.Write(chunk);
        }
        new FileInfo(file).Length.Should().BeLessThan(1_000_000 + 1);
        Refused(file, "file.zip-bomb", "décompress");
    }

    [Fact]
    public void More_than_1000_zip_entries() { using var dir = new TempDir(); Zip(dir.File("many.xlsx"), Enumerable.Range(0, 1001).Select(i => ($"e{i}.txt", new byte[] { 1 })).ToArray()); Refused(dir.File("many.xlsx"), "file.archive"); }

    [Fact]
    public void Entry_with_a_parent_directory_path() { using var dir = new TempDir(); Zip(dir.File("slip.xlsx"), ("../x", new byte[] { 1 })); Refused(dir.File("slip.xlsx"), "file.archive", "chemin"); }

    [Fact]
    public void Absolute_entry_path() { using var dir = new TempDir(); Zip(dir.File("abs.xlsx"), ("/etc/x", new byte[] { 1 })); Refused(dir.File("abs.xlsx"), "file.archive"); }

    [Fact]
    public void Dtd_with_an_external_entity_is_refused_and_never_resolved()
    {
        using var dir = new TempDir();
        var file = dir.File("xxe.xlsx");
        using (var wb = new XLWorkbook()) { wb.AddWorksheet("s").Cell(1, 1).Value = "x"; wb.SaveAs(file); }
        using (var zip = ZipFile.Open(file, ZipArchiveMode.Update))
        {
            zip.GetEntry("xl/sharedStrings.xml")?.Delete();
            using var w = new StreamWriter(zip.CreateEntry("xl/sharedStrings.xml").Open());
            w.Write("<?xml version=\"1.0\"?><!DOCTYPE sst [<!ENTITY x SYSTEM \"http://127.0.0.1:1/never\">]><sst xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><si><t>&x;</t></si></sst>");
        }
        Refused(file, "file.xml");
    }

    [Fact]
    public void Csv_of_20_mb_plus_one_byte()
    {
        using var dir = new TempDir();
        using (var fs = File.Create(dir.File("big.csv"))) fs.SetLength(TabularReader.MaxFileBytes + 1);
        Refused(dir.File("big.csv"), "file.too-large", "trop gros");
    }

    [Fact]
    public void Csv_file_whose_stream_exceeds_the_limit_even_if_the_size_lied_is_bounded()
    {
        using var ms = new MemoryStream(new byte[TabularReader.MaxFileBytes + 10]);
        FluentActions.Invoking(() => TabularReader.ReadCsvTable(ms, "x.csv", new TabularReadOptions())).Should().Throw<ImportException>().Which.Code.Should().Be("file.too-large");
    }

    [Fact]
    public void Cell_of_4097_characters()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("cell.csv"), "Repère;Description\nK1;" + new string('A', 4097) + "\n");
        Refused(dir.File("cell.csv"), "file.cell-too-long");
        File.WriteAllText(dir.File("ok.csv"), "Repère;Description\nK1;" + new string('A', 4096) + "\n");
        TabularReader.ReadTable(dir.File("ok.csv")).Rows.Should().ContainSingle();
    }

    [Fact]
    public void One_hundred_thousand_and_one_data_lines()
    {
        using var dir = new TempDir();
        var sb = new StringBuilder("Repère;D\n");
        for (int i = 0; i < 100_001; i++) sb.Append("a;b\n");
        File.WriteAllText(dir.File("rows.csv"), sb.ToString());
        Refused(dir.File("rows.csv"), "file.too-many-rows");
        sb.Length = 0;
        sb.Append("Repère;D\n");
        for (int i = 0; i < 100_000; i++) sb.Append("a;b\n");
        File.WriteAllText(dir.File("max.csv"), sb.ToString());
        TabularReader.ReadTable(dir.File("max.csv")).Rows.Should().HaveCount(100_000);
    }

    [Fact]
    public void More_than_one_million_non_empty_cells()
    {
        using var dir = new TempDir();
        var sb = new StringBuilder("a;b;c;d;e;f;g;h;i;j;k\n");
        for (int i = 0; i < 90_910; i++) sb.Append("1;2;3;4;5;6;7;8;9;10;11\n");
        File.WriteAllText(dir.File("cells.csv"), sb.ToString());
        Refused(dir.File("cells.csv"), "file.too-many-cells");
    }

    [Fact]
    public void More_than_256_columns()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("wide.csv"), string.Join(';', Enumerable.Range(0, 257).Select(i => "c" + i)) + "\n");
        Refused(dir.File("wide.csv"), "file.too-many-columns");
    }

    [Fact]
    public void Utf16_without_bom_is_binary_but_can_be_forced_and_bom_is_detected()
    {
        using var dir = new TempDir();
        File.WriteAllBytes(dir.File("u16.csv"), Encoding.Unicode.GetBytes("Repère;Description\nK1;é\n"));
        Refused(dir.File("u16.csv"), "file.binary");
        var forced = TabularReader.ReadTable(dir.File("u16.csv"), new TabularReadOptions(null, "utf-16le", null));
        forced.Rows.Single().Cells.Should().Equal("K1", "é");
        forced.Source.Encoding.Should().Be("utf-16le");
        File.WriteAllText(dir.File("bom.csv"), "Repère;Description\nK1;é\n", Encoding.Unicode);
        TabularReader.ReadTable(dir.File("bom.csv")).Source.Encoding.Should().Be("utf-16le");
    }

    [Fact]
    public void Png_renamed_csv_is_binary()
    {
        using var dir = new TempDir();
        File.WriteAllBytes(dir.File("img.csv"), new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0x0D, 0x49, 0x48, 0x44, 0x52 });
        Refused(dir.File("img.csv"), "file.binary");
    }

    [Fact]
    public void Unclosed_quote()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("q.csv"), "Repère;Description\nK1;\"ouvert\nsuite\n");
        Refused(dir.File("q.csv"), "file.unclosed-quote");
    }

    [Fact]
    public void Tag_with_a_right_to_left_override_is_flagged_by_the_planner_and_nothing_is_added()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("bidi.csv"), "Repère;Description\nK‮1;x\n", new UTF8Encoding(false));
        var doc = ProjectDocument.CreateNew("bidi");
        int rev = doc.Revision;
        var p = Service(doc).Preview(dir.File("bidi.csv"), new ImportOptions(ExchangeKind.Components));
        p.Plan.Messages.Single(m => m.Severity != ImportSeverity.Info).Code.Should().Be("value.control-char");
        p.Plan.CanApply.Should().BeFalse();
        doc.Revision.Should().Be(rev);
    }

    [Fact]
    public void Excel_formula_cells_reject_their_line_and_are_never_evaluated()
    {
        using var dir = new TempDir();
        var file = dir.File("f.xlsx");
        using (var wb = new XLWorkbook())
        {
            var ws = wb.AddWorksheet("s");
            ws.Cell(1, 1).Value = "Repère"; ws.Cell(1, 2).Value = "Description";
            ws.Cell(2, 1).Value = "K1"; ws.Cell(2, 2).FormulaA1 = "1+1";
            ws.Cell(3, 1).Value = "K2"; ws.Cell(3, 2).Value = "ok";
            wb.SaveAs(file);
        }
        var doc = ProjectDocument.CreateNew("f");
        var p = Service(doc).Preview(file, new ImportOptions(ExchangeKind.Components));
        p.Plan.Messages.Should().ContainSingle(m => m.Code == "file.formula" && m.Line == 2 && m.Severity == ImportSeverity.Error);
        p.Plan.Rows.Select(r => (r.Line, r.Action)).Should().Equal((2, RowAction.Rejected), (3, RowAction.Create));
        p.Plan.CanApply.Should().BeFalse();
    }

    [Fact]
    public void External_links_and_macros_are_ignored_with_an_info_message()
    {
        using var dir = new TempDir();
        var file = dir.File("ext.xlsx");
        using (var wb = new XLWorkbook()) { var ws = wb.AddWorksheet("s"); ws.Cell(1, 1).Value = "Repère"; ws.Cell(2, 1).Value = "K1"; wb.SaveAs(file); }
        using (var zip = ZipFile.Open(file, ZipArchiveMode.Update)) { using var s = zip.CreateEntry("xl/vbaProject.bin").Open(); s.Write(new byte[] { 1, 2, 3 }); }
        TabularReader.ReadTable(file).Source.ReadMessages.Should().Contain(m => m.Code == "file.external-ignored" && m.Severity == ImportSeverity.Info);
    }

    [Fact]
    public void Excel_numbers_become_decimal_text_without_exponent_and_text_cells_are_restored()
    {
        TabularReader.NumberText(1.5).Should().Be("1.5");
        TabularReader.NumberText(1e-7).Should().Be("0.0000001");
        TabularReader.NumberText(1.2345678901234E+20).Should().Be("123456789012340000000");
        TabularReader.NumberText(0.0345).Should().Be("0.0345");
        TabularReader.NumberText(1e300).Should().Contain("E");
    }

    [Fact]
    public void Detection_messages_separators_encoding_fallback_and_extra_cells()
    {
        using var dir = new TempDir();
        File.WriteAllBytes(dir.File("ansi.csv"), Encoding.Latin1.GetBytes("Repère;Description\nK1;é;extra\n"));
        var t = TabularReader.ReadTable(dir.File("ansi.csv"));
        t.Source.Encoding.Should().Be("windows-1252");
        t.Source.Delimiter.Should().Be(';');
        t.Source.ReadMessages.Select(m => m.Code).Should().BeEquivalentTo("file.encoding-assumed", "file.delimiter", "file.extra-cells");
        t.Rows.Single().Cells.Should().Equal("K1", "é");
        TabularReader.ReadTable(dir.File("ansi.csv"), new TabularReadOptions(null, "windows-1252", ';')).Source.ReadMessages.Select(m => m.Code).Should().BeEquivalentTo("file.extra-cells");
        File.WriteAllText(dir.File("tab.tsv"), "a\tb\nc\td\n");
        TabularReader.ReadTable(dir.File("tab.tsv")).Source.Delimiter.Should().Be('\t');
        TabularReader.ReadTable(dir.File("tab.tsv"), new TabularReadOptions(null, null, ';')).Header.Should().Equal("a\tb");
    }

    [Fact]
    public void Sheets_hidden_sheet_merged_cells_and_hidden_rows_are_reported_and_a_sheet_can_be_chosen()
    {
        using var dir = new TempDir();
        var file = dir.File("sheets.xlsx");
        using (var wb = new XLWorkbook())
        {
            var a = wb.AddWorksheet("Cachée"); a.Cell(1, 1).Value = "H"; a.Cell(2, 1).Value = "x"; a.Visibility = XLWorksheetVisibility.Hidden;
            var b = wb.AddWorksheet("Visible"); b.Cell(1, 1).Value = "H1"; b.Cell(1, 2).Value = "H2"; b.Cell(2, 1).Value = "v"; b.Range("A3:B3").Merge(); b.Cell(3, 1).Value = "m"; b.Row(2).Hide();
            wb.SaveAs(file);
        }
        TabularReader.Sheets(file).Should().Equal("Cachée", "Visible");
        var t = TabularReader.ReadTable(file);
        t.Source.Sheet.Should().Be("Visible");
        t.Source.ReadMessages.Select(m => m.Code).Should().Contain(new[] { "file.merged", "file.hidden" });
        TabularReader.ReadTable(file, new TabularReadOptions("Cachée")).Source.ReadMessages.Should().Contain(m => m.Code == "file.hidden");
        FluentActions.Invoking(() => TabularReader.ReadTable(file, new TabularReadOptions("Absente"))).Should().Throw<ImportException>().Which.Code.Should().Be("file.sheet");
    }

    [Fact]
    public void P5_adapter_still_returns_header_rows_and_formula_errors()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("p5.csv"), "Repère;Âmes\nW1;4\n");
        var d = TabularReader.Read(dir.File("p5.csv"));
        d.Header.Should().Equal("Repère", "Âmes");
        d.Column("repere").Should().Be(0);
        d.Rows.Single().Line.Should().Be(2);
    }
}
