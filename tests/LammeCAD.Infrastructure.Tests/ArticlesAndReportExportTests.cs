using ClosedXML.Excel;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using LammeCAD.Domain;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Reports;
using LammeCAD.Domain.Symbols;
using LammeCAD.Infrastructure.Articles;
using LammeCAD.Infrastructure.Libraries;
using LammeCAD.Infrastructure.Persistence;
using LammeCAD.Infrastructure.Reports;
using Xunit;

namespace LammeCAD.Infrastructure.Tests;

public sealed class ArticleCatalogStoreTests
{
    private static Article A(string reference, decimal? price = 10m, string family = "Famille") =>
        new() { Reference = reference, Manufacturer = "Fab", Family = family, Designation = "Désignation " + reference, Price = price };

    private static string RepoAsset(string sub)
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !Directory.Exists(Path.Combine(d.FullName, "assets", sub))) d = d.Parent;
        return d == null ? throw new DirectoryNotFoundException(sub) : Path.Combine(d.FullName, "assets", sub);
    }

    [Fact]
    public void Roundtrip_vlib_keeps_articles_currency_and_mutations()
    {
        using var dir = new TempDir();
        var path = dir.File("a.vlib");
        var cat = SqliteArticleCatalog.Create(path, "EUR", new[] { A("CT-09"), A("SUP-1", 5m, "Accessoires") });
        cat.Upsert(A("MPCB-10", 48m));
        cat.Upsert(A("CT-09", 26m));
        cat.Remove("sup-1").Should().BeTrue();

        var reopened = SqliteArticleCatalog.Open(path);

        reopened.Currency.Should().Be("EUR");
        reopened.All.Select(a => a.Key).Should().Equal("CT-09", "MPCB-10");
        reopened.Find("ct-09")!.Price.Should().Be(26m);
        reopened.Find("ct-09")!.Updated.Should().NotBeNull();
        reopened.Search(new ArticleQuery(Family: "famille")).Should().HaveCount(2);
        reopened.Search(new ArticleQuery(Text: "mpcb")).Should().ContainSingle();
        reopened.All.Should().Equal(cat.All);
    }

    [Fact]
    public void Upsert_of_identical_content_does_not_change_the_date_and_invalid_article_is_refused()
    {
        using var dir = new TempDir();
        var cat = SqliteArticleCatalog.Create(dir.File("a.vlib"), "EUR");
        var first = cat.Upsert(A("X1"));
        cat.Upsert(A("X1")).Should().Be(first);
        var bad = () => cat.Upsert(A("A;B"));
        bad.Should().Throw<ArgumentException>();
        cat.Count.Should().Be(1);
    }

    [Fact]
    public void Import_is_all_or_nothing_and_currencies_must_match()
    {
        using var dir = new TempDir();
        var path = dir.File("a.vlib");
        var cat = SqliteArticleCatalog.Create(path, "EUR", new[] { A("CT-09") });
        var invalid = new ArticleFile { Currency = "EUR", Articles = ValueList.Of(A("OK-1"), A("A;B")) };

        var bad = () => cat.Import(invalid);
        bad.Should().Throw<LibraryValidationException>();
        cat.Count.Should().Be(1);
        SqliteArticleCatalog.Open(path).Count.Should().Be(1);

        var usd = new ArticleFile { Currency = "USD", Articles = ValueList.Of(A("OK-1")) };
        var wrong = () => cat.Import(usd);
        wrong.Should().Throw<LibraryValidationException>().Which.Message.Should().Contain("devise");

        cat.Import(new ArticleFile { Currency = "EUR", Articles = ValueList.Of(A("OK-1"), A("CT-09", 99m)) }).Should().Be(2);
        var re = SqliteArticleCatalog.Open(path);
        re.Count.Should().Be(2);
        re.Find("CT-09")!.Price.Should().Be(99m);
    }

    [Fact]
    public void Json_file_roundtrip_and_hostile_files_leave_nothing_written()
    {
        using var dir = new TempDir();
        var file = new ArticleFile { Currency = "EUR", Articles = ValueList.Of(A("B-2"), A("A-1")) };
        var p = dir.File("x.json");
        ArticleLibrary.WriteJsonFile(p, file);
        var back = ArticleLibrary.ReadJsonFile(p);
        back.Articles.Select(a => a.Reference).Should().Equal("A-1", "B-2");

        foreach (var (name, text) in new[]
        {
            ("dup", "{\"format\":\"lammecad-articles/1\",\"format\":\"lammecad-articles/1\"}"),
            ("nan", "{\"format\":\"lammecad-articles/1\",\"articles\":[{\"reference\":\"A\",\"price\":NaN}]}"),
            ("fmt", "{\"format\":\"autre\"}"),
            ("trunc", "{\"format\":\"lammecad-articles/1\",\"articles\":[{\"reference\":"),
            ("enum", "{\"format\":\"lammecad-articles/1\",\"articles\":[{\"reference\":\"A\",\"unit\":7}]}"),
            ("deep", new string('[', 100)),
            ("surrogate", "{\"format\":\"lammecad-articles/1\",\"articles\":[{\"reference\":\"x\\ud800\"}]}"),
        })
        {
            var f = dir.File(name + ".json");
            File.WriteAllText(f, text);
            var act = () => ArticleLibrary.ReadJsonFile(f);
            act.Should().Throw<LibraryValidationException>(name).Which.Message.Should().Contain(name + ".json");
        }

        var invalid = new ArticleFile { Currency = "eur", Articles = ValueList.Of(A("A-1")) };
        var target = dir.File("out.json");
        var write = () => ArticleLibrary.WriteJsonFile(target, invalid);
        write.Should().Throw<LibraryValidationException>();
        File.Exists(target).Should().BeFalse();
    }

    [Fact]
    public void Missing_json_file_is_a_clean_error()
    {
        var act = () => ArticleLibrary.ReadJsonFile(Path.Combine(Path.GetTempPath(), "lammecad-absent-" + Guid.NewGuid().ToString("N") + ".json"));
        act.Should().Throw<LibraryValidationException>();
    }

    [Fact]
    public void Demo_database_loads_the_342_articles_and_survives_a_roundtrip()
    {
        using var dir = new TempDir();
        var cat = ArticleLibrary.BuildFromFolder(RepoAsset("articles"), dir.File("demo.vlib"));

        cat.Count.Should().Be(342);
        cat.Currency.Should().Be("EUR");
        cat.All.Should().OnlyContain(a => a.Reference.StartsWith("DEMO-", StringComparison.Ordinal));
        var re = SqliteArticleCatalog.Open(dir.File("demo.vlib"));
        re.Count.Should().Be(342);
        re.All.Should().Equal(cat.All);

        ArticleLibrary.WriteJsonFile(dir.File("all.json"), re.ToFile());
        ArticleLibrary.ReadJsonFile(dir.File("all.json")).Articles.Should().HaveCount(342);
    }

    [Fact]
    public void Demo_folder_with_duplicates_is_refused_and_nothing_is_written()
    {
        using var dir = new TempDir();
        var src = Path.Combine(dir.Path, "src");
        Directory.CreateDirectory(src);
        var one = ArticleJson.Write(new ArticleFile { Currency = "EUR", Articles = ValueList.Of(A("DUP-1")) });
        File.WriteAllText(Path.Combine(src, "a.json"), one);
        File.WriteAllText(Path.Combine(src, "b.json"), one);
        File.WriteAllText(Path.Combine(src, "c.json"), "{ pas du json");
        var vlib = dir.File("demo.vlib");

        var act = () => ArticleLibrary.BuildFromFolder(src, vlib);

        act.Should().Throw<LibraryValidationException>().Which.Errors.Should().HaveCountGreaterThan(1);
        File.Exists(vlib).Should().BeFalse();
    }

    [Fact]
    public void Corrupted_vlib_files_give_clean_errors()
    {
        using var dir = new TempDir();
        var garbage = dir.File("garbage.vlib");
        File.WriteAllBytes(garbage, Enumerable.Range(0, 4096).Select(i => (byte)(i * 31)).ToArray());
        var a = () => SqliteArticleCatalog.Open(garbage);
        a.Should().Throw<ProjectCorruptedException>();

        var symbolsLib = dir.File("sym.vlib");
        SymbolLibraryStore.Write(symbolsLib, Array.Empty<SymbolDefinition>());
        var b = () => SqliteArticleCatalog.Open(symbolsLib);
        b.Should().Throw<ProjectCorruptedException>();

        var missing = () => SqliteArticleCatalog.Open(dir.File("absent.vlib"));
        missing.Should().Throw<FileNotFoundException>();
    }

    [Fact]
    public void Tampered_rows_are_detected()
    {
        using var dir = new TempDir();
        void Tamper(string path, string sql)
        {
            using var c = new SqliteConnection($"Data Source={path};Pooling=False");
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = sql;
            cmd.ExecuteNonQuery();
        }

        string Fresh(string name)
        {
            var p = dir.File(name);
            SqliteArticleCatalog.Create(p, "EUR", new[] { A("CT-09") });
            return p;
        }

        var badJson = Fresh("j.vlib");
        Tamper(badJson, "UPDATE articles SET json='{ pas du json'");
        var act1 = () => SqliteArticleCatalog.Open(badJson);
        act1.Should().Throw<ProjectCorruptedException>();

        var badKey = Fresh("k.vlib");
        Tamper(badKey, "UPDATE articles SET key='AUTRE'");
        var act2 = () => SqliteArticleCatalog.Open(badKey);
        act2.Should().Throw<ProjectCorruptedException>();

        var invalid = Fresh("i.vlib");
        Tamper(invalid, "UPDATE articles SET json='{\"reference\":\"CT-09\",\"price\":-5}'");
        var act3 = () => SqliteArticleCatalog.Open(invalid);
        act3.Should().Throw<LibraryValidationException>();

        var count = Fresh("c.vlib");
        Tamper(count, "UPDATE meta SET value='5' WHERE key='count'");
        var act4 = () => SqliteArticleCatalog.Open(count);
        act4.Should().Throw<ProjectCorruptedException>();

        var cur = Fresh("u.vlib");
        Tamper(cur, "UPDATE meta SET value='euros!' WHERE key='currency'");
        var act5 = () => SqliteArticleCatalog.Open(cur);
        act5.Should().Throw<LibraryValidationException>();
    }

    [Fact]
    public void Queries_are_parameterized()
    {
        using var dir = new TempDir();
        var cat = SqliteArticleCatalog.Create(dir.File("a.vlib"), "EUR", new[] { A("CT-09") });
        cat.Remove("x'; DROP TABLE articles; --").Should().BeFalse();
        cat.Upsert(A("A'B\"C", 1m));
        SqliteArticleCatalog.Open(dir.File("a.vlib")).Find("a'b\"c").Should().NotBeNull();
    }
}

public sealed class ReportExportTests
{
    private const string Formula = "=cmd|' /C calc'!A0";

    private static (ReportTable Table, InMemoryArticleCatalog Cat) Components()
    {
        var cat = new InMemoryArticleCatalog(new[] { new Article { Reference = "CT-09", Price = 25.40m } }, null, "EUR");
        var entities = new Entity[]
        {
            new Component { Id = EntityId.New(), Tag = Formula, ArticleRef = "CT-09" },
            new Component { Id = EntityId.New(), Tag = "K2", ArticleRef = "INCONNU" },
        };
        var t = ReportEngine.Run(entities, new InMemorySymbolCatalog(), cat, null, null, ReportTemplates.Components);
        return (t, cat);
    }

    private static Bom SampleBom()
    {
        static BomLine L(string key, decimal q, decimal? unit, decimal? total, BomStatus status = BomStatus.Ok, string error = "", string tag = "") =>
            new(key, key, null, q, ArticleUnit.Piece, ValueList.Of(tag), default, status, unit, total, default, default, default) { Error = error };
        return new Bom(ValueList.Of(
            L("A-1", 3, 25.40m, 76.20m, tag: Formula),
            L("INCONNU", 1, null, null, BomStatus.Unknown),
            L("TROP", 1_000_000_000, 1m, null, error: "quantité saturée"))) { Currency = "EUR" };
    }

    [Fact]
    public void Excel_table_export_is_neutralized_and_readable()
    {
        using var dir = new TempDir();
        var (table, _) = Components();
        var p = dir.File("r.xlsx");

        ReportExport.WriteExcel(table, p, "EUR");

        using var wb = new XLWorkbook(p);
        var ws = wb.Worksheets.Single();
        var texts = ws.CellsUsed().Select(c => c.GetString()).ToList();
        texts.Should().Contain(s => s.Contains("cmd|", StringComparison.Ordinal));
        ws.CellsUsed().Where(c => c.GetString().Contains("cmd|", StringComparison.Ordinal))
            .Should().OnlyContain(c => c.GetString().StartsWith('\'') && !c.HasFormula && c.DataType == XLDataType.Text);
        ws.Row(1).Cells().Select(c => c.GetString()).Should().Contain(h => h.Contains("(EUR)", StringComparison.Ordinal) || table.Columns.All(k => k.Kind != FieldKind.Currency));
    }

    [Fact]
    public void Excel_bom_export_shows_errors_empty_unknown_prices_and_currency()
    {
        using var dir = new TempDir();
        var p = dir.File("bom.xlsx");

        ReportExport.WriteExcel(SampleBom(), p);

        using var wb = new XLWorkbook(p);
        var ws = wb.Worksheets.Single();
        var headers = ws.Row(1).CellsUsed().Select(c => c.GetString()).ToList();
        headers.Should().Contain("Prix total (EUR)");
        int totalCol = headers.IndexOf("Prix total (EUR)") + 1, errCol = headers.IndexOf("Erreur") + 1, qtyCol = headers.IndexOf("Quantité") + 1;
        ws.Cell(2, totalCol).Value.GetNumber().Should().Be(76.20);
        ws.Cell(2, qtyCol).DataType.Should().Be(XLDataType.Number);
        ws.Cell(3, totalCol).IsEmpty().Should().BeTrue();        // prix inconnu : cellule vide, pas 0
        ws.Cell(3, headers.IndexOf("Prix unitaire (EUR)") + 1).IsEmpty().Should().BeTrue();
        ws.Cell(4, errCol).GetString().Should().Be("quantité saturée");
        ws.Cell(4, headers.IndexOf("État") + 1).GetString().Should().Be("Erreur");
        ws.Cell(4, totalCol).IsEmpty().Should().BeTrue();
        ws.Cell(5, 1).GetString().Should().Be("Total");
        ws.Cell(5, totalCol).Value.GetNumber().Should().Be(76.20);
        ws.Cell(5, headers.IndexOf("État") + 1).GetString().Should().Contain("2 ligne(s) sans prix");
        ws.Cell(2, headers.IndexOf("Repères") + 1).GetString().Should().StartWith("'=cmd");
    }

    [Fact]
    public void Csv_export_neutralizes_text_and_keeps_numbers()
    {
        using var dir = new TempDir();
        var (table, _) = Components();
        var csv = ReportExport.ToCsv(table, "EUR");
        csv.Should().Contain("'" + Formula);
        csv.Split("\r\n").SelectMany(l => l.Split(';')).Where(c => c.StartsWith('=')).Should().BeEmpty();

        var bomCsv = ReportExport.ToCsv(SampleBom());
        bomCsv.Should().Contain("76.20").And.Contain("quantité saturée").And.Contain("Prix total (EUR)");
        bomCsv.Should().NotContain(";=").And.NotContain("\r\n=");

        var p = dir.File("b.csv");
        ReportExport.WriteCsv(SampleBom(), p);
        File.ReadAllBytes(p).Take(3).Should().Equal(0xEF, 0xBB, 0xBF);
    }

    [Fact]
    public void Pdf_export_writes_a_pdf_atomically()
    {
        using var dir = new TempDir();
        var p = dir.File("r.pdf");
        ReportExport.WritePdf(SampleBom(), p);
        File.ReadAllBytes(p).Take(4).Should().Equal((byte)'%', (byte)'P', (byte)'D', (byte)'F');
        var (table, _) = Components();
        ReportExport.WritePdf(table, dir.File("t.pdf"), "EUR");
        Directory.GetFiles(dir.Path, "*.tmp").Should().BeEmpty();
        Directory.GetFiles(dir.Path).Should().HaveCount(2);
    }

    [Fact]
    public void Failed_export_leaves_the_existing_file_intact()
    {
        using var dir = new TempDir();
        var p = dir.File("keep.csv");
        File.WriteAllText(p, "ancien");
        var huge = new ExportTable("t", ["a"], Enumerable.Range(0, ReportExport.MaxExcelRows + 1).Select(_ => new ExportRow([ExportCell.Blank])).ToList());
        var act = () => ReportExport.WriteExcel(huge, dir.File("keep.xlsx"));
        act.Should().Throw<InvalidOperationException>();
        File.ReadAllText(p).Should().Be("ancien");
        File.Exists(dir.File("keep.xlsx")).Should().BeFalse();
    }

    [Fact]
    public void Report_definition_files_roundtrip_and_hostile_files_are_refused()
    {
        using var dir = new TempDir();
        var p = dir.File("d.json");
        ReportDefinitionStore.Write(p, ReportTemplates.Bom);
        ReportDefinitionStore.Read(p).Should().Be(ReportTemplates.Bom);

        foreach (var (name, text) in new[]
        {
            ("fmt", "{\"format\":\"autre\",\"key\":\"x\"}"),
            ("dup", "{\"format\":\"lammecad-report/1\",\"key\":\"x\",\"key\":\"y\"}"),
            ("src", "{\"format\":\"lammecad-report/1\",\"key\":\"x\",\"source\":42}"),
            ("trunc", "{\"format\":"),
        })
        {
            var f = dir.File(name + ".json");
            File.WriteAllText(f, text);
            var act = () => ReportDefinitionStore.Read(f);
            act.Should().Throw<LibraryValidationException>(name);
        }

        var invalid = ReportTemplates.Bom with { Key = "Clé Invalide" };
        var target = dir.File("bad.json");
        var write = () => ReportDefinitionStore.Write(target, invalid);
        write.Should().Throw<LibraryValidationException>();
        File.Exists(target).Should().BeFalse();
    }
}
