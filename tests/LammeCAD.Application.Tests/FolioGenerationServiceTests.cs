using FluentAssertions;
using LammeCAD.Application.Generation;
using LammeCAD.Application.Macros;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Exchange;
using LammeCAD.Domain.Macros;
using Xunit;

namespace LammeCAD.Application.Tests;

/// <summary>Génération de folios depuis un tableau : variables, placement automatique, repérage, une seule étape d'annulation, aperçu sans effet.</summary>
public class FolioGenerationServiceTests
{
    private static readonly string Direct = StarterMacros.DirectStarter;

    private static FolioGenerationService Svc(MacroEnv t) =>
        new(t.Doc, t.Catalog, t.Svc, n => StarterMacros.Find(n) is { } m ? Result<Macro, string>.Ok(m) : Result<Macro, string>.Fail("inconnue : " + n));

    private static TabularTable Table(string[] header, params string[][] rows) =>
        new(header.ToValueList(), rows.Select((r, i) => new TabularLine(i + 2, r.ToValueList())).ToValueList(),
            new TabularSource("t.csv", "csv", "utf-8", ';', null, ValueList<ImportMessage>.Empty));

    private static string[] Row(string macro, string depart) => new[] { macro, depart, "1,5", "2,5" };

    private static readonly string[] Header = { "Macro", "{DEPART}", "Puissance", "Section" };

    [Fact]
    public void Rows_dropped_while_reading_are_counted_as_errors_never_lost_silently()
    {
        var t = new MacroEnv();
        var table = Table(Header, Row(Direct, "M1"), Row(Direct, "M3")) with
        {
            Source = new TabularSource("t.xlsx", "xlsx", "", null, "Feuil1", ValueList.Of(new ImportMessage(3, "Puissance", ImportSeverity.Error, "formula", "formule refusée"))),
        };
        var plan = Svc(t).Plan(table);
        plan.Rows.Select(r => r.Line).Should().Equal(2, 3, 3);
        var result = Svc(t).Preview(plan);
        result.Errors.Should().Be(1, "la ligne à formule est signalée");
        result.Describe().Should().Contain("formule refusée");
    }

    [Fact]
    public void Variables_come_from_columns_and_empty_cells_keep_the_macro_default()
    {
        var t = new MacroEnv();
        var plan = Svc(t).Plan(Table(Header, new[] { Direct, "Pompe P1", "", "4" }));
        plan.Rows.Should().ContainSingle().Which.Values.Should().BeEquivalentTo(new Dictionary<string, string> { ["DEPART"] = "Pompe P1", ["SECTION"] = "4" });
        var result = Svc(t).Apply(plan);
        result.Applied.Should().BeTrue();
        t.Doc.All<TextItem>().Should().Contain(x => x.Text == "Pompe P1");
        t.Doc.All<Cable>().Should().OnlyContain(c => c.CrossSection == 4);
    }

    [Fact]
    public void Macros_are_placed_side_by_side_and_a_new_folio_starts_when_the_next_does_not_fit()
    {
        var t = new MacroEnv();
        var rows = Enumerable.Range(1, 9).Select(i => Row(Direct, "M" + i)).ToArray();
        var plan = Svc(t).Plan(Table(Header, rows));
        plan.ValidRows.Should().Be(9);
        var perFolio = plan.Rows.GroupBy(r => r.FolioIndex).OrderBy(g => g.Key).ToList();
        perFolio.Count.Should().BeGreaterThan(1);
        perFolio[0].Count().Should().BeGreaterThan(1);
        foreach (var g in perFolio) g.Select(r => r.Offset.X).Should().BeInAscendingOrder().And.OnlyHaveUniqueItems();
        plan.Rows.Select(r => r.Offset.X).Where(x => x % 5 != 0).Should().BeEmpty("décalages accrochés à la grille");
    }

    [Fact]
    public void Apply_creates_folios_and_distinct_tags_in_one_undo_step()
    {
        var t = new MacroEnv();
        var before = t.Snapshot();
        var rows = Enumerable.Range(1, 6).Select(i => Row(Direct, "M" + i)).ToArray();
        var plan = Svc(t).Plan(Table(Header, rows));
        int steps = t.Doc.UndoHistory.Count;
        var result = Svc(t).Apply(plan);

        result.Applied.Should().BeTrue();
        result.Inserted.Should().Be(6);
        t.Doc.UndoHistory.Count.Should().Be(steps + 1);
        t.Doc.Folios.Count().Should().Be(1 + result.Folios.Count);
        t.Doc.All<Component>().Select(c => c.Tag).Where(x => x.Length > 0).Should().OnlyHaveUniqueItems().And.HaveCount(30);
        result.Rows.Should().OnlyContain(r => r.Tags.Count >= 2);

        t.Doc.Undo();
        t.Snapshot().Should().Equal(before);
        t.Doc.Redo();
        t.Doc.Folios.Count().Should().Be(1 + result.Folios.Count);
    }

    [Fact]
    public void Preview_runs_the_same_insertions_but_leaves_the_document_untouched()
    {
        var t = new MacroEnv();
        var before = t.Snapshot();
        var plan = Svc(t).Plan(Table(Header, Row(Direct, "M1"), Row(Direct, "M2")));
        var preview = Svc(t).Preview(plan);
        preview.Applied.Should().BeFalse();
        preview.Inserted.Should().Be(2);
        preview.Folios.Should().HaveCount(1);
        preview.Describe().Should().Contain("M").And.Contain("Q1").And.Contain("Q2");
        t.Snapshot().Should().Equal(before);
        t.Doc.CanUndo.Should().BeFalse();
    }

    [Fact]
    public void Bad_rows_are_reported_per_line_and_the_others_are_generated()
    {
        var t = new MacroEnv();
        var plan = Svc(t).Plan(Table(Header,
            Row(Direct, "M1"),
            Row("Macro fantôme", "M2"),
            new[] { "", "M3", "", "" },
            new[] { Direct, "M4\u0001", "", "" },
            new[] { Direct, "M5", "", "abc" }));
        plan.Rows.Where(r => r.Error != null).Select(r => r.Line).Should().Equal(3, 4, 5);
        var result = Svc(t).Apply(plan);
        result.Applied.Should().BeTrue();
        result.Rows.Where(r => r.Error != null).Select(r => r.Line).Should().Equal(3, 4, 5, 6);   // section illisible refusée à l'insertion
        result.Rows.Single(r => r.Line == 6).Error.Should().Contain("abc");
        result.Inserted.Should().Be(1);
        t.Doc.Folios.Count().Should().Be(2, "un seul folio : la ligne refusée n en ajoute pas");
    }

    [Fact]
    public void Without_a_macro_column_the_default_macro_is_used_and_without_either_nothing_is_generated()
    {
        var t = new MacroEnv();
        var table = Table(new[] { "DEPART" }, new[] { "Moteur 1" });
        Svc(t).Plan(table).Rows.Should().BeEmpty();
        Svc(t).Plan(table).Messages.Should().ContainSingle();
        var plan = Svc(t).Plan(table, new GenerationOptions(Direct));
        plan.ValidRows.Should().Be(1);
        Svc(t).Apply(plan).Applied.Should().BeTrue();
    }

    [Fact]
    public void Nothing_to_generate_writes_nothing_and_unknown_columns_are_noted()
    {
        var t = new MacroEnv();
        var plan = Svc(t).Plan(Table(new[] { "Macro", "Colonne inconnue" }, new[] { "?", "x" }));
        plan.CanApply.Should().BeFalse();
        plan.Messages.Should().ContainSingle(m => m.Text.Contains("Colonne inconnue"));
        Svc(t).Apply(plan).Applied.Should().BeFalse();
        t.Doc.CanUndo.Should().BeFalse();
    }

    [Fact]
    public void More_than_the_row_limit_is_refused()
    {
        var t = new MacroEnv();
        var rows = Enumerable.Range(0, FolioGenerationService.MaxRows + 1).Select(i => Row(Direct, "M")).ToArray();
        var plan = Svc(t).Plan(Table(Header, rows));
        plan.Rows.Should().BeEmpty();
        plan.Messages.Should().ContainSingle();
    }

    [Fact]
    public void Apply_inside_an_open_transaction_is_refused()
    {
        var t = new MacroEnv();
        var plan = Svc(t).Plan(Table(Header, Row(Direct, "M1")));
        using var tx = t.Doc.Begin("autre");
        Svc(t).Apply(plan).Applied.Should().BeFalse();
    }
}
