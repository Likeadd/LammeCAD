using FluentAssertions;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Terminals;
using Xunit;
using static LammeCAD.Domain.Tests.Terminals.ElecKit;

namespace LammeCAD.Domain.Tests.Terminals;

public class TerminalFolioTests
{
    private static GeneratedFolioPlan Plan(List<Entity> es, EntityId strip, GeneratedFolioOptions? o = null) =>
        TerminalStripFolioGenerator.Plan(es, strip, ConnectionLists.Build(es, Catalog, Pots(es)), o);

    private static (List<Entity> Es, TerminalStrip X1, Terminal[] T) Numbered()
    {
        var (es, x1, t, _) = GoldenX1();
        return (TerminalNumbering.Plan(es).ApplyTo(es).ToList(), x1, t);
    }

    [Fact]
    public void Golden_X1_generates_one_terminal_folio_with_rows_bridges_and_texts()
    {
        var (es, x1, _) = Numbered();
        var plan = Plan(es, x1.Id);
        plan.Updated.Should().BeEmpty();
        plan.Removed.Should().BeEmpty();
        var folio = plan.Added.OfType<Folio>().Should().ContainSingle().Subject;
        folio.Kind.Should().Be(FolioKind.Terminal);
        folio.Number.Should().Be(2, "après le plus grand numéro existant");
        folio.Name.Should().Be("X1 1/1");
        var content = plan.Added.OfType<FolioEntity>().ToList();
        content.Should().OnlyContain(e => e.FolioId == folio.Id && e.Layer == TerminalStripFolioGenerator.LayerOf(x1.Id));
        content.OfType<GraphicShape>().Count(s => s.Kind == ShapeKind.Rect).Should().Be(13, "12 bornes dont une à deux niveaux");
        var texts = content.OfType<TextItem>().Select(t => t.Text).ToList();
        texts.Should().Contain(new[] { "5.1", "5.2", "12", "Q1:2", "M1:U", "M2:U", "réserve", "12" });
        content.OfType<GraphicShape>().Count(s => s.Kind == ShapeKind.Circle && s.Filled).Should().Be(5, "ponts 1-2-3 et 7-8");
        content.OfType<GraphicShape>().Count(s => s.Kind == ShapeKind.Line).Should().Be(1 + 2 + 1, "règle d'en-tête + traits de ponts");
    }

    [Fact]
    public void Regeneration_is_idempotent_and_does_not_duplicate()
    {
        var (es, x1, _) = Numbered();
        var applied = Plan(es, x1.Id).ApplyTo(es).ToList();
        Plan(applied, x1.Id).IsEmpty.Should().BeTrue();
        applied.OfType<Folio>().Should().HaveCount(2);
    }

    [Fact]
    public void Changes_update_in_place_and_shrinking_removes_pages_but_keeps_user_content()
    {
        var (es, x1, t) = Numbered();
        var small = new GeneratedFolioOptions(RowHeight: 40);       // (297 − 60) / 40 = 5 lignes par page → 13 lignes = 3 pages
        var applied = Plan(es, x1.Id, small).ApplyTo(es).ToList();
        var pages = applied.OfType<Folio>().Where(f => f.Kind == FolioKind.Terminal).OrderBy(f => f.Number).ToList();
        pages.Select(f => f.Name).Should().Equal("X1 1/3", "X1 2/3", "X1 3/3");
        pages.Select(f => f.Number).Should().Equal(2, 3, 4);

        // l'utilisateur annote la page 2 ; on retire 8 bornes → 1 page
        var note = new TextItem { Id = EntityId.New(), FolioId = pages[1].Id, Text = "annotation" };
        applied.Add(note);
        var drop = Enumerable.Range(5, 8).Select(i => t[i].Id).ToHashSet();
        var shrunk = applied.Where(e => !drop.Contains(e.Id)).ToList();
        var plan = Plan(shrunk, x1.Id, small);
        plan.Removed.Should().Contain(pages[2].Id).And.NotContain(pages[1].Id, "page portant du contenu utilisateur");
        plan.Updated.OfType<Folio>().Single(f => f.Id == pages[0].Id).Name.Should().Be("X1 1/1");
        var after = plan.ApplyTo(shrunk).ToList();
        after.Should().Contain(note);
        after.OfType<FolioEntity>().Where(e => e.FolioId == pages[1].Id).Should().ContainSingle().Which.Should().Be(note);
        Plan(after, x1.Id, small).IsEmpty.Should().BeTrue();
    }

    [Fact]
    public void Empty_or_missing_strip_removes_generated_folios()
    {
        var (es, x1, _) = Numbered();
        var applied = Plan(es, x1.Id).ApplyTo(es).ToList();
        var withoutTerminals = applied.Where(e => e is not Terminal).ToList();
        var plan = Plan(withoutTerminals, x1.Id);
        plan.Added.Should().BeEmpty();
        plan.ApplyTo(withoutTerminals).OfType<Folio>().Should().ContainSingle("seul le folio de schéma reste");
        Plan(es, EntityId.New()).IsEmpty.Should().BeTrue();
    }

    [Fact]
    public void User_folio_holding_an_entity_of_the_generated_layer_is_never_removed()
    {
        var (es, x1, _) = Numbered();
        var applied = Plan(es, x1.Id).ApplyTo(es).ToList();
        var generated = applied.OfType<Folio>().Single(f => f.Kind == FolioKind.Terminal);
        var notes = new Folio { Id = EntityId.New(), Number = 50, Name = "Notes", Kind = FolioKind.Terminal };
        var copy = new TextItem { Id = EntityId.New(), FolioId = notes.Id, Layer = TerminalStripFolioGenerator.LayerOf(x1.Id), Text = "copie" };
        applied.AddRange(new Entity[] { notes, copy });

        Plan(applied, x1.Id).IsEmpty.Should().BeTrue("l'entité du calque sur un folio utilisateur n'appartient pas au générateur");
        var withoutTerminals = applied.Where(e => e is not Terminal).ToList();
        var plan = Plan(withoutTerminals, x1.Id);
        plan.Removed.Should().Contain(generated.Id).And.NotContain(notes.Id).And.NotContain(copy.Id);
        plan.ApplyTo(withoutTerminals).Should().Contain(new Entity[] { notes, copy });
    }

    [Fact]
    public void Regeneration_keeps_revision_grid_and_custom_title_of_generated_folios()
    {
        var (es, x1, t) = Numbered();
        var small = new GeneratedFolioOptions(RowHeight: 40);
        var applied = Plan(es, x1.Id, small).ApplyTo(es).ToList();
        var pages = applied.OfType<Folio>().Where(f => f.Kind == FolioKind.Terminal).OrderBy(f => f.Number).ToList();
        var p1 = pages[0] with { Revision = "B", Columns = 12, Rows = 6, Title = "Armoire client — borniers" };
        var p2 = pages[1] with { Revision = "C" };
        applied = applied.Select(e => e.Id == p1.Id ? p1 : e.Id == p2.Id ? p2 : e).ToList();
        Plan(applied, x1.Id, small).IsEmpty.Should().BeTrue();

        var drop = Enumerable.Range(9, 4).Select(i => t[i].Id).ToHashSet();   // 13 → 9 lignes : 2 pages
        var plan = Plan(applied.Where(e => !drop.Contains(e.Id)).ToList(), x1.Id, small);
        var u1 = plan.Updated.OfType<Folio>().Single(f => f.Id == p1.Id);
        u1.Should().Be(p1 with { Name = "X1 1/2" }, "seuls les champs du générateur changent ; titre personnalisé conservé");
        plan.Updated.OfType<Folio>().Single(f => f.Id == p2.Id).Should().Be(p2 with { Name = "X1 2/2", Title = "Bornier X1 — page 2/2" });
    }

    [Theory]
    [InlineData(1e12)]
    [InlineData(1e300)]
    public void Extreme_folio_height_paginates_without_exception(double height)
    {
        var (es, x1, _) = Numbered();
        var plan = Plan(es, x1.Id, new GeneratedFolioOptions(Height: height));
        plan.Added.OfType<Folio>().Should().ContainSingle();
    }

    [Fact]
    public void Invalid_options_are_rejected()
    {
        var (es, x1, _) = Numbered();
        FluentActions.Invoking(() => Plan(es, x1.Id, new GeneratedFolioOptions(RowHeight: double.NaN))).Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Many_targets_on_one_side_are_abbreviated_in_the_folio()
    {
        var f = F();
        var x1 = Strip("X1");
        var s = S(f, Term, 50, 100);
        // borne → bus horizontal (y = 110) → 9 dérivations vers Q1…Q9
        var es = new List<Entity> { f, x1, s, T(x1, L(s)) with { Number = "1" }, W(f, 50, 105, 50, 110), W(f, 50, 110, 250, 110) };
        for (int i = 0; i < 9; i++)
        {
            double x = 70 + (20 * i);
            es.Add(S(f, Dev, x, 125, $"Q{i + 1}"));
            es.Add(W(f, x, 110, x, 115));
        }
        var to = Plan(es, x1.Id).Added.OfType<TextItem>().Single(x => x.Text.StartsWith("Q1:1")).Text;
        to.Should().Be("Q1:1, Q2:1, Q3:1, Q4:1 … (+5)");
    }
}
