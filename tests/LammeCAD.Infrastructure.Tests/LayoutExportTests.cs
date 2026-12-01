using System.Text;
using System.Text.RegularExpressions;
using ClosedXML.Excel;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using LammeCAD.Application.Documents;
using LammeCAD.Domain;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Layout;
using LammeCAD.Infrastructure.Export;
using LammeCAD.Infrastructure.Persistence;
using LammeCAD.Infrastructure.Reports;
using Xunit;
using static LammeCAD.TestSupport.LayoutKit;

namespace LammeCAD.Infrastructure.Tests;

/// <summary>T9 : export Excel / CSV / PDF de la liste d'implantation (G6) et persistance <c>.vcad</c> des 4 entités.</summary>
public class LayoutExportTests
{
    /// <summary>1 × 1 pixel, PNG valide.</summary>
    private static readonly byte[] TinyPng = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");

    /// <summary>Projet G2 + appareil de 54 × 80 × 75 par articles, rail d'article au mètre (500 mm) et accessoire « =CMD() ».</summary>
    private static List<Entity> Project()
    {
        var (es, enc, rail, _) = G2();
        es = es.Select(e => e is LayoutItem { Kind: LayoutItemKind.Rail } r ? r with { ArticleRef = Rail } : e).ToList();
        var c = Comp(40, "Q40", "DEMO-CT-45; DEMO-AUX-9");
        es.Add(c);
        es.Add(Item(240, enc, LayoutItemKind.Device, c.Id, 400, 600));
        es.Add(Item(241, enc, LayoutItemKind.Accessory, null, 20, 700, new Dimensions(20, 20, 10), label: "=CMD()"));
        return es;
    }

    private static (LayoutTable Table, LayoutReport Report) Build(List<Entity> es)
    {
        var ctx = LayoutContext.Create(es, SymbolCatalog(), ArticleCatalog());
        var report = LayoutChecker.Check(ctx);
        return (LayoutTable.Build(ctx, report), report);
    }

    [Fact]
    public void G6_excel_has_headers_rows_cells_and_the_disclaimer_as_last_row()
    {
        using var dir = new TempDir();
        var (table, report) = Build(Project());
        var export = LayoutExport.From(table, report);
        var path = dir.File("implantation.xlsx");
        LayoutExport.WriteExcel(export, path);

        using var wb = new XLWorkbook(path);
        var ws = wb.Worksheets.Single();
        Enumerable.Range(1, 12).Select(c => ws.Cell(1, c).GetString()).Should().Equal(LayoutTable.Columns);
        int last = ws.LastRowUsed()!.RowNumber();
        last.Should().Be(1 + export.Rows.Count);
        ws.Cell(last, 1).GetString().Should().Be(LayoutReport.Disclaimer);
        var cells = ws.CellsUsed().Select(c => c.GetString()).ToList();
        cells.Should().Contain("54 × 80 × 75").And.Contain("0,500 m").And.Contain("Hors de la face");
        table.Rows.Should().HaveCount(11);
        export.Rows.Count.Should().Be(11 + 1, "11 éléments + bandeau (toutes les anomalies sont rattachées à un élément)");
    }

    [Fact]
    public void G6_formula_injection_is_neutralised_in_excel_and_csv()
    {
        using var dir = new TempDir();
        var (table, report) = Build(Project());
        var export = LayoutExport.From(table, report);
        LayoutExport.WriteExcel(export, dir.File("a.xlsx"));
        using (var wb = new XLWorkbook(dir.File("a.xlsx")))
        {
            var hit = wb.Worksheets.Single().CellsUsed().Single(c => c.GetString().Contains("CMD()"));
            hit.HasFormula.Should().BeFalse();
            hit.GetString().Should().StartWith("'").And.Be("'=CMD()");
            hit.DataType.Should().Be(XLDataType.Text);
        }
        LayoutExport.WriteCsv(export, dir.File("a.csv"));
        var bytes = File.ReadAllBytes(dir.File("a.csv"));
        bytes.Take(3).Should().Equal(0xEF, 0xBB, 0xBF);
        var lines = Encoding.UTF8.GetString(bytes).TrimStart('﻿').Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        lines[0].Should().Be(string.Join(';', LayoutTable.Columns));
        lines.Last().Should().StartWith(LayoutReport.Disclaimer);
        lines.Should().Contain(l => l.Contains(";'=CMD();"));
        lines.Should().NotContain(l => l.Contains(";=CMD()"));
    }

    [Fact]
    public void G6_pdf_is_valid_and_has_at_least_two_pages_with_a_plan()
    {
        using var dir = new TempDir();
        var (table, report) = Build(Project());
        var export = LayoutExport.From(table, report);
        LayoutExport.WritePdf(export, TinyPng, dir.File("plan.pdf"));
        LayoutExport.WritePdf(export, null, dir.File("liste.pdf"));
        var with = File.ReadAllBytes(dir.File("plan.pdf"));
        var without = File.ReadAllBytes(dir.File("liste.pdf"));
        Encoding.ASCII.GetString(with, 0, 5).Should().Be("%PDF-");
        Pages(with).Should().BeGreaterThanOrEqualTo(2);
        Pages(with).Should().Be(Pages(without) + 1, "le plan ajoute une page");
        Directory.GetFiles(dir.Path).Select(Path.GetFileName).Should().BeEquivalentTo("plan.pdf", "liste.pdf");
    }

    private static int Pages(byte[] pdf) => Regex.Matches(Encoding.Latin1.GetString(pdf), @"/Type\s*/Page(?![a-zA-Z])").Count;

    [Fact]
    public void Untrusted_plan_image_is_refused_without_a_partial_file()
    {
        using var dir = new TempDir();
        var export = LayoutExport.From(LayoutTable.Build(LayoutContext.Create(Project(), SymbolCatalog(), ArticleCatalog()), new LayoutReport(default)), new LayoutReport(default));
        var path = dir.File("plan.pdf");
        File.WriteAllText(path, "ancien contenu");

        var notPng = new byte[200];
        FluentActions.Invoking(() => LayoutExport.WritePdf(export, notPng, path)).Should().Throw<InvalidDataException>().WithMessage("*PNG*");
        FluentActions.Invoking(() => LayoutExport.WritePdf(export, new byte[LayoutExport.MaxPngBytes + 1], path)).Should().Throw<InvalidDataException>().WithMessage("*Mo*");
        var bomb = TinyPng.ToArray();
        bomb[16] = 0x00; bomb[17] = 0x01; bomb[18] = 0x86; bomb[19] = 0xA0;   // largeur 100 000
        bomb[20] = 0x00; bomb[21] = 0x01; bomb[22] = 0x86; bomb[23] = 0xA0;   // hauteur 100 000
        FluentActions.Invoking(() => LayoutExport.WritePdf(export, bomb, path)).Should().Throw<InvalidDataException>().WithMessage("*dimensions*");
        var truncated = TinyPng.Take(33).ToArray();                          // signature + IHDR, aucune donnée d'image
        FluentActions.Invoking(() => LayoutExport.WritePdf(export, truncated, path)).Should().Throw<InvalidDataException>();

        File.ReadAllText(path).Should().Be("ancien contenu");
        Directory.GetFiles(dir.Path).Should().ContainSingle();
    }

    [Fact]
    public void Table_without_issue_still_ends_with_the_disclaimer_and_unattached_issues_are_listed()
    {
        var es = Project();
        es.Add(Comp(90, "K90", location: "CAB1"));                          // non placé : anomalie Unplaced sans ligne d'élément
        var (table, report) = Build(es);
        var export = LayoutExport.From(table, report);
        export.Rows.Last().Cells[0].Text.Should().Be(LayoutReport.Disclaimer);
        export.Rows.Should().Contain(r => r.Kind == ExportRowKind.Group && r.Cells[0].Text.Contains("non rattachées"));
        export.Rows.Should().Contain(r => r.Cells.Last().Text == "Non placé");
        export.Headers.Should().Equal(LayoutTable.Columns);
        LayoutExport.From(new LayoutTable(default), new LayoutReport(default)).Rows.Should().ContainSingle();
    }

    // ---------- fichier projet ----------

    private static ProjectDocument Loaded()
    {
        var es = Project();
        var enc = es.OfType<Enclosure>().Single();
        es.Add(View(500, enc, Id(900)));
        es.Add(new LayoutDimension { Id = Id(600), EnclosureId = enc.Id, Face = LayoutFace.Front, Start = new Point2(0, 0), End = new Point2(600, 0), Offset = -12.5 });
        var doc = new ProjectDocument();
        doc.Load(es);
        return doc;
    }

    private static List<(string Id, string Kind, string? Folio)> Rows(string path)
    {
        SqliteConnection.ClearAllPools();
        using var c = new SqliteConnection($"Data Source={path};Mode=ReadOnly;Pooling=False");
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT id, kind, folio_id FROM entities";
        using var r = cmd.ExecuteReader();
        var rows = new List<(string, string, string?)>();
        while (r.Read()) rows.Add((r.GetString(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2)));
        return rows;
    }

    private static void Sql(string path, string sql)
    {
        SqliteConnection.ClearAllPools();
        using var c = new SqliteConnection($"Data Source={path};Pooling=False");
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    [Fact]
    public void Vcad_round_trip_keeps_the_four_entities_with_the_generic_schema()
    {
        using var dir = new TempDir();
        var doc = Loaded();
        var path = dir.File("a.vcad");
        ProjectStore.Save(doc, path);
        var back = ProjectStore.Open(path);

        back.Count.Should().Be(doc.Count);
        foreach (var e in doc.Entities) back.Get(e.Id).Should().Be(e);
        back.All<Enclosure>().Should().ContainSingle();
        back.All<LayoutItem>().Should().HaveCountGreaterThan(5);
        back.All<LayoutView>().Should().ContainSingle();
        back.All<LayoutDimension>().Should().ContainSingle();
        ProjectStore.CurrentVersion.Should().Be(4, "P26 : format v4 (LayoutView.Projection) ; la table entities reste générique");

        var rows = Rows(path);
        rows.Where(r => r.Kind == "enclosure" || r.Kind == "layoutItem" || r.Kind == "layoutDimension").Should().OnlyContain(r => r.Folio == null);
        rows.Single(r => r.Kind == "layoutView").Folio.Should().Be(Id(900).ToString());
        rows.Select(r => r.Kind).Should().Contain(new[] { "enclosure", "layoutItem", "layoutView", "layoutDimension" });
    }

    [Fact]
    public void A_p7_project_opens_unchanged_and_an_unknown_discriminant_fails_cleanly()
    {
        using var dir = new TempDir();
        var p7 = Samples.FullDocument();
        var path7 = dir.File("p7.vcad");
        ProjectStore.Save(p7, path7);
        ProjectStore.Open(path7).Count.Should().Be(p7.Count);

        // un lecteur P7 ne connaît pas « enclosure » : l'ouverture échoue proprement (fichier corrompu typé), jamais d'exception brute
        var path = dir.File("p8.vcad");
        ProjectStore.Save(Loaded(), path);
        Sql(path, "UPDATE entities SET json = replace(json, '\"$kind\":\"enclosure\"', '\"$kind\":\"inconnu\"') WHERE kind = 'enclosure'");
        FluentActions.Invoking(() => ProjectStore.Open(path)).Should().Throw<ProjectCorruptedException>().WithMessage("*illisible*");
    }

    [Theory]
    [InlineData("enclosure", "\"Width\":600", "\"Width\":-1")]
    [InlineData("enclosure", "\"PlateWidth\":550", "\"PlateWidth\":9999")]
    [InlineData("layoutView", "\"ScaleDenominator\":5", "\"ScaleDenominator\":3")]
    [InlineData("layoutDimension", "\"Offset\":-12.5", "\"Offset\":1e9")]
    [InlineData("layoutItem", "\"Kind\":\"Rail\"", "\"Kind\":\"Device\"")]
    public void A_forged_file_is_refused_on_open(string kind, string from, string to)
    {
        using var dir = new TempDir();
        var path = dir.File("a.vcad");
        ProjectStore.Save(Loaded(), path);
        Sql(path, $"UPDATE entities SET json = replace(json, '{from}', '{to}') WHERE kind = '{kind}'");
        FluentActions.Invoking(() => ProjectStore.Open(path)).Should().Throw<ProjectCorruptedException>();
    }

    [Fact]
    public void A_file_whose_view_points_to_a_missing_enclosure_is_refused()
    {
        using var dir = new TempDir();
        var path = dir.File("a.vcad");
        ProjectStore.Save(Loaded(), path);
        Sql(path, "DELETE FROM entities WHERE kind = 'enclosure'");
        Sql(path, "UPDATE meta SET value = CAST(value AS INTEGER) - 1 WHERE key = 'entity_count'");
        FluentActions.Invoking(() => ProjectStore.Open(path)).Should().Throw<ProjectCorruptedException>();
    }
}
