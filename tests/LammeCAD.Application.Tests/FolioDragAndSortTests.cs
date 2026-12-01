using FluentAssertions;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Dossier;
using LammeCAD.Application.Reports;
using LammeCAD.Domain;
using LammeCAD.Domain.Dossier;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Reports;
using LammeCAD.TestSupport;
using Xunit;

namespace LammeCAD.Application.Tests;

/// <summary>P24 : glisser-déposer des folios (une étape d'annulation, section reprise) et tri facultatif du dossier par numéro affiché.</summary>
public sealed class FolioDragAndSortTests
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

    private static EntityId IdOf(ProjectDocument doc, string name) => doc.Folios.Single(f => f.Name == name).Id;
    private static List<string> Names(ProjectDocument doc) => doc.Folios.Select(f => $"{f.Number}:{f.Name}").ToList();
    private static Dictionary<EntityId, string> Snap(ProjectDocument doc) => doc.Entities.ToDictionary(e => e.Id, e => DomainJson.Serialize(e));

    [Fact]
    public void MoveTo_places_the_folio_after_or_before_the_target_in_one_undo_step_keeping_the_numbers_of_positions()
    {
        var doc = Project(1, 5, 9);
        var svc = new FolioService(doc);
        var before = Snap(doc);
        int steps = doc.UndoHistory.Count;

        svc.MoveTo(IdOf(doc, "F1"), IdOf(doc, "F9"), after: true).Should().BeTrue();
        Names(doc).Should().Equal("1:F5", "5:F9", "9:F1");
        doc.UndoHistory.Count.Should().Be(steps + 1);

        svc.MoveTo(IdOf(doc, "F1"), IdOf(doc, "F5"), after: false).Should().BeTrue();
        Names(doc).Should().Equal("1:F1", "5:F5", "9:F9");

        doc.Undo(); doc.Undo();
        Snap(doc).Should().BeEquivalentTo(before);
    }

    [Fact]
    public void MoveTo_changes_nothing_and_writes_nothing_when_the_position_and_section_are_the_same()
    {
        var doc = Project(1, 2, 3);
        var svc = new FolioService(doc);
        int steps = doc.UndoHistory.Count;
        svc.MoveTo(IdOf(doc, "F1"), IdOf(doc, "F2"), after: false).Should().BeFalse();
        svc.MoveTo(IdOf(doc, "F1"), IdOf(doc, "F1"), after: true).Should().BeFalse();
        doc.UndoHistory.Count.Should().Be(steps);
    }

    [Fact]
    public void MoveTo_takes_the_section_of_the_target_and_undo_restores_both_order_and_section()
    {
        var doc = Project(1, 2, 3);
        var svc = new FolioService(doc);
        svc.SetSection(new[] { IdOf(doc, "F3") }, "Puissance");
        var before = Snap(doc);

        svc.MoveTo(IdOf(doc, "F1"), IdOf(doc, "F3"), after: true).Should().BeTrue();
        FolioSections.Of(doc.Get<Folio>(IdOf(doc, "F1"))!).Should().Be("Puissance");
        Names(doc).Should().Equal("1:F2", "2:F3", "3:F1");

        doc.Undo();
        Snap(doc).Should().BeEquivalentTo(before);
    }

    [Fact]
    public void MoveTo_back_to_the_default_section_removes_the_explicit_property()
    {
        var doc = Project(1, 2);
        var svc = new FolioService(doc);
        svc.SetSection(new[] { IdOf(doc, "F1") }, "Puissance");
        svc.MoveTo(IdOf(doc, "F1"), IdOf(doc, "F2"), after: true).Should().BeTrue();
        doc.Get<Folio>(IdOf(doc, "F1"))!.Properties.TryGetValue(FolioProps.Section, out _).Should().BeFalse();
    }

    [Fact]
    public void MoveToSection_puts_the_folio_at_the_end_of_the_section()
    {
        var doc = Project(1, 2, 3, 4);
        var svc = new FolioService(doc);
        svc.SetSection(new[] { IdOf(doc, "F2"), IdOf(doc, "F3") }, "Commande");
        var before = Snap(doc);

        svc.MoveToSection(IdOf(doc, "F1"), "Commande").Should().BeTrue();
        Names(doc).Should().Equal("1:F2", "2:F3", "3:F1", "4:F4");
        FolioSections.Of(doc.Get<Folio>(IdOf(doc, "F1"))!).Should().Be("Commande");

        doc.Undo();
        Snap(doc).Should().BeEquivalentTo(before);
    }

    [Fact]
    public void MoveToSection_with_an_empty_or_invalid_name_is_refused_without_writing()
    {
        var doc = Project(1, 2);
        var before = Snap(doc);
        var svc = new FolioService(doc);
        FluentActions.Invoking(() => svc.MoveToSection(IdOf(doc, "F1"), " ")).Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => svc.MoveToSection(IdOf(doc, "F1"), new string('x', 80))).Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => svc.MoveTo(EntityId.New(), IdOf(doc, "F1"), true)).Should().Throw<InvalidOperationException>();
        Snap(doc).Should().BeEquivalentTo(before);
        doc.InTransaction.Should().BeFalse();
    }

    [Fact]
    public void Auto_numbering_renumbers_in_the_same_transaction_after_a_drag()
    {
        var doc = Project(1, 2, 3);
        using (var tx = doc.Begin("réglages"))
        {
            tx.Update(doc.Info! with { Settings = new ValueMap(new[] { new KeyValuePair<string, string>(LammeCAD.Domain.Projects.ProjectKeys.FolioNumAuto, "auto") }) });
            tx.Commit();
        }
        int steps = doc.UndoHistory.Count;
        new FolioService(doc).MoveTo(IdOf(doc, "F3"), IdOf(doc, "F1"), after: false).Should().BeTrue();
        Names(doc).Should().Equal("1:F3", "2:F1", "3:F2");
        doc.UndoHistory.Count.Should().Be(steps + 1);
    }

    [Fact]
    public void Natural_label_order_puts_2_before_10_and_a2_before_a10()
    {
        new[] { "10", "2", "1" }.OrderBy(x => x, Comparer<string>.Create(FolioNumbering.CompareLabels)).Should().Equal("1", "2", "10");
        new[] { "A-10", "A-2", "a-3" }.OrderBy(x => x, Comparer<string>.Create(FolioNumbering.CompareLabels)).Should().Equal("A-2", "a-3", "A-10");
        FolioNumbering.CompareLabels("2a", "2a").Should().Be(0);
    }

    private static List<string> DrawnOrder(EndFolioProject p) =>
        p.Doc.Folios.Where(f => !EndFolioGenerator.IsGeneratedFolio(f) && f.Name.StartsWith("T-")).Select(f => f.Name).ToList();

    private static EndFolioProject WithTwoLabelled()
    {
        var p = new EndFolioProject();
        int max = p.Doc.Folios.Max(f => f.Number);
        using (var tx = p.Doc.Begin("folios"))
        {
            tx.Add(new Folio { Id = EntityId.New(), Name = "T-A", Number = max + 1 }.With(label: "10"));
            tx.Add(new Folio { Id = EntityId.New(), Name = "T-B", Number = max + 2 }.With(label: "2"));
            tx.Commit();
        }
        return p;
    }

    [Fact]
    public void Generate_without_the_sort_option_keeps_the_current_order_within_a_section()
    {
        var p = WithTwoLabelled();
        new DossierService(p.Service).Generate(new DossierRequest(DossierRequest.AllKinds, Today: "2026-11-30"));
        DrawnOrder(p).Should().Equal("T-A", "T-B");
    }

    [Fact]
    public void Generate_with_the_sort_option_orders_each_section_by_displayed_number_and_is_stable()
    {
        var p = WithTwoLabelled();
        // numéro libre aussi sur le folio d'origine : un numéro dérivé de l'ordre change à la renumérotation, un numéro libre non
        new FolioService(p.Doc).SetNumber(p.Doc.Folios.First().Id, "1", "");
        var request = new DossierRequest(DossierRequest.AllKinds, Today: "2026-11-30", SortSections: true);
        new DossierService(p.Service).Generate(request);
        DrawnOrder(p).Should().Equal("T-B", "T-A");
        var once = p.Doc.Folios.Select(f => $"{f.Number}:{f.Name}").ToList();
        new DossierService(p.Service).Generate(request with { Update = true });
        p.Doc.Folios.Select(f => $"{f.Number}:{f.Name}").Should().Equal(once, "relancer ne change rien");
    }

    [Fact]
    public void The_sort_option_is_a_persisted_project_setting_applied_to_generation_and_update_in_the_same_undo_step()
    {
        var p = WithTwoLabelled();
        var svc = new DossierService(p.Service);
        svc.SortSectionsSetting.Should().BeFalse();
        int steps = p.Doc.UndoHistory.Count;
        svc.Generate(new DossierRequest(DossierRequest.AllKinds, Today: "2026-11-30", SortSections: true));
        p.Doc.UndoHistory.Count.Should().Be(steps + 1, "réglage et dossier : une seule étape");
        svc.SortSectionsSetting.Should().BeTrue();
        p.Doc.Info!.Settings[EndFolioService.SortSectionsKey].Should().Be("1");
        DrawnOrder(p).Should().Equal("T-B", "T-A");

        using (var tx = p.Doc.Begin("folio")) { tx.Add(new Folio { Id = EntityId.New(), Name = "T-C", Number = 99 }.With(label: "1")); tx.Commit(); }
        svc.Generate(new DossierRequest(DossierRequest.AllKinds, Update: true, Today: "2026-11-30"));   // pas d'option : le réglage du projet s'applique
        DrawnOrder(p).Should().Equal("T-C", "T-B", "T-A");

        p.Doc.Undo();
        svc.Generate(new DossierRequest(DossierRequest.AllKinds, Update: true, Today: "2026-11-30", SortSections: false));
        svc.SortSectionsSetting.Should().BeFalse("une valeur explicite remplace le réglage");
    }

    private static int Covers(EndFolioProject p, bool generated) =>
        p.Doc.Folios.Count(f => f.Kind == FolioKind.Cover && EndFolioGenerator.IsGeneratedFolio(f) == generated);

    private static EndFolioProject WithDetachedCover()
    {
        var p = new EndFolioProject();
        using (var tx = p.Doc.Begin("garde")) { tx.Add(new Folio { Id = EntityId.New(), Name = "Garde perso", Number = 50, Kind = FolioKind.Cover }); tx.Commit(); }
        return p;
    }

    [Fact]
    public void A_detached_cover_makes_the_generation_ask_and_nothing_is_written_until_the_choice_is_made()
    {
        var p = WithDetachedCover();
        var svc = new DossierService(p.Service);
        var request = new DossierRequest(DossierRequest.AllKinds, Today: "2026-11-30");
        svc.PendingCovers(request).Should().ContainSingle();
        var before = Snap(p.Doc);
        int steps = p.Doc.UndoHistory.Count;
        FluentActions.Invoking(() => svc.Generate(request)).Should().Throw<InvalidOperationException>().WithMessage("*garde*");
        p.Doc.UndoHistory.Count.Should().Be(steps);
        Snap(p.Doc).Should().BeEquivalentTo(before);
        svc.PendingCovers(request with { Update = true }).Should().BeEmpty("la mise à jour ne crée jamais de garde");
    }

    [Fact]
    public void Keep_leaves_the_detached_cover_alone_and_generates_no_second_cover()
    {
        var p = WithDetachedCover();
        new DossierService(p.Service).Generate(new DossierRequest(DossierRequest.AllKinds, Today: "2026-11-30", Cover: CoverChoice.Keep));
        Covers(p, generated: false).Should().Be(1);
        Covers(p, generated: true).Should().Be(0);
        p.Doc.Folios.Should().Contain(f => f.Name == "Garde perso");
    }

    [Fact]
    public void Replace_removes_the_detached_cover_and_generates_one_in_a_single_undo_step()
    {
        var p = WithDetachedCover();
        int steps = p.Doc.UndoHistory.Count;
        new DossierService(p.Service).Generate(new DossierRequest(DossierRequest.AllKinds, Today: "2026-11-30", Cover: CoverChoice.Replace));
        Covers(p, generated: false).Should().Be(0);
        Covers(p, generated: true).Should().Be(1);
        p.Doc.UndoHistory.Count.Should().Be(steps + 1);
        p.Doc.Undo();
        p.Doc.Folios.Should().Contain(f => f.Name == "Garde perso");
        Covers(p, generated: true).Should().Be(0);
    }
}

internal static class FolioTestExtensions
{
    public static Folio With(this Folio f, string label) => f with { Properties = f.Properties.With(FolioProps.Label, label) };
}
