using FluentAssertions;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Reports;
using LammeCAD.Domain.Symbols;
using LammeCAD.Domain.Terminals;
using Xunit;

namespace LammeCAD.Domain.Tests;

/// <summary>Folios de fin de dossier : plan pur (sommaire seul, sources vides), empreinte, refus, détachement, déterminisme.</summary>
public class EndFolioGeneratorTests
{
    private sealed class EmptySource : IEndFolioSource
    {
        private static ReportTable Empty(string key) => new(key, key, ReportSource.Bom, default, default, default, default);
        public ReportTable Bom(IReadOnlyList<Entity> entities) => Empty("bom");
        public ReportTable Cables(IReadOnlyList<Entity> entities) => Empty("cables");
        public ConnectionReport Connections(IReadOnlyList<Entity> entities) => ConnectionLists.Build(entities, new InMemorySymbolCatalog(), PotentialResult.Empty);
    }

    private static List<Entity> Project(int folios) =>
        Enumerable.Range(1, folios).Select(i => (Entity)new Folio { Id = EntityId.New(), Name = $"F{i}", Number = i, Title = $"Titre {i}" }).ToList();

    private static EndFolioOptions Opt(params EndFolioKind[] kinds) => new() { Kinds = kinds.ToHashSet() };

    private static List<Entity> Apply(List<Entity> entities, EndFolioResult r) => r.Plan.ApplyTo(entities).ToList();

    [Fact]
    public void Summary_lists_every_folio_in_order_including_itself_and_is_marked()
    {
        var entities = Project(3);

        var r = EndFolioGenerator.Plan(entities, Opt(EndFolioKind.Summary), new EmptySource());
        var after = Apply(entities, r);

        var summary = after.OfType<Folio>().Single(f => EndFolioMarks.GroupOf(f) == "summary");
        summary.Number.Should().Be(4);
        summary.Properties.Should().ContainKey(EndFolioMarks.HashKey);
        EndFolioGenerator.PageOf(summary).Should().Be(1);
        EndFolioGenerator.IsGeneratedFolio(after.OfType<Folio>().First()).Should().BeFalse();
        var texts = after.OfType<TextItem>().Where(t => t.FolioId == summary.Id && t.Position.Y > 37).OrderBy(t => t.Position.Y).ThenBy(t => t.Position.X).Select(t => t.Text).ToList();
        texts.Should().Contain(new[] { "Titre 1", "Titre 2", "Titre 3" }).And.Contain(t => t.StartsWith("Liste des folios — 1/1"));
        r.Skipped.Should().BeEmpty();
    }

    [Fact]
    public void Plan_is_deterministic_and_a_fixed_point()
    {
        var entities = Project(2);
        var first = EndFolioGenerator.Plan(entities, Opt(EndFolioKind.Summary), new EmptySource());
        var again = EndFolioGenerator.Plan(entities, Opt(EndFolioKind.Summary), new EmptySource());
        first.Plan.Added.Select(e => e.Id).Should().Equal(again.Plan.Added.Select(e => e.Id));
        first.Plan.Added.Should().Equal(again.Plan.Added);

        var after = Apply(entities, first);
        EndFolioGenerator.Plan(after, Opt(EndFolioKind.Summary), new EmptySource()).Plan.IsEmpty.Should().BeTrue();
    }

    [Fact]
    public void Empty_sources_are_skipped_not_generated()
    {
        var r = EndFolioGenerator.Plan(Project(1), Opt(EndFolioKind.Bom, EndFolioKind.Cables, EndFolioKind.Wires, EndFolioKind.TerminalPlan), new EmptySource());

        r.Plan.IsEmpty.Should().BeTrue();
        r.Skipped.Should().BeEquivalentTo("bom", "cables", "wires");
    }

    [Fact]
    public void Content_hash_changes_with_any_text_or_position_and_ignores_input_order()
    {
        var f = EntityId.New();
        var a = new TextItem { Id = EntityId.New(), FolioId = f, Layer = "gen.end.x", Text = "A", Position = new Point2(1, 2) };
        var b = new GraphicShape { Id = EntityId.New(), FolioId = f, Layer = "gen.end.x", Kind = ShapeKind.Line, Points = ValueList.Of(new Point2(0, 0), new Point2(1, 1)) };
        var h = EndFolioGenerator.ContentHash(new FolioEntity[] { a, b });

        EndFolioGenerator.ContentHash(new FolioEntity[] { b, a }).Should().Be(h);
        EndFolioGenerator.ContentHash(new FolioEntity[] { a with { Text = "B" }, b }).Should().NotBe(h);
        EndFolioGenerator.ContentHash(new FolioEntity[] { a with { Position = new Point2(1, 2.0001) }, b }).Should().NotBe(h);
        EndFolioGenerator.ContentHash(new FolioEntity[] { a }).Should().NotBe(h, "une entité supprimée change l'empreinte");
    }

    [Fact]
    public void A_copied_folio_carrying_the_marks_is_not_a_generated_folio()
    {
        var generated = EndFolioGenerator.Plan(Project(1), Opt(EndFolioKind.Summary), new EmptySource()).Plan.Added.OfType<Folio>().Single();
        var copy = generated with { Id = EntityId.New() };

        EndFolioGenerator.IsGeneratedFolio(generated).Should().BeTrue();
        EndFolioGenerator.IsGeneratedFolio(copy).Should().BeFalse("seul l'identifiant dérivé du groupe fait un folio généré");
    }

    [Fact]
    public void Added_content_is_kept_and_a_legacy_edited_folio_is_refused_then_detached_keeping_ids_and_user_layers_and_the_new_group_gets_a_new_id_space()
    {
        var entities = Project(2);
        entities = Apply(entities, EndFolioGenerator.Plan(entities, Opt(EndFolioKind.Summary), new EmptySource()));
        var summary = entities.OfType<Folio>().Single(f => EndFolioMarks.GroupOf(f) == "summary");
        var mine = new TextItem { Id = EntityId.New(), FolioId = summary.Id, Layer = "Cablage", Text = "à la main", Position = new Point2(30, 30) };
        entities.Add(mine);

        var kept = EndFolioGenerator.Plan(entities, Opt(EndFolioKind.Summary), new EmptySource());
        kept.IsRefused.Should().BeFalse("un ajout fait à la main est conservé, il ne bloque plus la mise à jour");
        Apply(entities, kept).OfType<TextItem>().Should().Contain(t => t.Id == mine.Id);

        // folio ANCIEN (sans gen.items) dont le contenu généré a été retouché : refus, puis détachement sur demande
        summary = entities.OfType<Folio>().Single(f => f.Id == summary.Id);
        entities[entities.IndexOf(summary)] = summary with { Properties = summary.Properties.Without(EndFolioMarks.ItemsKey) };
        var generatedText = entities.OfType<TextItem>().First(t => t.FolioId == summary.Id && t.Id != mine.Id);
        entities[entities.IndexOf(generatedText)] = generatedText with { Text = "retouché" };
        var refused = EndFolioGenerator.Plan(entities, Opt(EndFolioKind.Summary), new EmptySource());
        refused.IsRefused.Should().BeTrue();
        refused.Plan.IsEmpty.Should().BeTrue();
        refused.Blocked.Should().ContainSingle(m => m.Folio == summary.Id && m.Reason == "modified");

        var detached = EndFolioGenerator.Plan(entities, Opt(EndFolioKind.Summary) with { Detach = true }, new EmptySource());
        var after = Apply(entities, detached);
        after.OfType<Folio>().Count(f => EndFolioMarks.GroupOf(f) == "summary~1").Should().Be(1, "nouvel espace d'identifiants pour le groupe régénéré");
        after.OfType<Folio>().Count().Should().Be(4, "deux folios dessinés, le folio détaché et le nouveau sommaire");
        var old = after.OfType<Folio>().Single(f => f.Title.StartsWith("Liste des folios") && !EndFolioGenerator.IsGeneratedFolio(f));
        old.Id.Should().Be(summary.Id, "le folio détaché garde son identifiant");
        after.OfType<TextItem>().Single(t => t.Id == mine.Id).Layer.Should().Be("Cablage", "le contenu de l'utilisateur garde identifiant et calque");
        after.OfType<TextItem>().Where(t => t.FolioId == old.Id && t.Id != mine.Id).Should().OnlyContain(t => t.Layer == "0", "le contenu généré passe sur un calque ordinaire");
        EndFolioGenerator.FindModified(after).Should().BeEmpty();
    }

    [Fact]
    public void A_user_edited_title_is_kept_and_other_generators_layers_are_untouched()
    {
        var entities = Project(1);
        entities = Apply(entities, EndFolioGenerator.Plan(entities, Opt(EndFolioKind.Summary), new EmptySource()));
        var summary = entities.OfType<Folio>().Single(f => EndFolioMarks.GroupOf(f) == "summary");
        entities[entities.IndexOf(summary)] = summary with { Title = "Sommaire du dossier" };

        var after = Apply(entities, EndFolioGenerator.Plan(entities, Opt(EndFolioKind.Summary), new EmptySource()));

        after.OfType<Folio>().Single(f => EndFolioMarks.GroupOf(f) == "summary").Title.Should().Be("Sommaire du dossier");
        GeneratedContent.IsGenerated(after.OfType<TextItem>().First(t => t.FolioId == summary.Id)).Should().BeTrue("calque gen.* : exclu des rapports et comptes");
    }

    [Theory]
    [InlineData(420, 297, 110)]
    [InlineData(420, 297, 200)]
    public void A_format_that_cannot_hold_two_rows_is_refused_cleanly(double width, double height, double rowHeight)
    {
        var act = () => EndFolioGenerator.Plan(Project(2), Opt(EndFolioKind.Summary) with { Format = new GeneratedFolioOptions(width, height, rowHeight) }, new EmptySource());

        act.Should().Throw<ArgumentException>().WithMessage("*trop petit*");
    }

    [Theory]
    [InlineData(100, 3)]     // 2 lignes par page : s = M pages
    [InlineData(110, 4)]
    public void Summary_pagination_is_computed_directly_for_very_small_pages(double height, int rowsPerPage)
    {
        var entities = Project(100);
        var format = new GeneratedFolioOptions(297, height);

        var r = EndFolioGenerator.Plan(entities, Opt(EndFolioKind.Summary) with { Format = format }, new EmptySource());
        var after = Apply(entities, r);

        int p = EndFolioDrawing.RowsPerPage(format);
        p.Should().BeInRange(2, 5);
        int s = (100 + p - 2) / (p - 1);
        after.OfType<Folio>().Count(f => EndFolioMarks.GroupOf(f) is { } g && g.StartsWith("summary")).Should().Be(s, "s = ⌈M / (P − 1)⌉ : le plus petit nombre de pages du sommaire qui se liste lui-même");
        var cells = after.OfType<TextItem>().Where(t => t.Position.Y > 37).ToList();
        cells.Where(t => t.Position.X == cells.Min(c => c.Position.X) && int.TryParse(t.Text, out _)).Should().HaveCount(100 + s);
        _ = rowsPerPage;
    }

    [Fact]
    public void Content_hash_sees_arc_angles()
    {
        var f = EntityId.New();
        var arc = new GraphicShape { Id = EntityId.New(), FolioId = f, Layer = "gen.end.x", Kind = ShapeKind.Arc, Points = ValueList.Of(new Point2(0, 0)), Radius = 5, StartAngle = 10, SweepAngle = 90 };

        EndFolioGenerator.ContentHash(new FolioEntity[] { arc with { SweepAngle = 91 } }).Should().NotBe(EndFolioGenerator.ContentHash(new FolioEntity[] { arc }));
        EndFolioGenerator.ContentHash(new FolioEntity[] { arc with { StartAngle = 11 } }).Should().NotBe(EndFolioGenerator.ContentHash(new FolioEntity[] { arc }));
    }

    [Fact]
    public void Folios_with_equal_numbers_are_ordered_by_name_then_id()
    {
        var a = new Folio { Id = EntityId.New(), Name = "B", Number = 1 };
        var b = new Folio { Id = EntityId.New(), Name = "A", Number = 1 };
        var entities = new List<Entity> { a, b };

        var r = EndFolioGenerator.Plan(entities, Opt(EndFolioKind.Summary), new EmptySource());
        var after = Apply(entities, r);

        var texts = after.OfType<TextItem>().ToList();
        texts.Single(t => t.Text == "A").Position.Y.Should().BeLessThan(texts.Single(t => t.Text == "B").Position.Y);
    }
}
