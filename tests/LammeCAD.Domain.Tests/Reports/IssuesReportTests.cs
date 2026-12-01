using FluentAssertions;
using LammeCAD.Domain.Reports;
using LammeCAD.Domain.Verification;
using LammeCAD.Domain.Tests.Verification;
using LammeCAD.TestSupport;
using Xunit;

namespace LammeCAD.Domain.Tests.Reports;

/// <summary>Le rapport « Liste des erreurs » délègue au vérificateur : une ligne par constat (G2, partie rapport).</summary>
public class IssuesReportTests
{
    private static ReportTable RunErrors(ReportDefinition? def = null, bool potentials = true)
    {
        var es = VerificationFixtures.G1();
        var syms = VerificationFixtures.Symbols();
        var pot = potentials ? new LammeCAD.Domain.Potentials.PotentialEngine(syms).Compute(es.OfType<LammeCAD.Domain.Entities.FolioEntity>()) : null;
        return ReportEngine.Run(es, syms, LayoutKit.ArticleCatalog(), pot, null, def ?? ReportTemplates.Errors);
    }

    [Fact]
    public void One_row_per_finding_with_rule_and_severity_columns_filled()
    {
        var table = RunErrors();
        var report = Vk.RunG1();
        table.Rows.Should().HaveCount(report.Findings.Count);
        var cols = table.Columns.Select(c => c.Field).ToList();
        cols.Should().Contain(new[] { "module", "kind", "subject", "detail", "folio", "severity", "rule" });
        int rule = cols.IndexOf("rule"), sev = cols.IndexOf("severity"), kind = cols.IndexOf("kind");
        table.Rows.Should().OnlyContain(r => r.Cells[rule].Text.Length > 0 && r.Cells[sev].Text.Length > 0);
        table.Rows.Select(r => r.Cells[rule].Text).Should().Equal(report.Findings.Select(f => f.RuleId));
        table.Rows.Select(r => r.Cells[kind].Text).Should().Equal(report.Findings.Select(f => f.RuleId), "kind = identifiant de règle");
        table.Rows.Select(r => r.Cells[sev].Text).Distinct().Should().BeEquivalentTo("Erreur", "Avertissement", "Information");
    }

    [Fact]
    public void Legacy_fields_are_kept_and_flags_follow_the_severity()
    {
        var table = RunErrors();
        var cols = table.Columns.Select(c => c.Field).ToList();
        var row = table.Rows.First(r => r.Cells[cols.IndexOf("rule")].Text == "potential.short-circuit");
        row.Cells[cols.IndexOf("module")].Text.Should().Be("potential");
        row.Cells[cols.IndexOf("detail")].Text.Should().Be("L1 / N");
        row.Flags.Should().Be(ReportRowFlags.Error);
        table.Rows.First(r => r.Cells[cols.IndexOf("rule")].Text == "device.no-article").Flags.Should().Be(ReportRowFlags.None);
        table.Rows.First(r => r.Cells[cols.IndexOf("rule")].Text == "terminal.unwired").Flags.Should().Be(ReportRowFlags.Warning);
        row.Entities.Should().NotBeEmpty();
    }

    [Fact]
    public void Without_potentials_the_potential_rows_are_absent_not_clean()
    {
        var table = RunErrors(potentials: false);
        var rule = table.Columns.ToList().FindIndex(c => c.Field == "rule");
        table.Rows.Select(r => r.Cells[rule].Text).Should().NotContain("potential.short-circuit");
    }

    [Fact]
    public void The_new_fields_are_valid_report_fields()
    {
        foreach (var f in new[] { "severity", "rule", "fingerprint" }) ReportFields.IsValid(ReportSource.Issues, f).Should().BeTrue(f);
        var def = ReportTemplates.Errors with { Key = "custom", Columns = new[] { new ReportColumn("fingerprint"), new ReportColumn("kind") }.ToValueList(), Totals = false };
        RunErrors(def).Rows.Should().OnlyContain(r => r.Cells[0].Text.Length == 64);
    }
}
