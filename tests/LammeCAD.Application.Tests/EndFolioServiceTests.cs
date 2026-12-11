using FluentAssertions;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Reports;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Reports;
using LammeCAD.Domain.Terminals;
using LammeCAD.TestSupport;
using Xunit;

namespace LammeCAD.Application.Tests;

/// <summary>Folios générés de fin de dossier (P20/b) : génération, mise à jour sans doublon, numéros jamais décalés, refus et détachement, contenu des tableaux.</summary>
public sealed class EndFolioServiceTests
{
    private static EndFolioRequest All(EntityId? after = null, GeneratedFolioOptions? format = null) => new(EndFolioRequest.AllKinds, after, Format: format);

    private static List<TextItem> Texts(EndFolioProject p, Folio f) => p.Doc.EntitiesOf(f.Id).OfType<TextItem>().ToList();

    private static void AddFolios(EndFolioProject p, params int[] numbers)
    {
        using var tx = p.Doc.Begin("folios");
        foreach (var n in numbers) tx.Add(new Folio { Id = EntityId.New(), Name = $"Schéma {n}", Number = n, Title = $"Distribution {n}" });
        tx.Commit();
    }

    /// <summary>Lignes d'un tableau généré : textes de la page groupés par ordonnée, triés par abscisse (en-tête exclu).</summary>
    private static List<string[]> Rows(EndFolioProject p, string group)
    {
        var rows = new List<string[]>();
        foreach (var f in p.GroupFolios(group))
            rows.AddRange(Texts(p, f).Where(t => t.Position.Y > 37).GroupBy(t => Math.Round(t.Position.Y, 2)).OrderBy(g => g.Key)
                .Select(g => g.OrderBy(t => t.Position.X).Select(t => t.Text).ToArray()));
        return rows;
    }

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
        p.GroupFolios(p.StripGroup(p.X1)).Should().HaveCount(1, "30 bornes au pas de 6 mm tiennent sur un folio A3 (60 par folio)");
        p.GroupFolios(p.StripGroup(p.X2)).Should().HaveCount(1);
        p.GroupFolios("bom").Should().NotBeEmpty();
        p.GroupFolios("cables").Should().HaveCount(1);
        p.GroupFolios("wires").Should().HaveCount(3, "80 fils à 35 lignes par page (au-dessus du cartouche)");
        var generated = p.Doc.Folios.Where(EndFolioGenerator.IsGeneratedFolio).ToList();
        generated.Should().OnlyContain(f => f.Properties.ContainsKey(EndFolioMarks.HashKey) && f.Width == 420 && f.Height == 297);
        p.Doc.Folios.Select(f => f.Number).Should().Equal(Enumerable.Range(1, p.Doc.Folios.Count()), "folios dessinés en tête puis numéros libres à la suite");
        p.Doc.Folios.Take(drawn).Should().OnlyContain(f => !EndFolioGenerator.IsGeneratedFolio(f));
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
        p.GroupFolios(p.StripGroup(p.X1)).Should().HaveCount(1);

        p.Terminals.AddTerminals(p.X1.Id, 40);   // 70 bornes : 2 pages
        var update = p.Service.Generate(new EndFolioRequest(EndFolioRequest.AllKinds, Update: true));

        update.Changes.Should().BeGreaterThan(0);
        p.GroupFolios(p.StripGroup(p.X1)).Should().HaveCount(2);
        p.Doc.Folios.GroupBy(f => f.Id).Should().OnlyContain(g => g.Count() == 1);
        p.Doc.Folios.GroupBy(f => f.Number).Should().OnlyContain(g => g.Count() == 1, "numéros uniques");
        p.Doc.Folios.Where(EndFolioGenerator.IsGeneratedFolio).Select(f => f.Name).Should().OnlyHaveUniqueItems();
        var summary = p.GroupFolios("summary").Single();
        var rows = Rows(p, "summary");
        rows.Select(r => r[0]).Should().Equal(p.Doc.Folios.OrderBy(f => f.Number).Select(f => f.Number.ToString()), "une ligne par folio, générés compris");
        rows.Should().Contain(r => r.Contains("Liste des folios — 1/1") && r.Contains("Liste des folios"), "le type du sommaire n'est pas « Nomenclature »");
        summary.Number.Should().BeGreaterThan(1);

        p.Doc.Undo();
        p.GroupFolios(p.StripGroup(p.X1)).Should().HaveCount(1, "la mise à jour s'annule en une étape");
    }

    [Fact]
    public void Drawn_folio_numbers_are_never_changed_when_generating_after_a_folio_with_a_gap()
    {
        var p = new EndFolioProject();
        AddFolios(p, 10, 20);

        var outcome = p.Service.Generate(new EndFolioRequest(new HashSet<EndFolioKind> { EndFolioKind.Summary, EndFolioKind.Cables }, After: p.Folio));

        outcome.Result.PlacedAtEnd.Should().BeFalse();
        p.Doc.Folios.Where(f => !EndFolioGenerator.IsGeneratedFolio(f)).Select(f => f.Number).Should().Equal(1, 10, 20);
        p.GroupFolios("summary").Single().Number.Should().Be(2);
        p.GroupFolios("cables").Single().Number.Should().Be(3);
        outcome.Result.Plan.Updated.OfType<Folio>().Should().BeEmpty("aucun folio dessiné n'est réécrit");
    }

    [Fact]
    public void Without_a_big_enough_gap_the_folios_go_to_the_end_and_drawn_numbers_stay()
    {
        var p = new EndFolioProject();
        AddFolios(p, 2, 3);

        var outcome = p.Service.Generate(new EndFolioRequest(new HashSet<EndFolioKind> { EndFolioKind.Summary, EndFolioKind.Cables }, After: p.Folio));

        outcome.Result.PlacedAtEnd.Should().BeTrue();
        p.Doc.Folios.Where(f => !EndFolioGenerator.IsGeneratedFolio(f)).Select(f => f.Number).Should().Equal(1, 2, 3);
        p.GroupFolios("summary").Single().Number.Should().Be(4);
        p.GroupFolios("cables").Single().Number.Should().Be(5);
    }

    [Fact]
    public void A_drawn_folio_added_after_the_block_keeps_its_number_on_update()
    {
        var p = new EndFolioProject();
        p.Service.Generate(All());
        int next = p.Doc.Folios.Max(f => f.Number) + 1;
        AddFolios(p, next);
        p.Terminals.AddTerminals(p.X1.Id, 40);

        var update = p.Service.Generate(new EndFolioRequest(EndFolioRequest.AllKinds, Update: true));

        update.Changes.Should().BeGreaterThan(0);
        p.Doc.Folios.Single(f => f.Name == $"Schéma {next}").Number.Should().Be(next, "le schéma ajouté n'est pas décalé");
        p.GroupFolios(p.StripGroup(p.X1)).Should().HaveCount(2);
        p.Doc.Folios.GroupBy(f => f.Number).Should().OnlyContain(g => g.Count() == 1);
    }

    [Fact]
    public void Update_keeps_the_format_chosen_at_generation()
    {
        var p = new EndFolioProject();
        p.Service.Generate(All(format: new GeneratedFolioOptions(297, 210)));
        var state = p.Snapshot();

        var update = p.Service.Generate(new EndFolioRequest(EndFolioRequest.AllKinds, Update: true));

        update.Changes.Should().Be(0, "mise à jour sans changement : le format A4 n'est pas remis en A3");
        p.Snapshot().Should().BeEquivalentTo(state);
        p.Doc.Folios.Where(EndFolioGenerator.IsGeneratedFolio).Should().OnlyContain(f => f.Width == 297 && f.Height == 210);
    }

    [Fact]
    public void An_annotation_added_by_hand_is_kept_by_the_update_and_a_legacy_edited_folio_is_refused_without_writing_anything()
    {
        var p = new EndFolioProject();
        p.Service.Generate(All());
        var bom = p.GroupFolios("bom").First();
        var note = new TextItem { Id = EntityId.New(), FolioId = bom.Id, Layer = "0", Position = new Point2(40, 200), Text = "À vérifier" };
        using (var tx = p.Doc.Begin("annotation")) { tx.Add(note); tx.Commit(); }

        var update = p.Service.Generate(new EndFolioRequest(EndFolioRequest.AllKinds, Update: true));
        update.Result.IsRefused.Should().BeFalse("un ajout fait à la main ne bloque plus la mise à jour");
        p.Doc.Get<TextItem>(note.Id).Should().Be(note);

        p.MakeLegacyAndEdit(bom.Id);
        var state = p.Snapshot();
        var revision = p.Doc.Revision;
        var outcome = p.Service.Generate(new EndFolioRequest(EndFolioRequest.AllKinds, Update: true));

        outcome.Result.IsRefused.Should().BeTrue();
        outcome.Changes.Should().Be(0);
        outcome.Result.Blocked.Should().ContainSingle(m => m.Folio == bom.Id && EndFolioMarks.BaseOf(m.Group) == "bom" && m.Reason == "modified");
        p.Doc.Revision.Should().Be(revision);
        p.Snapshot().Should().BeEquivalentTo(state);
    }

    [Fact]
    public void Editing_a_generated_entity_is_kept_by_regeneration_until_the_retouches_are_reset()
    {
        var p = new EndFolioProject();
        p.Service.Generate(All());
        var cables = p.GroupFolios("cables").Single();
        var text = Texts(p, cables).First(t => t.Text.StartsWith("W01", StringComparison.Ordinal));
        using (var tx = p.Doc.Begin("édition")) { tx.Update(text with { Text = "W01 modifié" }); tx.Commit(); }

        var outcome = p.Service.Generate(All());

        outcome.Result.IsRefused.Should().BeFalse();
        p.Doc.Get<TextItem>(text.Id)!.Text.Should().Be("W01 modifié", "la retouche est conservée");
        EndFolioGenerator.Retouches(p.Doc.Get<Folio>(cables.Id)!, p.Doc.Entities.ToList()).Edited.Should().ContainSingle(e => e.Id == text.Id);

        var (reset, remove) = EndFolioGenerator.ResetRetouches(p.Doc.Get<Folio>(cables.Id)!, p.Doc.Entities.ToList());
        using (var tx = p.Doc.Begin("rétablir")) { foreach (var id in remove) tx.Remove(id); tx.Update(reset); tx.Commit(); }
        p.Service.Generate(All());
        Texts(p, cables).Should().Contain(t => t.Text == text.Text, "le contenu généré est rétabli");
    }

    [Fact]
    public void Detaching_keeps_user_content_with_its_id_layer_and_references_and_generates_a_fresh_group()
    {
        var p = new EndFolioProject();
        p.Service.Generate(All());
        var wires = p.GroupFolios("wires").First();
        int wiresCount = p.GroupFolios("wires").Count;
        var generatedBefore = p.Doc.EntitiesOf(wires.Id).Select(e => e.Id).ToList();
        // l'utilisateur trace un fil sur un calque à lui et l'affecte à une âme
        var userWire = new Wire { Id = EntityId.New(), FolioId = wires.Id, Layer = "Cablage", Points = ValueList.Of(new Point2(40, 100), new Point2(40, 150)), Number = "999" };
        using (var tx = p.Doc.Begin("fil")) { tx.Add(userWire); tx.Commit(); }
        var cable = p.Doc.All<Cable>().OrderBy(c => c.Tag, StringComparer.Ordinal).Last();
        p.Cables.AssignWires(cable.Id, new List<EntityId> { userWire.Id });
        p.MakeLegacyAndEdit(wires.Id);   // seul un folio ancien retouché est encore détaché
        int steps = p.Doc.UndoHistory.Count;

        var outcome = p.Service.Generate(All() with { Detach = true });

        outcome.Result.IsRefused.Should().BeFalse();
        outcome.Result.Detached.Should().NotBeEmpty();
        p.Doc.UndoHistory.Count.Should().Be(steps + 1);
        var kept = p.Doc.Get<Folio>(wires.Id)!;
        EndFolioGenerator.IsGeneratedFolio(kept).Should().BeFalse("le folio détaché garde son identifiant et devient un folio dessiné");
        p.Doc.Get<Wire>(userWire.Id)!.Layer.Should().Be("Cablage", "le contenu de l'utilisateur garde son calque");
        p.Doc.Get<Wire>(userWire.Id)!.FolioId.Should().Be(kept.Id);
        p.Doc.All<CableCore>().Where(k => k.Wire == userWire.Id).Should().ContainSingle("aucune âme orpheline");
        p.Cables.Check().Should().NotContain(i => i.Kind == LammeCAD.Domain.Cables.CableIssueKind.MissingWire);
        generatedBefore.Should().OnlyContain(id => p.Doc.Get<FolioEntity>(id)!.Layer == "0" && p.Doc.Get<FolioEntity>(id)!.FolioId == kept.Id, "le contenu généré passe sur un calque ordinaire");
        p.GroupFolios("wires").Should().HaveCount(wiresCount, "un nouveau groupe est généré");
        p.GroupFolios("wires").Select(f => f.Id).Should().NotContain(kept.Id);
        EndFolioGenerator.FindModified(p.Doc.Entities.ToList()).Should().BeEmpty();
        p.Service.Generate(All()).Changes.Should().Be(0, "le groupe regénéré est stable");
    }

    [Fact]
    public void An_orphan_core_is_reported_by_the_cable_check()
    {
        var p = new EndFolioProject();
        var core = p.Doc.All<CableCore>().First();
        using (var tx = p.Doc.Begin("orpheline")) { tx.Update(core with { Wire = EntityId.New() }); tx.Commit(); }

        p.Cables.Check().Should().Contain(i => i.Kind == LammeCAD.Domain.Cables.CableIssueKind.MissingWire && i.Subject == core.Id);
    }

    [Fact]
    public void Tables_are_paginated_to_the_format_with_repeated_headers()
    {
        var p = new EndFolioProject();
        p.Service.Generate(new EndFolioRequest(new HashSet<EndFolioKind> { EndFolioKind.Wires }, Format: new GeneratedFolioOptions(297, 210)));

        var pages = p.GroupFolios("wires");
        pages.Should().HaveCount(4, "80 fils à ⌊(210 − 47 − 36) / 6⌋ = 21 lignes par page de 297 × 210");
        pages.Should().OnlyContain(f => f.Width == 297 && f.Height == 210);
        foreach (var f in pages)
        {
            var heads = Texts(p, f).Where(t => t.Position.Y is > 27 and < 35 && t.Height == 3).ToList();
            heads.Should().HaveCount(6, "en-têtes répétés sur chaque page");
            Texts(p, f).Max(t => t.Position.X).Should().BeLessThan(297 - 14, "les colonnes tiennent dans le format");
        }
        var numbers = pages.SelectMany(f => Texts(p, f)).Where(t => t.Position.Y > 37 && t.Position.X < 20).Select(t => t.Text).ToList();
        numbers.Should().HaveCount(80).And.OnlyHaveUniqueItems();
    }

    [Fact]
    public void Terminal_plan_is_compact_with_wire_core_cable_and_target_bands_and_never_prints_unknown_tags()
    {
        var p = new EndFolioProject(terminals: 70);
        using (var tx = p.Doc.Begin("réserve")) { tx.Update(p.Doc.All<Terminal>().Where(t => t.StripId == p.X1.Id).OrderBy(t => t.Number).First() with { Reserved = true }); tx.Commit(); }
        p.Service.Generate(new EndFolioRequest(new HashSet<EndFolioKind> { EndFolioKind.TerminalPlan }));

        var pages = p.GroupFolios(p.StripGroup(p.X1));
        pages.Should().HaveCount(2, "60 bornes par folio A3, 70 bornes");
        var first = p.Doc.EntitiesOf(pages[0].Id).ToList();
        first.OfType<GraphicShape>().Count(s => s.Kind == ShapeKind.Rect && s.Points[1].X - s.Points[0].X is > 5.9 and < 6.1).Should().Be(60, "pas de 6 mm");
        var texts = first.OfType<TextItem>().ToList();
        texts.Should().Contain(t => t.Text == "RES." && t.Height >= 2.5, "borne de réserve lisible");
        texts.Where(t => t.Text.Contains(" /1.")).Should().OnlyContain(t => t.Height >= 2.5 && t.Angle != 0, "renvoi folio.colonne vertical lisible");
        texts.Should().Contain(t => t.Text.StartsWith("W01 ", StringComparison.Ordinal) && t.Text.Contains("H07RN-F") && t.Text.Contains("4G1,5"), "câble : repère, type, section");
        texts.Select(t => t.Text).Should().Contain(new[] { "Fil", "Âme", "Câble", "Renvoi" });
        p.Doc.Entities.OfType<TextItem>().Where(t => GeneratedContent.IsGenerated(t)).Should().NotContain(t => t.Text.Contains("?:") || t.Text.StartsWith("?"), "jamais de repère « ? »");
    }

    [Fact]
    public void Bom_has_one_line_per_article_with_full_tags_and_data_from_the_article_base()
    {
        var p = new EndFolioProject();
        p.Service.Generate(new EndFolioRequest(new HashSet<EndFolioKind> { EndFolioKind.Bom }));

        var rows = Rows(p, "bom");
        var borne = rows.Single(r => r.Contains("DEMO-BORNE-4"));
        borne.Should().Contain(new[] { "Fabricant fictif A", "Borne à vis 4 mm² traversante", "30" });
        rows.Single(r => r.Contains("DEMO-CONT-9")).Should().Contain(new[] { "Fabricant fictif B", "Contacteur 9 A, bobine 24 V", "3", "K1, K2, K3" });
        var tags = string.Join(" ", rows.Select(r => r[0]));
        for (int i = 1; i <= 30; i++) tags.Should().Contain($"X1:{i}", "aucun repère n'est tronqué");
        tags.Should().NotContain("…");
    }

    [Fact]
    public void Wire_table_orients_endpoints_and_fills_every_cell_of_the_checked_rows()
    {
        var p = new EndFolioProject();
        p.Service.Generate(new EndFolioRequest(new HashSet<EndFolioKind> { EndFolioKind.Wires }));

        var rows = Rows(p, "wires");
        rows.Should().HaveCount(80);
        var one = rows.Single(r => r[0] == "1");
        one.Should().Equal("1", "X1:1", "X2:1", "1,5 mm² / GNYE", "W01.1", "1");
        rows.Single(r => r[0] == "2").Take(3).Should().Equal("2", "X1:2", "X2:2");
        rows.Single(r => r[0] == "60").Should().Equal("60", "—", "—", "1,5 mm²", "1");
        rows.SelectMany(r => r).Should().NotContain(c => c.Contains("?:"));
    }

    [Fact]
    public void Generated_folios_keep_a_user_title_and_use_short_titles()
    {
        var p = new EndFolioProject();
        p.Service.Generate(All());
        var cables = p.GroupFolios("cables").Single();
        cables.Title.Should().Be("Liste des câbles — 1/1");
        using (var tx = p.Doc.Begin("titre")) { tx.Update(cables with { Title = "Câbles — 1/2" }); tx.Commit(); }

        p.Service.Generate(new EndFolioRequest(EndFolioRequest.AllKinds, Update: true));

        p.Doc.Get<Folio>(cables.Id)!.Title.Should().Be("Câbles — 1/2", "un titre saisi n'est jamais réécrit");
        p.GroupFolios("wires")[0].Title.Should().Be("Repères de fils — 1/3");
    }

    [Fact]
    public void Regeneration_is_a_fixed_point()
    {
        var p = new EndFolioProject();
        p.Service.Generate(All());

        p.Service.Preview(All()).Plan.IsEmpty.Should().BeTrue();
    }
}
