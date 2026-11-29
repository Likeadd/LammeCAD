using FluentAssertions;
using VoltCAD.Domain;
using VoltCAD.Domain.Entities;
using VoltCAD.Domain.Geometry;
using VoltCAD.Domain.Potentials;
using VoltCAD.Domain.Reports;
using VoltCAD.Domain.Symbols;
using VoltCAD.Domain.Terminals;
using Xunit;

namespace VoltCAD.Domain.Tests;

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
        var texts = after.OfType<TextItem>().Where(t => t.FolioId == summary.Id && t.Position.Y > 46).OrderBy(t => t.Position.Y).ThenBy(t => t.Position.X).Select(t => t.Text).ToList();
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
    public void Added_content_is_refused_then_detached_with_new_identifiers_and_the_user_layer()
    {
        var entities = Project(2);
        entities = Apply(entities, EndFolioGenerator.Plan(entities, Opt(EndFolioKind.Summary), new EmptySource()));
        var summary = entities.OfType<Folio>().Single(f => EndFolioMarks.GroupOf(f) == "summary");
        entities.Add(new TextItem { Id = EntityId.New(), FolioId = summary.Id, Layer = "0", Text = "à la main", Position = new Point2(30, 30) });

        var refused = EndFolioGenerator.Plan(entities, Opt(EndFolioKind.Summary), new EmptySource());
        refused.IsRefused.Should().BeTrue();
        refused.Plan.IsEmpty.Should().BeTrue();
        refused.Blocked.Should().ContainSingle(m => m.Folio == summary.Id && m.Reason == "added");

        var detached = EndFolioGenerator.Plan(entities, Opt(EndFolioKind.Summary) with { Detach = true }, new EmptySource());
        var after = Apply(entities, detached);
        after.OfType<Folio>().Count(f => EndFolioMarks.GroupOf(f) == "summary").Should().Be(1);
        after.OfType<Folio>().Count().Should().Be(4, "deux folios dessinés, le folio détaché et le nouveau sommaire");
        var old = after.OfType<Folio>().Single(f => f.Title.StartsWith("Liste des folios") && !EndFolioGenerator.IsGeneratedFolio(f));
        after.OfType<TextItem>().Where(t => t.FolioId == old.Id).Should().Contain(t => t.Text == "à la main").And.OnlyContain(t => t.Layer == "0");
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
}
