using FluentAssertions;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Navigation;
using LammeCAD.Application.Reports;
using LammeCAD.Domain;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Navigation;
using LammeCAD.Domain.Reports;
using LammeCAD.Domain.Symbols;
using Xunit;

namespace LammeCAD.Application.Tests;

/// <summary>Base d'articles (P19/b) : affectation d'un article à un repère en une transaction annulable, nomenclature reprenant fabricant/référence/désignation.</summary>
public sealed class ArticleAssignBomTests
{
    private readonly ProjectDocument _doc = ProjectDocument.CreateNew("P19");
    private readonly InMemorySymbolCatalog _symbols = new();
    private readonly InMemoryArticleCatalog _articles = new(new[]
    {
        new Article { Reference = "LC1D09BL", Manufacturer = "SCHNEIDER ELECTRIC", Family = "Contacteur", Designation = "CONTACTEUR DE PUISSANCE 9A 1F+1O 24V BC LPL" },
    });
    private readonly Component _k1 = new() { Id = EntityId.New(), Tag = "-KM1", FunctionCode = "K" };

    public ArticleAssignBomTests()
    {
        using var tx = _doc.Begin("setup");
        tx.Add(_k1);
        tx.Commit();
    }

    [Fact]
    public void Assigning_an_article_is_one_undoable_transaction()
    {
        var nav = new NavigationService(_doc, _symbols, null, () => _articles);
        var undoBefore = _doc.UndoHistory.Count;
        var plan = nav.PlanBulkEdit(new[] { _k1.Id }, BulkEdit.Article, "lc1d09bl");
        plan.IsEmpty.Should().BeFalse();

        nav.Apply(plan, "Affecter un article").Should().Be(1);

        _doc.UndoHistory.Count.Should().Be(undoBefore + 1);
        _doc.Get<Component>(_k1.Id)!.ArticleRef.Should().NotBeNullOrWhiteSpace();
        _doc.Undo();
        _doc.Get<Component>(_k1.Id)!.ArticleRef.Should().BeNullOrEmpty();
        _doc.Redo();
        _doc.Get<Component>(_k1.Id)!.ArticleRef.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public void Bom_takes_manufacturer_reference_and_designation_from_the_database()
    {
        var nav = new NavigationService(_doc, _symbols, null, () => _articles);
        nav.Apply(nav.PlanBulkEdit(new[] { _k1.Id }, BulkEdit.Article, "LC1D09BL"));
        var table = new ReportService(_doc, _symbols, null, () => _articles).Run(ReportTemplates.Bom);

        string Cell(string field, int row = 0) => table.Rows[row].Cells[table.Columns.ToList().FindIndex(c => c.Field == field)].ToString()!;
        table.Rows.Count.Should().Be(1);
        Cell("reference").Should().Contain("LC1D09BL");
        Cell("manufacturer").Should().Contain("SCHNEIDER ELECTRIC");
        Cell("designation").Should().Contain("CONTACTEUR DE PUISSANCE 9A");
    }
}
