using System.Globalization;
using FluentAssertions;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Dossier;
using LammeCAD.Application.Reports;
using LammeCAD.Domain;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Dossier;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Projects;
using LammeCAD.Domain.Reports;
using LammeCAD.Domain.Symbols;
using LammeCAD.TestSupport;
using Xunit;

namespace LammeCAD.Application.Tests;

/// <summary>Gestion des folios (insertion, duplication, déplacement, suppression, section, numéro) : une étape d'annulation, états exacts, refus sans écriture.</summary>
public sealed class FolioServiceTests
{
    private static ProjectDocument Project(params int[] numbers)
    {
        var doc = ProjectDocument.CreateNew("P");
        using var tx = doc.Begin("init");
        foreach (var f in doc.Folios.ToList()) tx.Remove(f.Id);
        foreach (var n in numbers) tx.Add(new Folio { Id = EntityId.New(), Name = $"F{n}", Number = n });
        tx.Commit();
        return doc;
    }

    private static void Settings(ProjectDocument doc, params (string Key, string Value)[] settings)
    {
        using var tx = doc.Begin("réglages");
        tx.Update((doc.Info!) with { Settings = new ValueMap(settings.Select(s => new KeyValuePair<string, string>(s.Key, s.Value))) });
        tx.Commit();
    }

    private static List<string> Names(ProjectDocument doc) => doc.Folios.Select(f => $"{f.Number}:{f.Name}").ToList();
    private static Dictionary<EntityId, string> Snap(ProjectDocument doc) => doc.Entities.ToDictionary(e => e.Id, e => DomainJson.Serialize(e));
    private static EntityId IdOf(ProjectDocument doc, string name) => doc.Folios.Single(f => f.Name == name).Id;

    [Fact]
    public void Insert_after_takes_the_next_free_number_without_touching_the_others()
    {
        var doc = Project(1, 10);
        var svc = new FolioService(doc);
        var f = svc.Insert(IdOf(doc, "F1"), after: true);
        f.Number.Should().Be(2);
        doc.Folios.Select(x => x.Number).Should().Equal(1, 2, 10);
    }

    [Fact]
    public void Insert_after_shifts_the_following_folios_when_the_number_is_taken_in_one_undo_step()
    {
        var doc = Project(1, 2, 3);
        var svc = new FolioService(doc);
        var before = Snap(doc);
        int steps = doc.UndoHistory.Count;

        var f = svc.Insert(IdOf(doc, "F1"), after: true);

        f.Number.Should().Be(2);
        Names(doc).Should().Equal("1:F1", $"2:{f.Name}", "3:F2", "4:F3");
        doc.UndoHistory.Count.Should().Be(steps + 1);
        doc.Undo();
        Snap(doc).Should().BeEquivalentTo(before);
        doc.Redo();
        doc.Folios.Count().Should().Be(4);
    }

    [Fact]
    public void Insert_before_the_first_folio_shifts_and_before_with_a_gap_does_not()
    {
        var doc = Project(1, 2);
        var svc = new FolioService(doc);
        svc.Insert(IdOf(doc, "F1"), after: false).Number.Should().Be(1);
        doc.Folios.Select(x => x.Number).Should().Equal(1, 2, 3);

        var gap = Project(1, 5);
        new FolioService(gap).Insert(IdOf(gap, "F5"), after: false).Number.Should().Be(4);
        gap.Folios.Select(x => x.Number).Should().Equal(1, 4, 5);
    }

    [Fact]
    public void Insert_without_reference_appends_and_inherits_an_explicit_section_of_its_neighbour()
    {
        var doc = Project(1, 2);
        var svc = new FolioService(doc);
        svc.Insert(null, after: true).Number.Should().Be(3);

        svc.SetSection(new[] { IdOf(doc, "F1") }, "Puissance").Should().Be(1);
        var inserted = svc.Insert(IdOf(doc, "F1"), after: true);
        FolioSections.Of(inserted).Should().Be("Puissance");
    }

    [Fact]
    public void Insert_unknown_reference_is_refused_and_writes_nothing()
    {
        var doc = Project(1);
        var before = Snap(doc);
        FluentActions.Invoking(() => new FolioService(doc).Insert(EntityId.New(), true)).Should().Throw<InvalidOperationException>();
        Snap(doc).Should().BeEquivalentTo(before);
        doc.InTransaction.Should().BeFalse();
    }

    [Fact]
    public void Automatic_numbering_renumbers_from_one_after_every_structural_change()
    {
        var doc = Project(1, 10, 20);
        Settings(doc, (ProjectKeys.FolioNumAuto, "auto"));
        var svc = new FolioService(doc);

        svc.Insert(IdOf(doc, "F1"), after: true);
        doc.Folios.Select(x => x.Number).Should().Equal(1, 2, 3, 4);

        svc.Delete(IdOf(doc, "F10"));
        doc.Folios.Select(x => x.Number).Should().Equal(1, 2, 3);

        svc.Move(IdOf(doc, "F20"), -1);
        doc.Folios.Select(x => x.Number).Should().Equal(1, 2, 3);
        doc.Undo();
        doc.Folios.Select(x => x.Number).Should().Equal(1, 2, 3);
    }

    [Fact]
    public void Free_numbering_keeps_gaps_after_delete_and_renumber_is_explicit()
    {
        var doc = Project(1, 10, 20);
        var svc = new FolioService(doc);
        svc.Delete(IdOf(doc, "F10"));
        doc.Folios.Select(x => x.Number).Should().Equal(1, 20);
        svc.Renumber().Should().Be(1);
        doc.Folios.Select(x => x.Number).Should().Equal(1, 2);
        int steps = doc.UndoHistory.Count;
        svc.Renumber().Should().Be(0);
        doc.UndoHistory.Count.Should().Be(steps, "rien à renuméroter : aucune étape d'annulation");
    }

    [Fact]
    public void Move_swaps_with_the_neighbour_keeps_gaps_and_stops_at_the_ends()
    {
        var doc = Project(1, 5, 9);
        var svc = new FolioService(doc);
        svc.Move(IdOf(doc, "F5"), -1).Should().BeTrue();
        Names(doc).Should().Equal("1:F5", "5:F1", "9:F9");
        svc.Move(IdOf(doc, "F5"), -1).Should().BeFalse("déjà en tête");
        svc.Move(IdOf(doc, "F9"), 1).Should().BeFalse("déjà en queue");
        int steps = doc.UndoHistory.Count;
        svc.Move(IdOf(doc, "F9"), 1);
        doc.UndoHistory.Count.Should().Be(steps);
        FluentActions.Invoking(() => svc.Move(IdOf(doc, "F9"), 2)).Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void Move_with_duplicate_numbers_falls_back_to_a_clean_sequence()
    {
        var doc = ProjectDocument.CreateNew("P");
        using (var tx = doc.Begin("init"))
        {
            foreach (var f in doc.Folios.ToList()) tx.Remove(f.Id);
            foreach (var n in new[] { "A", "B", "C" }) tx.Add(new Folio { Id = EntityId.New(), Name = n, Number = 1 });
            tx.Commit();
        }
        var svc = new FolioService(doc);
        var order = doc.Folios.Select(f => f.Name).ToList();
        svc.Move(IdOf(doc, order[0]), 1).Should().BeTrue();
        doc.Folios.Select(f => f.Number).Should().Equal(1, 2, 3);
        doc.Folios.Select(f => f.Name).Should().Equal(order[1], order[0], order[2]);
    }

    [Fact]
    public void Delete_refuses_the_last_folio_and_removes_content_in_one_step()
    {
        var doc = Project(1);
        FluentActions.Invoking(() => new FolioService(doc).Delete(doc.Folios.Single().Id)).Should().Throw<InvalidOperationException>();
        doc.Folios.Should().HaveCount(1);

        var env = new ClipEnv();
        var second = new FolioService(env.Doc).Insert(env.Folio, true);
        int steps = env.Doc.UndoHistory.Count;
        new FolioService(env.Doc).Delete(env.Folio);
        env.Doc.UndoHistory.Count.Should().Be(steps + 1);
        env.Doc.Folios.Select(f => f.Id).Should().Equal(second.Id);
        env.Doc.All<SymbolInstance>().Should().BeEmpty();
    }

    [Fact]
    public void Duplicate_copies_format_properties_and_content_with_new_identity_in_one_undo_step()
    {
        var env = new ClipEnv();
        var svc = new FolioService(env.Doc, () => env.Clip);
        svc.SetSection(new[] { env.Folio }, "Commande");
        var source = env.Doc.Get<Folio>(env.Folio)!;
        var before = Snap(env.Doc);
        int steps = env.Doc.UndoHistory.Count;

        var copy = svc.Duplicate(env.Folio);

        env.Doc.UndoHistory.Count.Should().Be(steps + 1, "insertion et collage forment une seule étape");
        copy.Id.Should().NotBe(env.Folio);
        copy.Number.Should().Be(source.Number + 1);
        copy.Name.Should().Contain(source.Name).And.Contain("copie");
        copy.Width.Should().Be(source.Width);
        FolioSections.Of(copy).Should().Be("Commande");
        var original = env.Doc.EntitiesOf(env.Folio).Select(e => e.Id).ToHashSet();
        var pasted = env.Doc.EntitiesOf(copy.Id).ToList();
        pasted.Should().HaveCount(original.Count);
        pasted.Select(e => e.Id).Should().NotIntersectWith(original);
        env.Doc.All<Component>().Should().HaveCount(2, "le composant dupliqué est un nouvel équipement");
        env.Doc.All<Component>().Select(c => c.Tag).Should().OnlyHaveUniqueItems();
        env.Doc.EntitiesOf(env.Folio).Select(e => e.Id).ToHashSet().Should().BeEquivalentTo(original, "le folio source est intact");

        env.Doc.Undo();
        Snap(env.Doc).Should().BeEquivalentTo(before, "l'annulation restaure l'état exact");
    }

    [Fact]
    public void Duplicate_drops_the_free_number_and_the_revision_of_the_source()
    {
        var env = new ClipEnv();
        var svc = new FolioService(env.Doc, () => env.Clip);
        svc.SetNumber(env.Folio, "Annexe", "a");
        using (var tx = env.Doc.Begin("rev")) { tx.Update(env.Doc.Get<Folio>(env.Folio)! with { Revision = "B" }); tx.Commit(); }
        var copy = svc.Duplicate(env.Folio);
        copy.Properties.ContainsKey(FolioProps.Label).Should().BeFalse();
        copy.Properties.ContainsKey(FolioProps.Index).Should().BeFalse();
        copy.Revision.Should().BeEmpty();
    }

    [Fact]
    public void Duplicate_refuses_a_generated_folio_and_writes_nothing()
    {
        var p = new EndFolioProject();
        p.Service.Generate(new EndFolioRequest(EndFolioRequest.AllKinds));
        var generated = p.Doc.Folios.First(EndFolioGenerator.IsGeneratedFolio);
        var before = p.Snapshot();
        FluentActions.Invoking(() => new FolioService(p.Doc).Duplicate(generated.Id)).Should().Throw<InvalidOperationException>();
        p.Snapshot().Should().BeEquivalentTo(before);
    }

    [Fact]
    public void Duplicate_without_clipboard_is_refused_cleanly_when_the_folio_has_content()
    {
        var env = new ClipEnv();
        var before = Snap(env.Doc);
        FluentActions.Invoking(() => new FolioService(env.Doc).Duplicate(env.Folio)).Should().Throw<InvalidOperationException>();
        Snap(env.Doc).Should().BeEquivalentTo(before, "la transaction est annulée");
        env.Doc.InTransaction.Should().BeFalse();
    }

    [Fact]
    public void Section_and_number_are_validated_and_undoable()
    {
        var doc = Project(1, 2);
        var svc = new FolioService(doc);
        var id = IdOf(doc, "F1");
        var before = Snap(doc);

        FluentActions.Invoking(() => svc.SetSection(new[] { id }, "a\nb")).Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => svc.SetNumber(id, new string('x', 33), "")).Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => svc.SetNumber(id, "", "i\u0001")).Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => svc.SetSection(new[] { EntityId.New() }, "X")).Should().Throw<InvalidOperationException>();
        Snap(doc).Should().BeEquivalentTo(before, "rien n'est écrit en cas de refus");

        svc.SetSection(new[] { id }, " SUMMARY ").Should().Be(1);
        FolioSections.Of(doc.Get<Folio>(id)!).Should().Be(FolioSections.Summary, "clé intégrée reconnue sans tenir compte de la casse");
        svc.SetSection(new[] { id }, "summary").Should().Be(0, "déjà dans cette section");
        svc.SetSection(new[] { id }, null).Should().Be(1);
        FolioSections.Of(doc.Get<Folio>(id)!).Should().Be(FolioSections.Schematic);

        svc.SetNumber(id, "2bis", "").Should().BeTrue();
        svc.SetNumber(id, "2bis", "").Should().BeFalse();
        svc.Numbering.Label(doc.Get<Folio>(id)!).Should().Be("2bis");
        doc.Undo();
        svc.Numbering.Label(doc.Get<Folio>(id)!).Should().Be("1");
    }
}

/// <summary>« Générer le dossier » : garde, sommaire, folios de fin, classement par section, numérotation, mise à jour, nomenclature complète.</summary>
public sealed class DossierServiceTests
{
    private static DossierRequest All(string today = "2026-11-30") => new(DossierRequest.AllKinds, Today: today);

    private static List<TextItem> Texts(EndFolioProject p, Folio f) => p.Doc.EntitiesOf(f.Id).OfType<TextItem>().ToList();

    /// <summary>Lignes d'un tableau généré : textes de la page groupés par ordonnée, triés par abscisse (en-tête exclu).</summary>
    private static List<string[]> Rows(EndFolioProject p, string group)
    {
        var rows = new List<string[]>();
        foreach (var f in p.GroupFolios(group))
            rows.AddRange(Texts(p, f).Where(t => t.Position.Y > 37).GroupBy(t => Math.Round(t.Position.Y, 2)).OrderBy(g => g.Key)
                .Select(g => g.OrderBy(t => t.Position.X).Select(t => t.Text).ToArray()));
        return rows;
    }

    private static void AddFolio(EndFolioProject p, string name, FolioKind kind = FolioKind.Multiwire, int? number = null)
    {
        using var tx = p.Doc.Begin("folio");
        tx.Add(new Folio { Id = EntityId.New(), Name = name, Title = name, Kind = kind, Number = number ?? (p.Doc.Folios.Max(f => f.Number) + 1) });
        tx.Commit();
    }

    [Fact]
    public void Generate_builds_the_whole_dossier_in_one_undo_step_in_dossier_order()
    {
        var p = new EndFolioProject();
        AddFolio(p, "Armoire", FolioKind.Layout, 2);
        AddFolio(p, "Commande moteur", number: 3);
        var svc = new DossierService(p.Service);
        var before = p.Snapshot();
        int steps = p.Doc.UndoHistory.Count;

        var outcome = svc.Generate(All());

        outcome.Result.IsRefused.Should().BeFalse();
        p.Doc.UndoHistory.Count.Should().Be(steps + 1, "une seule étape d'annulation");
        p.Doc.UndoName.Should().Be("Générer le dossier");
        var folios = p.Doc.Folios.ToList();
        folios.Select(f => f.Number).Should().Equal(Enumerable.Range(1, folios.Count));
        var sections = folios.Select(FolioSections.Of).ToList();
        sections.First().Should().Be(FolioSections.Cover);
        sections[1].Should().Be(FolioSections.Summary);
        sections.Should().BeInAscendingOrder(Comparer<string>.Create((a, b) => Array.IndexOf(FolioSections.BuiltIn.ToArray(), a).CompareTo(Array.IndexOf(FolioSections.BuiltIn.ToArray(), b))));
        sections.Should().Contain(new[] { FolioSections.Schematic, FolioSections.Terminal, FolioSections.Cable, FolioSections.Layout, FolioSections.Bom });
        sections.Last().Should().Be(FolioSections.Bom, "la nomenclature ferme le dossier");
        EndFolioGenerator.FindModified(p.Doc.Entities.ToList()).Should().BeEmpty();

        p.Doc.Undo();
        p.Snapshot().Should().BeEquivalentTo(before, "l'annulation restaure l'état exact, folios dessinés renumérotés compris");
        p.Doc.Redo();
        p.Doc.Folios.Select(f => f.Number).Should().Equal(Enumerable.Range(1, p.Doc.Folios.Count()));
    }

    [Fact]
    public void Summary_lists_the_layout_folios_and_the_schematics_with_their_section()
    {
        var p = new EndFolioProject();
        AddFolio(p, "Armoire", FolioKind.Layout);
        new DossierService(p.Service).Generate(All());

        var rows = Rows(p, "summary");
        rows.Should().Contain(r => r.Contains("Armoire") && r.Contains("Implantation"), "l'implantation est référencée dans le sommaire avec sa section");
        rows.Should().Contain(r => r.Contains("Schémas"));
        rows.Should().Contain(r => r.Contains("Page de garde") && r.Contains("1"));
        rows.Select(r => r[0]).Should().Equal(p.Doc.Folios.Select(f => f.Number.ToString()), "une ligne par folio, dans l'ordre du dossier");
    }

    [Fact]
    public void Cover_carries_the_project_data_and_follows_updates()
    {
        var p = new EndFolioProject();
        using (var tx = p.Doc.Begin("props"))
        {
            tx.Update(p.Doc.Info! with { Client = "Société Exemple", Job = "AF-2026-014", Settings = new ValueMap(new Dictionary<string, string> { ["project.author"] = "A. Dupont" }) });
            tx.Commit();
        }
        var svc = new DossierService(p.Service);
        svc.Generate(All("2026-11-30"));

        var cover = p.GroupFolios("cover").Single();
        cover.Number.Should().Be(1);
        var texts = Texts(p, cover).Select(t => t.Text).ToList();
        texts.Should().Contain(new[] { "Exemple fin de dossier", "Société Exemple", "AF-2026-014", "A. Dupont", "2026-11-30" });

        using (var tx = p.Doc.Begin("client")) { tx.Update(p.Doc.Info! with { Client = "Autre client" }); tx.Commit(); }
        int steps = p.Doc.UndoHistory.Count;
        var update = svc.Generate(new DossierRequest(DossierRequest.AllKinds, Update: true, Today: "2026-12-01"));
        update.Changes.Should().BeGreaterThan(0);
        p.Doc.UndoHistory.Count.Should().Be(steps + 1);
        var after = Texts(p, p.GroupFolios("cover").Single()).Select(t => t.Text).ToList();
        after.Should().Contain("Autre client").And.Contain("2026-12-01").And.NotContain("Société Exemple");
    }

    [Fact]
    public void Update_without_change_writes_nothing_and_a_new_folio_is_ordered_and_listed()
    {
        var p = new EndFolioProject();
        var svc = new DossierService(p.Service);
        svc.Generate(All());
        int steps = p.Doc.UndoHistory.Count;
        svc.Generate(new DossierRequest(DossierRequest.AllKinds, Update: true, Today: "2026-11-30")).Changes.Should().Be(0);
        p.Doc.UndoHistory.Count.Should().Be(steps, "un dossier à jour n'écrit rien");

        AddFolio(p, "Nouveau départ", number: 99);
        svc.Generate(new DossierRequest(DossierRequest.AllKinds, Update: true, Today: "2026-11-30")).Changes.Should().BeGreaterThan(0);
        var folios = p.Doc.Folios.ToList();
        folios.Select(f => f.Number).Should().Equal(Enumerable.Range(1, folios.Count));
        var added = folios.Single(f => f.Name == "Nouveau départ");
        folios.Take(added.Number - 1).Should().OnlyContain(f => new[] { FolioSections.Cover, FolioSections.Summary, FolioSections.Schematic }.Contains(FolioSections.Of(f)));
        Rows(p, "summary").Should().Contain(r => r.Contains("Nouveau départ"));
        p.Doc.Folios.GroupBy(f => f.Id).Should().OnlyContain(g => g.Count() == 1);
        p.Doc.Folios.Count(f => EndFolioMarks.GroupOf(f) == "cover").Should().Be(1, "pas de doublon de garde");
    }

    [Fact]
    public void A_free_section_and_a_displayed_number_reach_the_summary()
    {
        var p = new EndFolioProject();
        var folio = p.Doc.Folios.First();
        var folios = new FolioService(p.Doc);
        folios.SetSection(new[] { folio.Id }, "Puissance");
        folios.SetNumber(folio.Id, "", "a");
        new DossierService(p.Service).Generate(All());

        var rows = Rows(p, "summary");
        rows.Should().Contain(r => r.Contains("Puissance"), "section libre dans le sommaire");
        rows.Select(r => r[0]).Should().Contain(p.Doc.Folios.Single(f => f.Id == folio.Id).Number + "a", "numéro affiché avec son indice");
        FolioSections.Order(p.Doc.Folios).Should().ContainInOrder(FolioSections.Cover, FolioSections.Summary, "Puissance", FolioSections.Terminal);
    }

    [Fact]
    public void A_generated_folio_edited_by_hand_blocks_the_update_and_can_be_detached()
    {
        var p = new EndFolioProject();
        var svc = new DossierService(p.Service);
        svc.Generate(All());
        var cover = p.GroupFolios("cover").Single();
        using (var tx = p.Doc.Begin("main"))
        {
            tx.Add(new TextItem { Id = EntityId.New(), FolioId = cover.Id, Text = "Ajout manuel", Position = new(10, 10) });
            tx.Commit();
        }
        p.MakeLegacyAndEdit(cover.Id);   // seul un folio ancien retouché bloque encore la mise à jour
        var before = p.Snapshot();

        var refused = svc.Generate(new DossierRequest(DossierRequest.AllKinds, Update: true));
        refused.Result.IsRefused.Should().BeTrue();
        p.Snapshot().Should().BeEquivalentTo(before, "rien n'est écrit en cas de refus");

        var detached = svc.Generate(new DossierRequest(DossierRequest.AllKinds, Update: true, Detach: true));
        detached.Result.IsRefused.Should().BeFalse();
        detached.Result.Detached.Should().ContainSingle();
        p.Doc.Folios.Count(f => EndFolioMarks.GroupOf(f) == "cover").Should().Be(0, "la garde détachée devient un folio ordinaire : la mise à jour ne la touche plus");
        p.Doc.Get<Folio>(cover.Id)!.Kind.Should().Be(FolioKind.Cover);
        p.Doc.All<TextItem>().Should().Contain(t => t.Text == "Ajout manuel");
        FluentActions.Invoking(() => svc.Generate(All())).Should().Throw<InvalidOperationException>("pas de doublon silencieux : il faut choisir");
        svc.Generate(All() with { Cover = CoverChoice.Keep });
        p.Doc.Folios.Count(f => FolioSections.Of(f) == FolioSections.Cover).Should().Be(1, "garde détachée gardée, aucune nouvelle garde");
        svc.Generate(All() with { Cover = CoverChoice.Replace });
        p.Doc.Folios.Count(f => EndFolioMarks.GroupOf(f) is { } g && EndFolioMarks.KindOf(g) == EndFolioKind.Cover).Should().Be(1, "« Générer le dossier » recrée une garde générée");
        p.Doc.Folios.Count(f => FolioSections.Of(f) == FolioSections.Cover).Should().Be(1, "la garde détachée est remplacée");
        p.Doc.All<TextItem>().Should().NotContain(t => t.Text == "Ajout manuel");
    }

    [Fact]
    public void Dossier_with_no_other_type_is_a_cover_and_a_summary()
    {
        var p = new EndFolioProject();
        new DossierService(p.Service).Generate(new DossierRequest(new HashSet<EndFolioKind>(), Today: "2026-11-30"));
        p.Doc.Folios.Where(EndFolioGenerator.IsGeneratedFolio).Select(f => EndFolioMarks.GroupOf(f)).Should().Equal("cover", "summary");
        p.Doc.Folios.First().Number.Should().Be(1);
    }

    [Fact]
    public void Preview_writes_nothing_and_exists_follows_generation()
    {
        var p = new EndFolioProject();
        var svc = new DossierService(p.Service);
        svc.Exists.Should().BeFalse();
        var before = p.Snapshot();
        var plan = svc.Preview(All());
        plan.Plan.IsEmpty.Should().BeFalse();
        p.Snapshot().Should().BeEquivalentTo(before);
        svc.Generate(All());
        svc.Exists.Should().BeTrue();
    }

    // ---------- nomenclature de fin ----------

    private static decimal Quantity(string text) =>
        decimal.Parse(text.Replace(" m", "").Replace(',', '.'), NumberStyles.Number, CultureInfo.InvariantCulture);

    /// <summary>Lignes d'articles de la nomenclature générée : repères (lignes de suite comprises), cellules et quantité (dernière cellule).</summary>
    private static List<(string Tags, string[] Cells)> BomItems(EndFolioProject p)
    {
        var items = new List<(string, string[])>();
        var tags = new List<string>();
        string[]? current = null;
        void Flush() { if (current != null) items.Add((string.Join(" ", tags), current)); }
        foreach (var r in Rows(p, "bom"))
        {
            if (r.Length >= 3) { Flush(); current = r; tags = new List<string> { r[0] }; }
            else tags.Add(r[0]);
        }
        Flush();
        return items;
    }

    [Fact]
    public void End_bom_takes_every_article_placed_with_quantity_tags_manufacturer_and_designation()
    {
        var p = new EndFolioProject();
        new DossierService(p.Service).Generate(All());
        var bom = BomBuilder.Build(p.Doc.Entities.ToList(), p.Catalog, p.Articles);
        bom.Lines.Should().NotBeEmpty();
        var items = BomItems(p);

        items.Should().HaveCount(bom.Lines.Count, "une ligne par article, aucun matériel oublié");
        foreach (var line in bom.Lines)
        {
            var item = items.Single(i => i.Cells.Contains(line.Reference));
            Quantity(item.Cells[^1]).Should().Be(line.Quantity, line.Reference);
            if (line.Article is { } a)
            {
                item.Cells.Should().Contain(a.Designation, "la désignation vient de la base d'articles");
                item.Cells.Should().Contain(a.Manufacturer);
            }
            foreach (var tag in line.Tags) item.Tags.Should().Contain(tag, $"repère {tag} de {line.Reference}");
        }
        // regroupement par fabricant puis référence
        var order = items.Select(i => (Manufacturer: i.Cells.Length >= 5 ? i.Cells[^2] : "", Reference: i.Cells.First(c => bom.Lines.Any(l => l.Reference == c)))).ToList();
        order.Select(o => o.Manufacturer).Should().BeInAscendingOrder(StringComparer.Ordinal);
    }

    [Fact]
    public void End_bom_flags_unknown_articles_and_shows_metres_for_cut_to_length_articles()
    {
        var doc = ProjectDocument.CreateNew("Métrage");
        var articles = new InMemoryArticleCatalog(new[]
        {
            new Article { Reference = "DEMO-CABLE", Manufacturer = "Fabricant fictif C", Designation = "Câble H07RN-F 4G1,5", Unit = ArticleUnit.Meter },
        });
        using (var tx = doc.Begin("matériel"))
        {
            tx.Add(new Cable { Id = EntityId.New(), Tag = "W1", Reference = "DEMO-CABLE", Type = "H07RN-F", CoreCount = 5, Length = 12.5 });
            tx.Add(new Component { Id = EntityId.New(), Tag = "Q1", FunctionCode = "Q", ArticleRef = "INCONNU-1" });
            tx.Commit();
        }
        var svc = new DossierService(new EndFolioService(doc, new InMemorySymbolCatalog(), null, () => articles));
        svc.Generate(new DossierRequest(new HashSet<EndFolioKind> { EndFolioKind.Bom }, Today: "2026-11-30"));

        var rows = doc.Folios.Where(f => EndFolioMarks.GroupOf(f) == "bom")
            .SelectMany(f => doc.EntitiesOf(f.Id).OfType<TextItem>().Where(t => t.Position.Y > 37).GroupBy(t => Math.Round(t.Position.Y, 2)).OrderBy(g => g.Key)
                .Select(g => g.OrderBy(t => t.Position.X).Select(t => t.Text).ToArray())).ToList();
        rows.Should().Contain(r => r.Contains("DEMO-CABLE") && r.Last() == "12.5 m" || r.Contains("DEMO-CABLE") && r.Last() == "12,5 m", "métrage avec son unité");
        rows.Should().Contain(r => r.Contains("INCONNU-1") && r.Contains("(article inconnu)"), "article absent de la base : repéré, jamais omis");
    }
}
