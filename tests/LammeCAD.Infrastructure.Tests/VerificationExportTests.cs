using ClosedXML.Excel;
using FluentAssertions;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Revisions;
using LammeCAD.Domain.Verification;
using LammeCAD.Infrastructure.Export;
using LammeCAD.TestSupport;
using Xunit;

namespace LammeCAD.Infrastructure.Tests;

public class VerificationExportTests
{
    private static (VerificationReport R, VerificationContext C) G1(List<Entity>? es = null)
    {
        es ??= VerificationFixtures.G1();
        var syms = VerificationFixtures.Symbols();
        var ctx = new VerificationContext(es, syms, LayoutKit.ArticleCatalog(), new LammeCAD.Domain.Potentials.PotentialEngine(syms).Compute(es.OfType<FolioEntity>()));
        return (ProjectVerifier.Run(ctx), ctx);
    }

    [Fact]
    public void Csv_has_a_row_per_finding_and_the_disclaimer_banner()
    {
        using var t = new TempDir();
        var (r, c) = G1();
        var path = t.File("v.csv");
        VerificationExport.Write(r, c, path, "csv");
        var text = File.ReadAllText(path);
        File.ReadAllBytes(path).Take(3).Should().Equal(0xEF, 0xBB, 0xBF);
        text.Should().StartWith("Gravité;Module;Règle").And.Contain("potential.short-circuit").And.Contain(LammeCAD.Domain.Layout.LayoutReport.Disclaimer);
        text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Count(l => l.Contains("tag.duplicate-tag")).Should().Be(2);
    }

    [Fact]
    public void Xlsx_is_valid_with_findings_and_a_warnings_sheet()
    {
        using var t = new TempDir();
        var (r, c) = G1();
        var path = t.File("v.xlsx");
        VerificationExport.Write(r, c, path, "xlsx");
        using var wb = new XLWorkbook(path);
        var ws = wb.Worksheet(1);
        ws.Cell(1, 1).GetString().Should().Be("Gravité");
        ws.LastRowUsed()!.RowNumber().Should().Be(1 + r.Findings.Count);
        wb.Worksheet("Avertissements").Cell(1, 1).GetString().Should().Contain("indicatif");
    }

    [Fact]
    public void Pdf_and_json_are_written_atomically_and_json_is_the_check_format()
    {
        using var t = new TempDir();
        var (r, c) = G1();
        VerificationExport.Write(r, c, t.File("v.pdf"), "pdf");
        File.ReadAllBytes(t.File("v.pdf")).Take(4).Should().Equal("%PDF"u8.ToArray());
        VerificationExport.Write(r, c, t.File("v.json"), "json");
        File.ReadAllText(t.File("v.json")).Should().Contain("\"lammecad-check/1\"");
        Directory.GetFiles(t.Path, "*.tmp").Should().BeEmpty();
        FluentActions.Invoking(() => VerificationExport.Write(r, c, t.File("v.x"), "dxf")).Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Formula_injection_from_the_file_is_neutralized_in_csv_and_xlsx()
    {
        using var t = new TempDir();
        var es = VerificationFixtures.G1();
        var i = es.FindIndex(e => e is Cable);
        es[i] = ((Cable)es[i]) with { Tag = "=HYPERLINK(\"http://x\")" };
        var (r, c) = G1(es);
        VerificationExport.Write(r, c, t.File("v.csv"), "csv");
        File.ReadAllText(t.File("v.csv")).Should().Contain("'=HYPERLINK").And.NotContain(";=HYPERLINK");
        VerificationExport.Write(r, c, t.File("v.xlsx"), "xlsx");
        using var wb = new XLWorkbook(t.File("v.xlsx"));
        wb.Worksheet(1).CellsUsed().Where(x => x.DataType == XLDataType.Text).Should().NotContain(x => x.GetString().StartsWith('='));
        wb.Worksheet(1).CellsUsed().Should().NotContain(x => x.HasFormula);
    }

    [Fact]
    public void Diff_export_lists_the_G3_differences_in_all_formats()
    {
        using var t = new TempDir();
        var diff = ProjectDiff.Compare(RevisionFixtures.R1(), RevisionFixtures.Current());
        var a = new EntityDescriber(RevisionFixtures.R1());
        var b = new EntityDescriber(RevisionFixtures.Current());
        var opts = new DiffJsonOptions(false, a, b);
        var from = new DiffSide("file", "a"); var to = new DiffSide("file", "b");
        DiffExport.Write(diff, from, to, t.File("d.csv"), "csv", opts);
        File.ReadAllText(t.File("d.csv")).Should().Contain("Ajoutée").And.Contain("Supprimée").And.Contain("Modifiée").And.Contain("Tag");
        DiffExport.Write(diff, from, to, t.File("d.xlsx"), "xlsx", opts);
        DiffExport.Write(diff, from, to, t.File("d.pdf"), "pdf", opts);
        DiffExport.Write(diff, from, to, t.File("d.json"), "json", opts);
        File.ReadAllText(t.File("d.json")).Should().Contain("lammecad-diff/1");
        new XLWorkbook(t.File("d.xlsx")).Worksheet(1).LastRowUsed()!.RowNumber().Should().Be(4);
    }
}
