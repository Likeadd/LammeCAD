using System.Diagnostics;
using System.IO.Compression;
using System.Security;
using System.Text;
using ClosedXML.Excel;
using FluentAssertions;
using LammeCAD.Application.Exchange;
using LammeCAD.Domain;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Exchange;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Reports;
using LammeCAD.Domain.Symbols;
using LammeCAD.Infrastructure.Export;
using LammeCAD.Infrastructure.Import;
using Xunit;

namespace LammeCAD.Infrastructure.Tests;

/// <summary>Doré G4 : aller-retour exporter → réimporter avec de VRAIS fichiers .xlsx et .csv.</summary>
public class ListExportTests
{
    private static readonly InMemorySymbolCatalog Syms = new(new[]
    {
        new SymbolDefinition { Key = "k.coil", Role = SymbolRole.Coil, FunctionLetter = "K", ConnectionPoints = ValueList.Of(new ConnectionPoint { Id = "A1", Position = new Point2(0, -5) }) },
    });

    private static InMemoryArticleCatalog Catalog() => new(new[]
    {
        new Article { Reference = "CT-09", Designation = "Contacteur \"9 A\"; 3P", Price = 0.0345m, Weight = 0.25, Size = new Dimensions(45, 80.5, 60), Manufacturer = "Fabricant A", DatasheetUrl = "https://exemple.test/ct09" },
        new Article { Reference = "CAB-3G", Designation = "Câble", Unit = ArticleUnit.Meter, Price = 2.1m, Obsolete = true, Replacement = "CAB-3G2" },
    }, null, "EUR");

    private static List<Entity> Project()
    {
        var f = new Folio { Id = EntityId.New(), Number = 1, Name = "F1" };
        var k1 = new Component
        {
            Id = EntityId.New(), Tag = "K1", ArticleRef = "2*CT-09; CAB-3G",
            Attributes = ValueMap.Empty.With("description", "'abc").With("location", "+CAB1").With("Puissance", " =x").With("Note", "a;b\"c"),
        };
        var k2 = new Component { Id = EntityId.New(), Tag = "K2", Attributes = ValueMap.Empty.With("description", "=cmd|' /C calc'!A0") };
        var x1 = new TerminalStrip { Id = EntityId.New(), Tag = "X1" };
        var t1 = new Terminal { Id = EntityId.New(), StripId = x1.Id, Number = "1", Kind = TerminalKind.Fuse, Levels = ValueList.Of(new TerminalLevel { Name = "A" }, new TerminalLevel { Name = "B", Bridge = "P" }) };
        var t2 = new Terminal { Id = EntityId.New(), StripId = x1.Id, Number = "2", Order = 5, Reserved = true };
        var w1 = new Cable { Id = EntityId.New(), Tag = "W1", Reference = "CAB-3G", CoreCount = 3, CrossSection = 1.5, Length = 12.5, From = x1.Id, To = k1.Id, Type = "H07" };
        return new List<Entity>
        {
            new ProjectInfo { Id = EntityId.New() }, f, k1, k2, x1, t1, t2, w1,
            new CableCore { Id = EntityId.New(), CableId = w1.Id, Index = 1, Color = "BN" }, new CableCore { Id = EntityId.New(), CableId = w1.Id, Index = 2, Color = "BU" },
            new CableCore { Id = EntityId.New(), CableId = w1.Id, Index = 3, Color = "GNYE" },
            new SymbolInstance { Id = EntityId.New(), FolioId = f.Id, SymbolKey = "k.coil", ComponentId = k1.Id },
        };
    }

    private static IReadOnlyList<ReportTable> AllTables(List<Entity> es, IArticleCatalog cat) =>
        Enum.GetValues<ExchangeKind>().Select(k => ExchangeTables.Build(k, es, cat, Syms)).ToList();

    private static ImportPlan Plan(TabularTable t, ExchangeKind k, List<Entity> es, IArticleCatalog cat) =>
        k == ExchangeKind.Articles ? ImportPlanner.PlanArticles(t, new ImportOptions(k), cat) : ImportPlanner.Plan(t, new ImportOptions(k), es, cat, Syms);

    private static void AssertZeroChanges(ImportPlan p, ExchangeKind k)
    {
        p.Messages.Where(m => m.Severity == ImportSeverity.Error || (m.Severity == ImportSeverity.Warning && m.Code != "value.formula-like")).Should().BeEmpty($"{k}");
        p.Rows.Should().NotBeEmpty().And.OnlyContain(r => r.Action == RowAction.Unchanged, $"{k}");
        (p.Added.Count + p.Updated.Count + p.Removed.Count + p.ArticleUpserts.Count).Should().Be(0, $"{k}");
    }

    [Fact]
    public void G4_xlsx_round_trip_gives_zero_changes_for_every_nature_and_neutralizes_text()
    {
        using var dir = new TempDir();
        var es = Project();
        var cat = Catalog();
        var file = dir.File("listes.xlsx");
        new ListWorkbookExport().Write(file, AllTables(es, cat), ListFormat.Xlsx, false);

        using (var wb = new XLWorkbook(file))
        {
            wb.Worksheets.Select(w => w.Name).Should().Equal("Équipements", "Bornes", "Câbles", "Articles");
            foreach (var ws in wb.Worksheets) ws.CellsUsed().Should().OnlyContain(c => !c.HasFormula && !c.HasHyperlink);
        }
        foreach (var k in Enum.GetValues<ExchangeKind>())
        {
            var t = TabularReader.ReadTable(file, new TabularReadOptions(ExchangeSchema.SheetName(k)));
            AssertZeroChanges(Plan(t, k, es, cat), k);
        }
        // pas de feuille nommée : le service choisit la feuille de la nature
        TabularReader.Sheets(file).Should().HaveCount(4);
    }

    [Fact]
    public void G4_csv_round_trip_gives_zero_changes_one_file_per_nature()
    {
        using var dir = new TempDir();
        var es = Project();
        var cat = Catalog();
        var files = new ListWorkbookExport().Write(dir.File("listes.csv"), AllTables(es, cat), ListFormat.Csv, false);
        files.Should().HaveCount(4);
        files.Should().OnlyContain(f => File.Exists(f));
        File.ReadAllBytes(files[0]).Take(3).Should().Equal(0xEF, 0xBB, 0xBF);
        foreach (var (k, f) in Enum.GetValues<ExchangeKind>().Zip(files))
            AssertZeroChanges(Plan(TabularReader.ReadTable(f), k, es, cat), k);
    }

    [Fact]
    public void G4_one_modified_cell_gives_exactly_one_field_change_and_texts_survive()
    {
        using var dir = new TempDir();
        var es = Project();
        var cat = Catalog();
        var file = dir.File("listes.xlsx");
        new ListWorkbookExport().Write(file, AllTables(es, cat), ListFormat.Xlsx, false);
        using (var wb = new XLWorkbook(file))
        {
            var ws = wb.Worksheet("Câbles");
            int col = ws.Row(1).CellsUsed().Single(c => c.GetString() == "Longueur").Address.ColumnNumber;
            ws.Cell(2, col).Value = 13.25;
            wb.Save();
        }
        var t = TabularReader.ReadTable(file, new TabularReadOptions("Câbles"));
        var p = Plan(t, ExchangeKind.Cables, es, cat);
        p.Rows.SelectMany(r => r.Changes).Should().Equal(new FieldChange("length", "12.5", "13.25"));
        p.Updated.Should().ContainSingle();
        var after = Apply(es, p);
        ((Cable)after.Single(e => e is Cable)).Length.Should().Be(13.25);

        // texte « 'abc » et « ␠=x » identiques après aller-retour
        var k1 = (Component)es.First(e => e is Component { Tag: "K1" });
        var re = Plan(TabularReader.ReadTable(file, new TabularReadOptions("Équipements")), ExchangeKind.Components, es, cat);
        re.Rows.Should().OnlyContain(r => r.Action == RowAction.Unchanged);
        k1.Attributes["description"].Should().Be("'abc");

        // revue m11 : valeur IMPORTÉE (cellule lue puis Restore), pas l'entité d'origine : projet cible dont les valeurs diffèrent
        var target = es.Select(e => e.Id == k1.Id ? k1 with { Attributes = k1.Attributes.With("description", "zzz").With("Puissance", "autre") } : e).ToList();
        var imp = Plan(TabularReader.ReadTable(file, new TabularReadOptions("Équipements")), ExchangeKind.Components, target, cat);
        imp.CanApply.Should().BeTrue();
        var k1After = (Component)Apply(target, imp).Single(e => e.Id == k1.Id);
        k1After.Attributes["description"].Should().Be("'abc", "texte « 'abc » restauré à l'identique");
        k1After.Attributes["Puissance"].Should().Be("=x", "texte « ␠=x » : formule importée comme texte, espace de tête rogné par la règle de cellule");
    }

    private static List<Entity> Apply(List<Entity> es, ImportPlan p)
    {
        var map = es.ToDictionary(e => e.Id);
        foreach (var u in p.Updated) map[u.Before.Id] = u.After;
        foreach (var a in p.Added) map[a.Id] = a;
        return map.Values.ToList();
    }

    [Fact]
    public void G4_article_with_a_price_of_0_0345_is_reimported_identical_in_xlsx_and_csv()
    {
        using var dir = new TempDir();
        var es = Project();
        var cat = Catalog();
        var table = ExchangeTables.Build(ExchangeKind.Articles, es, cat, Syms);
        table.Rows.Single(r => r.Cells[0].Text == "CT-09").Cells[7].Should().Be(new ReportValue("0.0345", 0.0345m));
        new ListWorkbookExport().Write(dir.File("a.xlsx"), new[] { table }, ListFormat.Xlsx, false);
        new ListWorkbookExport().Write(dir.File("a.csv"), new[] { table }, ListFormat.Csv, false);
        foreach (var f in new[] { dir.File("a.xlsx"), dir.File("a.csv") })
        {
            var t = TabularReader.ReadTable(f);
            var p = ImportPlanner.PlanArticles(t, new ImportOptions(ExchangeKind.Articles), cat);
            p.Rows.Should().OnlyContain(r => r.Action == RowAction.Unchanged);
            p.ArticleUpserts.Should().BeEmpty();
        }
        using var wb = new XLWorkbook(dir.File("a.xlsx"));
        var priceCell = wb.Worksheet(1).Cell(2, 8);
        priceCell.Value.IsNumber.Should().BeTrue("nombre écrit comme nombre");
        priceCell.Style.NumberFormat.Format.Should().Be("0.00####");
    }

    [Fact]
    public void Dangerous_texts_are_prefixed_in_the_file_and_never_become_formulas()
    {
        using var dir = new TempDir();
        var es = Project();
        var file = dir.File("l.xlsx");
        new ListWorkbookExport().Write(file, new[] { ExchangeTables.Build(ExchangeKind.Components, es, null, Syms) }, ListFormat.Xlsx, false);
        using var wb = new XLWorkbook(file);
        var ws = wb.Worksheet(1);
        ws.CellsUsed().Should().OnlyContain(c => !c.HasFormula);
        var csv = ListWorkbookExport.ToCsv(ExchangeTables.Build(ExchangeKind.Components, es, null, Syms));
        csv.Should().Contain("'=cmd|").And.Contain("''abc").And.Contain("' =x");
    }

    [Fact]
    public void Existing_file_is_not_replaced_without_overwrite_and_no_temp_file_is_left()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("l.xlsx"), "ancien");
        var t = AllTables(Project(), Catalog());
        FluentActions.Invoking(() => new ListWorkbookExport().Write(dir.File("l.xlsx"), t, ListFormat.Xlsx, false)).Should().Throw<IOException>();
        File.ReadAllText(dir.File("l.xlsx")).Should().Be("ancien");
        new ListWorkbookExport().Write(dir.File("l.xlsx"), t, ListFormat.Xlsx, true);
        Directory.GetFiles(dir.Path).Should().ContainSingle();
        new FileInfo(dir.File("l.xlsx")).Length.Should().BeGreaterThan(1000);
    }

    [Fact]
    public void Interrupted_write_leaves_no_partial_file()
    {
        using var dir = new TempDir();
        var writer = new Infrastructure.Exchange.AtomicFileWriter();
        FluentActions.Invoking(() => writer.Write(dir.File("x.bin"), s => { s.Write(new byte[10]); throw new InvalidOperationException("coupure"); }, true)).Should().Throw<InvalidOperationException>();
        Directory.GetFiles(dir.Path).Should().BeEmpty();
        File.WriteAllText(dir.File("x.bin"), "ancien");
        FluentActions.Invoking(() => writer.Write(dir.File("x.bin"), s => throw new IOException("disque"), true)).Should().Throw<IOException>();
        File.ReadAllText(dir.File("x.bin")).Should().Be("ancien");
        Directory.GetFiles(dir.Path).Should().ContainSingle();
    }

    [Fact]
    public void Perf_reading_an_xlsx_of_100000_rows_by_8_columns_stays_within_budget()
    {
        using var dir = new TempDir();
        var file = dir.File("big.xlsx");
        using (var z = ZipFile.Open(file, ZipArchiveMode.Create))
        {
            void Entry(string name, string xml) { using var w = new StreamWriter(z.CreateEntry(name).Open(), new UTF8Encoding(false)); w.Write(xml); }
            Entry("[Content_Types].xml", "<?xml version=\"1.0\" encoding=\"UTF-8\"?><Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/><Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/><Override PartName=\"/xl/worksheets/sheet1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/></Types>");
            Entry("_rels/.rels", "<?xml version=\"1.0\" encoding=\"UTF-8\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>");
            Entry("xl/workbook.xml", "<?xml version=\"1.0\" encoding=\"UTF-8\"?><workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><sheets><sheet name=\"S\" sheetId=\"1\" r:id=\"rId1\"/></sheets></workbook>");
            Entry("xl/_rels/workbook.xml.rels", "<?xml version=\"1.0\" encoding=\"UTF-8\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet1.xml\"/></Relationships>");
            using var sw = new StreamWriter(z.CreateEntry("xl/worksheets/sheet1.xml").Open(), new UTF8Encoding(false));
            sw.Write("<?xml version=\"1.0\" encoding=\"UTF-8\"?><worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><sheetData>");
            for (int r = 1; r <= 100_001; r++)
            {
                sw.Write($"<row r=\"{r}\">");
                for (int c = 0; c < 8; c++)
                    sw.Write($"<c r=\"{(char)('A' + c)}{r}\" t=\"inlineStr\"><is><t>{(r == 1 ? "H" + c : "v" + r + "_" + c)}</t></is></c>");
                sw.Write("</row>");
            }
            sw.Write("</sheetData></worksheet>");
        }
        var before = GC.GetTotalMemory(true);
        var sw2 = Stopwatch.StartNew();
        var t = TabularReader.ReadTable(file);
        sw2.Stop();
        t.Rows.Should().HaveCount(100_000);
        sw2.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(15));
        (Process.GetCurrentProcess().WorkingSet64 / (1024.0 * 1024 * 1024)).Should().BeLessThan(1.5);
    }
}
