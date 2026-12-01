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

/// <summary>Non-régressions de la revue P10, mineurs 1 à 5 (lecteur CSV/xlsx).</summary>
public class ReviewP10ReaderTests
{
    [Fact]
    public void M1_last_cell_of_4097_characters_without_final_newline_is_refused()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("tail.csv"), "Repère;Description\nK1;" + new string('a', 4097));
        FluentActions.Invoking(() => TabularReader.ReadTable(dir.File("tail.csv"))).Should().Throw<ImportException>().Which.Code.Should().Be("file.cell-too-long");
        File.WriteAllText(dir.File("ok.csv"), "Repère;Description\nK1;" + new string('a', 4096));
        TabularReader.ReadTable(dir.File("ok.csv")).Rows.Should().ContainSingle();
    }

    [Fact]
    public void M2_a_line_of_separators_is_refused_at_the_257th_cell_without_memory_amplification()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("wide.csv"), "Repère;Description\nK1;x\n" + new string(';', 5_000_000) + "\n");
        long before = GC.GetAllocatedBytesForCurrentThread();
        FluentActions.Invoking(() => TabularReader.ReadTable(dir.File("wide.csv"))).Should().Throw<ImportException>().Which.Code.Should().Be("file.too-many-columns");
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        allocated.Should().BeLessThan(200L * 1024 * 1024, "5 millions de séparateurs ne créent pas 5 millions de cellules");
    }

    [Fact]
    public void M5_excel_error_value_without_formula_rejects_its_line_only()
    {
        using var dir = new TempDir();
        var file = dir.File("err.xlsx");
        using (var wb = new XLWorkbook())
        {
            var ws = wb.AddWorksheet("s");
            ws.Cell(1, 1).Value = "Repère"; ws.Cell(1, 2).Value = "Description";
            ws.Cell(2, 1).Value = "K1"; ws.Cell(2, 2).Value = XLError.NoValueAvailable;
            ws.Cell(3, 1).Value = "K2"; ws.Cell(3, 2).Value = "ok";
            wb.SaveAs(file);
        }
        var doc = ProjectDocument.CreateNew("e");
        var p = new ImportService(doc, new TabularFileReader(), new InMemorySymbolCatalog()).Preview(file, new ImportOptions(ExchangeKind.Components));
        p.Plan.Messages.Should().ContainSingle(m => m.Code == "file.error-value" && m.Line == 2 && m.Severity == ImportSeverity.Error);
        p.Plan.Rows.Select(r => (r.Line, r.Action)).Should().Equal((2, RowAction.Rejected), (3, RowAction.Create));
    }

    private static string XlsxWithSharedStrings(string dir, string name, string xml)
    {
        var file = Path.Combine(dir, name);
        using (var wb = new XLWorkbook()) { wb.AddWorksheet("s").Cell(1, 1).Value = "x"; wb.SaveAs(file); }
        using var zip = ZipFile.Open(file, ZipArchiveMode.Update);
        zip.GetEntry("xl/sharedStrings.xml")?.Delete();
        using var w = new StreamWriter(zip.CreateEntry("xl/sharedStrings.xml").Open(), new UTF8Encoding(false));
        w.Write(xml);
        return file;
    }

    private const string Doctype = "<!DOCTYPE sst [<!ENTITY x SYSTEM \"http://127.0.0.1:1/never\">]>";
    private const string Sst = "<sst xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><si><t>&x;</t></si></sst>";

    [Fact]
    public void M4_dtd_hidden_behind_a_200_kb_comment_is_refused_by_the_archive_check_itself()
    {
        using var dir = new TempDir();
        var file = XlsxWithSharedStrings(dir.Path, "c.xlsx", "<?xml version=\"1.0\"?><!--" + new string('z', 200_000) + "-->" + Doctype + Sst);
        var ex = FluentActions.Invoking(() => TabularReader.ReadTable(file)).Should().Throw<ImportException>().Which;
        ex.Code.Should().Be("file.xml");
        ex.Message.Should().Contain("DTD", "refusé par le contrôle annoncé, pas seulement par la bibliothèque XML");
    }

    [Theory]
    [InlineData(81_900)]
    [InlineData(81_912)]
    [InlineData(81_916)]
    [InlineData(81_920)]
    [InlineData(163_836)]
    public void M4_dtd_straddling_a_block_boundary_is_seen(int pad)
    {
        using var dir = new TempDir();
        var head = "<?xml version=\"1.0\"?>";
        var file = XlsxWithSharedStrings(dir.Path, "b.xlsx", head + new string(' ', pad - head.Length) + Doctype + Sst);
        var ex = FluentActions.Invoking(() => TabularReader.ReadTable(file)).Should().Throw<ImportException>().Which;
        ex.Message.Should().Contain("DTD");
    }

    [Fact]
    public void M4_utf16_entity_declaration_is_seen()
    {
        using var dir = new TempDir();
        var file = Path.Combine(dir.Path, "u.xlsx");
        using (var wb = new XLWorkbook()) { wb.AddWorksheet("s").Cell(1, 1).Value = "x"; wb.SaveAs(file); }
        using (var zip = ZipFile.Open(file, ZipArchiveMode.Update))
        {
            zip.GetEntry("xl/sharedStrings.xml")?.Delete();
            using var s = zip.CreateEntry("xl/sharedStrings.xml").Open();
            s.Write(Encoding.Unicode.GetBytes("<?xml version=\"1.0\" encoding=\"utf-16\"?><sst>" + new string(' ', 50) + "<!ENTITY x \"y\"></sst>"));
        }
        FluentActions.Invoking(() => TabularReader.ReadTable(file)).Should().Throw<ImportException>().Which.Message.Should().Contain("DTD");
    }

    [Fact]
    public void M3_sheet_names_are_read_without_loading_the_workbook_and_keep_order_accents_and_entities()
    {
        using var dir = new TempDir();
        var file = dir.File("s.xlsx");
        using (var wb = new XLWorkbook())
        {
            wb.AddWorksheet("Équipements").Cell(1, 1).Value = "a";
            wb.AddWorksheet("R&D <1>").Cell(1, 1).Value = "b";
            wb.AddWorksheet("Câbles").Cell(1, 1).Value = "c";
            wb.SaveAs(file);
        }
        TabularReader.Sheets(file).Should().Equal("Équipements", "R&D <1>", "Câbles");
    }

    [Fact]
    public void M3_sheets_of_a_dtd_workbook_are_refused()
    {
        using var dir = new TempDir();
        var file = XlsxWithSharedStrings(dir.Path, "d.xlsx", "<?xml version=\"1.0\"?>" + Doctype + Sst);
        FluentActions.Invoking(() => TabularReader.Sheets(file)).Should().Throw<ImportException>().Which.Code.Should().Be("file.xml");
    }
}
