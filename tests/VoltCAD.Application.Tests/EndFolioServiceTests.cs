using FluentAssertions;
using VoltCAD.Application.Reports;
using VoltCAD.Domain.Entities;
using VoltCAD.Domain.Geometry;
using VoltCAD.Domain.Reports;
using VoltCAD.Domain.Terminals;
using VoltCAD.TestSupport;
using Xunit;

namespace VoltCAD.Application.Tests;

/// <summary>Folios générés de fin de dossier (P20/b) : génération, mise à jour sans doublon, une étape d'annulation, refus des folios modifiés à la main.</summary>
public sealed class EndFolioServiceTests
{
    private static EndFolioRequest All(EntityId? after = null, GeneratedFolioOptions? format = null) => new(EndFolioRequest.AllKinds, after, Format: format);

    private static List<TextItem> Texts(EndFolioProject p, Folio f) => p.Doc.EntitiesOf(f.Id).OfType<TextItem>().ToList();

    [Fact]
    public void Generates_every_type_in_one_undo_step_at_the_end_with_marks()
    {
        var p = new EndFolioProject();
        int drawn = p.Doc.Folios.Count();
        var before = p.Snapshot();
        int steps = p.Doc.UndoHistory.Count;

        var outcome = p.Service.Generate(All());

        outcome.Changes.Should().BeGreaterThan(0);
        outcome.Result.IsRefused.Should().BeFalse();
        p.Doc.UndoHistory.Count.Should().Be(steps + 1, "une seule étape d'annulation");
        p.GroupFolios("summary").Should().HaveCount(1);
        p.GroupFolios(p.StripGroup(p.X1)).Should().HaveCount(2, "30 bornes sur 2 folios en A3");
        p.GroupFolios(p.StripGroup(p.X2)).Should().HaveCount(1);
        p.GroupFolios("bom").Should().NotBeEmpty();
        p.GroupFolios("cables").Should().HaveCount(1);
        p.GroupFolios("wires").Should().HaveCount(3, "80 fils à 34 lignes par page (au-dessus du cartouche)");
        var generated = p.Doc.Folios.Where(EndFolioGenerator.IsGeneratedFolio).ToList();
        generated.Should().OnlyContain(f => f.Properties.ContainsKey(EndFolioMarks.HashKey) && f.Width == 420 && f.Height == 297);
        p.Doc.Folios.Select(f => f.Number).Should().Equal(Enumerable.Range(1, p.Doc.Folios.Count()), "numérotation continue");
        p.Doc.Folios.Take(drawn).Should().OnlyContain(f => !EndFolioGenerator.IsGeneratedFolio(f), "folios dessinés en tête");
        EndFolioGenerator.FindModified(p.Doc.Entities.ToList()).Should().BeEmpty();

        p.Doc.Undo();
        p.Snapshot().Should().BeEquivalentTo(before, "l'annulation restaure l'état exact en une étape");
        p.Doc.Redo();
        p.Doc.Folios.Count().Should().Be(drawn + generated.Count);
    }

    [Fact]
    public void Update_without_change_writes_nothing_and_duplicates_nothing()
    {
        var p = new EndFolioProject();
        p.Service.Generate(All());
        var state = p.Snapshot();
        int steps = p.Doc.UndoHistory.Count;

        var again = p.Service.Generate(All());
        var update = p.Service.Generate(new EndFolioRequest(EndFolioRequest.AllKinds, Update: true));

        again.Changes.Should().Be(0);
        update.Changes.Should().Be(0);
        p.Doc.UndoHistory.Count.Should().Be(steps, "aucune étape d'annulation inutile");
        p.Snapshot().Should().BeEquivalentTo(state);
    }

    [Fact]
    public void Update_follows_the_data_and_pages_are_added_without_duplicates()
    {
        var p = new EndFolioProject();
        p.Service.Generate(All());
        p.GroupFolios(p.StripGroup(p.X1)).Should().HaveCount(2);

        p.Terminals.AddTerminals(p.X1.Id, 25);   // 55 bornes : 3 pages
        var update = p.Service.Generate(new EndFolioRequest(EndFolioRequest.AllKinds, Update: true));

        update.Changes.Should().BeGreaterThan(0);
        p.GroupFolios(p.StripGroup(p.X1)).Should().HaveCount(3);
        p.Doc.Folios.Select(f => f.Number).Should().Equal(Enumerable.Range(1, p.Doc.Folios.Count()));
        p.Doc.Folios.GroupBy(f => f.Id).Should().OnlyContain(g => g.Count() == 1);
        p.Doc.Folios.Where(EndFolioGenerator.IsGeneratedFolio).Select(f => f.Name).Should().OnlyHaveUniqueItems();
        // le sommaire liste tous les folios, y compris les folios générés
        var summary = p.GroupFolios("summary").Single();
        var rows = Texts(p, summary).Where(t => t.Position.Y > 46).ToList();
        var numbers = rows.Where(t => t.Position.X == rows.Min(r => r.Position.X)).OrderBy(t => t.Position.Y).Select(t => t.Text).ToList();
        numbers.Should().Equal(p.Doc.Folios.OrderBy(f => f.Number).Select(f => f.Number.ToString()), "une ligne de numéro par folio, générés compris");

        p.Doc.Undo();
        p.GroupFolios(p.StripGroup(p.X1)).Should().HaveCount(2, "la mise à jour s'annule en une étape");
    }

    [Fact]
    public void New_folios_are_placed_after_the_chosen_folio_and_numbering_stays_continuous()
    {
        var p = new EndFolioProject();
        using (var tx = p.Doc.Begin("folio 2")) { tx.Add(new Folio { Id = EntityId.New(), Name = "Schéma 2", Number = 2 }); tx.Commit(); }

        p.Service.Generate(new EndFolioRequest(new HashSet<EndFolioKind> { EndFolioKind.Summary, EndFolioKind.Cables }, After: p.Folio));

        var order = p.Doc.Folios.OrderBy(f => f.Number).ToList();
        order.Select(f => f.Number).Should().Equal(Enumerable.Range(1, order.Count));
        order[0].Id.Should().Be(p.Folio);
        EndFolioMarks.GroupOf(order[1]).Should().Be("summary");
        EndFolioMarks.GroupOf(order[2]).Should().Be("cables");
        order[3].Name.Should().Be("Schéma 2", "le folio dessiné suivant est décalé, pas écrasé");
    }

    [Fact]
    public void A_generated_folio_modified_by_hand_is_refused_without_writing_anything()
    {
        var p = new EndFolioProject();
        p.Service.Generate(All());
        var bom = p.GroupFolios("bom").First();
        using (var tx = p.Doc.Begin("annotation")) { tx.Add(new TextItem { Id = EntityId.New(), FolioId = bom.Id, Layer = "0", Position = new Point2(40, 200), Text = "À vérifier" }); tx.Commit(); }
        var state = p.Snapshot();
        var revision = p.Doc.Revision;

        var outcome = p.Service.Generate(new EndFolioRequest(EndFolioRequest.AllKinds, Update: true));

        outcome.Result.IsRefused.Should().BeTrue();
        outcome.Changes.Should().Be(0);
        outcome.Result.Blocked.Should().ContainSingle(m => m.Folio == bom.Id && m.Group == "bom" && m.Reason == "added");
        p.Doc.Revision.Should().Be(revision);
        p.Snapshot().Should().BeEquivalentTo(state);
    }

    [Fact]
    public void Editing_a_generated_entity_also_counts_as_a_manual_modification()
    {
        var p = new EndFolioProject();
        p.Service.Generate(All());
        var cables = p.GroupFolios("cables").Single();
        var text = Texts(p, cables).First(t => t.Text.StartsWith("W01", StringComparison.Ordinal));
        using (var tx = p.Doc.Begin("édition")) { tx.Update(text with { Text = "W01 modifié" }); tx.Commit(); }

        var outcome = p.Service.Generate(All());

        outcome.Result.IsRefused.Should().BeTrue();
        outcome.Result.Blocked.Should().ContainSingle(m => m.Folio == cables.Id && m.Reason == "modified");
    }

    [Fact]
    public void Detaching_keeps_the_modified_folio_as_a_drawn_folio_and_generates_a_fresh_one()
    {
        var p = new EndFolioProject();
        p.Service.Generate(All());
        var wires = p.GroupFolios("wires").First();
        var wiresCount = p.GroupFolios("wires").Count;
        var contentCount = p.Doc.EntitiesOf(wires.Id).Count();
        using (var tx = p.Doc.Begin("annotation")) { tx.Add(new TextItem { Id = EntityId.New(), FolioId = wires.Id, Layer = "0", Position = new Point2(40, 200), Text = "note" }); tx.Commit(); }
        int steps = p.Doc.UndoHistory.Count;

        var outcome = p.Service.Generate(All() with { Detach = true });

        outcome.Result.IsRefused.Should().BeFalse();
        outcome.Result.Detached.Should().NotBeEmpty();
        p.Doc.UndoHistory.Count.Should().Be(steps + 1);
        EndFolioGenerator.IsGeneratedFolio(p.Doc.Get<Folio>(wires.Id)!).Should().BeTrue("le nouveau groupe réutilise les identifiants dérivés, l'ancien folio a changé d'identifiant");
        var detached = p.Doc.Folios.Where(f => !EndFolioGenerator.IsGeneratedFolio(f) && f.Name.StartsWith("Tableau", StringComparison.Ordinal)).OrderBy(f => f.Name).ToList();
        detached.Should().HaveCount(wiresCount, "toutes les pages du groupe sont détachées, aucune n'est écrasée");
        detached.Should().NotContain(f => f.Id == wires.Id);
        p.Doc.EntitiesOf(detached[0].Id).Count().Should().Be(contentCount + 1);
        p.Doc.EntitiesOf(detached[0].Id).OfType<TextItem>().Should().Contain(t => t.Text == "note", "le contenu ajouté à la main est conservé");
        p.Doc.EntitiesOf(detached[0].Id).OfType<FolioEntity>().Should().OnlyContain(e => e.Layer == "0", "le contenu détaché n'est plus du contenu généré");
        p.GroupFolios("wires").Should().HaveCount(wiresCount, "un nouveau groupe est généré");
        EndFolioGenerator.FindModified(p.Doc.Entities.ToList()).Should().BeEmpty();
    }

    [Fact]
    public void Tables_are_paginated_to_the_format_with_repeated_headers()
    {
        var p = new EndFolioProject();
        p.Service.Generate(new EndFolioRequest(new HashSet<EndFolioKind> { EndFolioKind.Wires }, Format: new GeneratedFolioOptions(297, 210)));

        var pages = p.GroupFolios("wires");
        pages.Should().HaveCount(5, "80 fils à ⌊(210 − 47 − 45) / 6⌋ = 19 lignes par page de 297 × 210");
        pages.Should().OnlyContain(f => f.Width == 297 && f.Height == 210);
        foreach (var f in pages)
        {
            var heads = Texts(p, f).Where(t => t.Position.Y < 46 && t.Position.Y > 25 && t.Height == 3).ToList();
            heads.Should().HaveCount(6, "en-têtes répétés sur chaque page");
            Texts(p, f).Max(t => t.Position.X).Should().BeLessThan(297 - 14, "les colonnes tiennent dans le format");
        }
        var numbers = pages.SelectMany(f => Texts(p, f)).Where(t => t.Position.Y > 45 && t.Position.X < 20).Select(t => t.Text).ToList();
        numbers.Should().HaveCount(80).And.OnlyHaveUniqueItems();
    }

    [Fact]
    public void Terminal_plan_shows_numbers_connections_and_folio_columns()
    {
        var p = new EndFolioProject();
        p.Service.Generate(new EndFolioRequest(new HashSet<EndFolioKind> { EndFolioKind.TerminalPlan }));

        var page = p.GroupFolios(p.StripGroup(p.X1)).First();
        var texts = Texts(p, page);
        texts.Select(t => t.Text).Should().Contain(new[] { "1", "2", "3" }, "numéros de bornes");
        texts.Should().Contain(t => t.Text.Contains(" /1.") && t.Angle != 0, "cibles amont/aval avec folio.colonne, en texte vertical");
        p.Doc.EntitiesOf(page.Id).OfType<GraphicShape>().Should().Contain(s => s.Kind == ShapeKind.Rect, "boîtes de la réglette");
    }

    [Fact]
    public void Regeneration_is_a_fixed_point()
    {
        var p = new EndFolioProject();
        p.Service.Generate(All());

        p.Service.Preview(All()).Plan.IsEmpty.Should().BeTrue();
    }
}
