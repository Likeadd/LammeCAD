using FluentAssertions;
using FsCheck;
using FsCheck.Xunit;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Exchange;
using LammeCAD.Application.Reports;
using LammeCAD.Domain;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Exchange;
using LammeCAD.Domain.Symbols;
using Xunit;

namespace LammeCAD.Application.Tests;

public class ImportServiceTests
{
    private sealed class FakeReader : ITabularFileReader
    {
        public TabularTable Table = null!;
        public int Reads;
        public string[] SheetNames = [];
        public TabularReadOptions? LastOptions;
        public TabularTable Read(string path, TabularReadOptions? options = null) { Reads++; LastOptions = options; return Table; }
        public IReadOnlyList<string> Sheets(string path) => SheetNames;
    }

    private sealed class FakeEditor : IArticleCatalogEditor
    {
        public InMemoryArticleCatalog Inner = new(new[] { new Article { Reference = "A-1", Designation = "un" } }, null, "EUR");
        public bool IsReadOnly { get; set; }
        public int Calls;
        public Exception? Throw;
        public Article? Find(string? r) => Inner.Find(r);
        public IEnumerable<Article> All => Inner.All;
        public IReadOnlyList<Article> Search(ArticleQuery q) => Inner.Search(q);
        public string Currency => "EUR";
        public CatalogVersionInfo? LastInfo;
        public IReadOnlyList<CatalogVersion> Versions => [];
        public bool HistoryUsable => true;
        public IReadOnlyList<CatalogChange> ChangesAfter(long target) => [];
        public IReadOnlyList<CatalogChange> ChangesOf(long version) => [];
        public void Rollback(CatalogRollbackPlan plan) { }
        public void UpsertMany(IReadOnlyList<Article> a, IReadOnlyList<Article?> b, CatalogVersionInfo info, string currency = "")
        {
            LastInfo = info;
            Calls++;
            if (Throw != null) throw Throw;
            foreach (var x in a) Inner.Upsert(x);
        }
    }

    private static TabularTable Tab(string[] header, params string[][] rows) =>
        new(header.ToValueList(), rows.Select((r, i) => new TabularLine(i + 2, r.ToValueList())).ToValueList(), new TabularSource("liste.csv", "csv", "utf-8", ';', null, ValueList<ImportMessage>.Empty));

    private static (ProjectDocument Doc, FakeReader Reader, FakeEditor Editor, ImportService Svc) Rig()
    {
        var doc = ProjectDocument.CreateNew("Import");
        using (var tx = doc.Begin("scène"))
        {
            tx.Add(new Component { Id = EntityId.New(), Tag = "K1" });
            tx.Add(new Component { Id = EntityId.New(), Tag = "K2" });
            tx.Commit();
        }
        var reader = new FakeReader();
        var editor = new FakeEditor();
        return (doc, reader, editor, new ImportService(doc, reader, new InMemorySymbolCatalog(), () => editor, () => editor));
    }

    private static Dictionary<EntityId, Entity> Snap(ProjectDocument d) => d.Entities.ToDictionary(e => e.Id);

    private static ImportOptions Comp(ImportPolicy p = ImportPolicy.AllOrNothing) => new(ExchangeKind.Components, Policy: p);

    [Fact]
    public void Invariant1_preview_and_replan_write_nothing_and_read_the_file_once()
    {
        var (doc, reader, _, svc) = Rig();
        reader.Table = Tab(new[] { "Repère", "Description" }, new[] { "K1", "d" }, new[] { "K9", "n" });
        int rev = doc.Revision;
        var snap = Snap(doc);
        var p = svc.Preview("x.csv", Comp());
        var p2 = svc.Replan(p, Comp(ImportPolicy.SkipInvalidRows) with { Mode = ImportMode.CreateOnly });
        doc.Revision.Should().Be(rev);
        Snap(doc).Should().BeEquivalentTo(snap);
        doc.CanUndo.Should().BeTrue();
        doc.UndoName.Should().Be("scène");
        reader.Reads.Should().Be(1, "Replan réutilise la table en mémoire");
        p2.Table.Should().BeSameAs(p.Table);
        p2.Options.Seed.Should().Be(p.Options.Seed).And.NotBe(Guid.Empty);
        p2.Plan.Rows.Select(r => r.Action).Should().Equal(RowAction.Skipped, RowAction.Create);
    }

    [Fact]
    public void Invariant2_apply_is_one_undo_step_undo_restores_exactly_and_redo_replays()
    {
        var (doc, reader, _, svc) = Rig();
        reader.Table = Tab(new[] { "Repère", "Description" }, new[] { "K1", "d" }, new[] { "K9", "n" });
        var before = Snap(doc);
        var p = svc.Preview("liste.csv", Comp());
        int undoDepth = doc.UndoHistory.Count;
        var res = svc.Apply(p);
        res.Should().Be(new ImportResult(1, 1, 0, 0));
        doc.UndoHistory.Count.Should().Be(undoDepth + 1);
        doc.UndoName.Should().Be("Importer 2 équipements (liste.csv)");
        var after = Snap(doc);
        after.Values.OfType<Component>().Select(c => c.Tag).Should().BeEquivalentTo("K1", "K2", "K9");
        doc.Undo();
        Snap(doc).Should().BeEquivalentTo(before);
        doc.Redo();
        Snap(doc).Should().BeEquivalentTo(after);
    }

    [Fact]
    public void Applied_content_is_exactly_what_was_previewed()
    {
        var (doc, reader, _, svc) = Rig();
        reader.Table = Tab(new[] { "Repère", "Description" }, new[] { "K1", "d" }, new[] { "K9", "n" });
        var p = svc.Preview("x.csv", Comp());
        svc.Apply(p);
        foreach (var a in p.Plan.Added) doc.Get(a.Id).Should().Be(a);
        foreach (var u in p.Plan.Updated) doc.Get(u.After.Id).Should().Be(u.After);
    }

    [Fact]
    public void Invariant6_all_or_nothing_with_an_error_refuses_apply_and_writes_nothing_skip_applies_the_valid_rows()
    {
        var (doc, reader, _, svc) = Rig();
        reader.Table = Tab(new[] { "Repère", "Description" }, new[] { "K1", "ok" }, new[] { "K2", "a\tb" });
        int rev = doc.Revision;
        var p = svc.Preview("x.csv", Comp());
        FluentActions.Invoking(() => svc.Apply(p)).Should().Throw<InvalidOperationException>();
        doc.Revision.Should().Be(rev);
        var skip = svc.Replan(p, Comp(ImportPolicy.SkipInvalidRows));
        svc.Apply(skip).Updated.Should().Be(1);
        doc.Revision.Should().Be(rev + 1);
    }

    [Fact]
    public void Preview_without_changes_cannot_be_applied()
    {
        var (_, reader, _, svc) = Rig();
        reader.Table = Tab(new[] { "Repère" }, new[] { "K1" });
        FluentActions.Invoking(() => svc.Apply(svc.Preview("x.csv", Comp()))).Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void Document_modified_after_the_preview_makes_it_stale_and_nothing_is_written()
    {
        var (doc, reader, _, svc) = Rig();
        reader.Table = Tab(new[] { "Repère", "Description" }, new[] { "K1", "d" });
        var p = svc.Preview("x.csv", Comp());
        using (var tx = doc.Begin("autre")) { tx.Update<Component>(doc.All<Component>().First(c => c.Tag == "K2").Id, c => c with { Tag = "K2b" }); tx.Commit(); }
        var snap = Snap(doc);
        int rev = doc.Revision;
        FluentActions.Invoking(() => svc.Apply(p)).Should().Throw<StalePlanException>();
        doc.Revision.Should().Be(rev);
        Snap(doc).Should().BeEquivalentTo(snap);
        // « Recalculer » sur la même table
        var again = svc.Replan(p, Comp());
        svc.Apply(again).Updated.Should().Be(1);
    }

    [Fact]
    public void Undo_then_reapplying_the_same_preview_is_refused()
    {
        var (doc, reader, _, svc) = Rig();
        reader.Table = Tab(new[] { "Repère", "Description" }, new[] { "K1", "d" });
        var p = svc.Preview("x.csv", Comp());
        svc.Apply(p);
        doc.Undo();
        FluentActions.Invoking(() => svc.Apply(p)).Should().Throw<StalePlanException>();
        FluentActions.Invoking(() => svc.Apply(svc.Preview("x.csv", Comp()))).Should().NotThrow();
    }

    [Fact]
    public void Preview_and_apply_are_refused_during_a_transaction()
    {
        var (doc, reader, _, svc) = Rig();
        reader.Table = Tab(new[] { "Repère", "Description" }, new[] { "K1", "d" });
        var p = svc.Preview("x.csv", Comp());
        using var tx = doc.Begin("ouverte");
        FluentActions.Invoking(() => svc.Preview("x.csv", Comp())).Should().Throw<InvalidOperationException>();
        FluentActions.Invoking(() => svc.Apply(p)).Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void The_sheet_of_the_kind_is_chosen_automatically_in_a_workbook_unless_forced()
    {
        var (_, reader, _, svc) = Rig();
        reader.Table = Tab(new[] { "Repère" }, new[] { "K1" });
        reader.SheetNames = new[] { "Notes", "Équipements", "Bornes" };
        svc.Preview("x.xlsx", Comp());
        reader.LastOptions!.Sheet.Should().Be("Équipements");
        svc.Preview("x.xlsx", Comp(), new TabularReadOptions("Notes"));
        reader.LastOptions!.Sheet.Should().Be("Notes");
    }

    [Fact]
    public void Articles_go_through_the_editor_outside_the_undo_history()
    {
        var (doc, reader, editor, svc) = Rig();
        reader.Table = Tab(new[] { "Référence", "Désignation" }, new[] { "A-1", "deux" }, new[] { "B-1", "neuf" });
        int rev = doc.Revision;
        var p = svc.Preview("a.csv", new ImportOptions(ExchangeKind.Articles));
        p.Plan.ArticleUpserts.Should().HaveCount(2);
        doc.Revision.Should().Be(rev);
        svc.Apply(p).Should().Be(new ImportResult(0, 0, 0, 2));
        editor.Calls.Should().Be(1);
        doc.Revision.Should().Be(rev, "le catalogue vit hors du projet : aucune étape d'annulation");
        editor.Find("A-1")!.Designation.Should().Be("deux");
    }

    [Fact]
    public void Articles_version_info_carries_file_name_without_path_row_count_and_profile()
    {
        var (_, reader, editor, svc) = Rig();
        reader.Table = Tab(new[] { "Référence", "Désignation" }, new[] { "A-1", "deux" }, new[] { "B-1", "trois" });
        var p = svc.Preview(@"C:\Users\moi\catalogues\fournisseur.csv", new ImportOptions(ExchangeKind.Articles));
        svc.Apply(p with { Profile = "Mon profil" });
        editor.LastInfo!.Kind.Should().Be(CatalogChangeKind.ImportTable);
        editor.LastInfo.Source.Should().Be("fournisseur.csv");
        editor.LastInfo.Profile.Should().Be("Mon profil");
        editor.LastInfo.Label.Should().Contain("2").And.NotContain(@"C:\");
        svc.Replan(p with { Profile = "x" }, p.Options).Profile.Should().Be("x");
    }

    [Fact]
    public void Articles_read_only_catalog_stale_catalog_and_missing_catalog_are_refused()
    {
        var (doc, reader, editor, svc) = Rig();
        reader.Table = Tab(new[] { "Référence", "Désignation" }, new[] { "A-1", "deux" });
        var p = svc.Preview("a.csv", new ImportOptions(ExchangeKind.Articles));
        editor.IsReadOnly = true;
        FluentActions.Invoking(() => svc.Apply(p)).Should().Throw<InvalidOperationException>().WithMessage("*lecture seule*");
        editor.IsReadOnly = false;
        editor.Throw = new StaleCatalogException("A-1");
        FluentActions.Invoking(() => svc.Apply(p)).Should().Throw<StaleCatalogException>();
        new ImportService(doc, reader, new InMemorySymbolCatalog()).Invoking(s => s.Preview("a.csv", new ImportOptions(ExchangeKind.Articles))).Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void Terminals_and_cables_go_through_the_same_service_parents_before_children()
    {
        var (doc, reader, _, svc) = Rig();
        reader.Table = Tab(new[] { "Bornier", "Numéro" }, new[] { "X9", "1" }, new[] { "X9", "2" });
        var p = svc.Preview("b.csv", new ImportOptions(ExchangeKind.Terminals, CreateMissingStrips: true));
        svc.Apply(p).Added.Should().Be(3);
        doc.All<Terminal>().Should().HaveCount(2);
        doc.UndoName.Should().Be("Importer 2 bornes (b.csv)");
        reader.Table = Tab(new[] { "Repère", "Âmes" }, new[] { "W1", "3" });
        svc.Apply(svc.Preview("c.csv", new ImportOptions(ExchangeKind.Cables)));
        doc.All<CableCore>().Should().HaveCount(3);
        doc.Undo();
        doc.All<CableCore>().Should().BeEmpty();
        doc.All<Terminal>().Should().HaveCount(2);
    }

    [Fact]
    public void Cable_core_count_decrease_removes_cores_in_the_same_undoable_step()
    {
        var (doc, reader, _, svc) = Rig();
        reader.Table = Tab(new[] { "Repère", "Âmes" }, new[] { "W1", "4" });
        svc.Apply(svc.Preview("c.csv", new ImportOptions(ExchangeKind.Cables)));
        var before = Snap(doc);
        reader.Table = Tab(new[] { "Repère", "Âmes" }, new[] { "W1", "2" });
        svc.Apply(svc.Preview("c.csv", new ImportOptions(ExchangeKind.Cables)));
        doc.All<CableCore>().Should().HaveCount(2);
        doc.Undo();
        Snap(doc).Should().BeEquivalentTo(before);
    }

    [Property(MaxTest = 60)]
    public Property Invariants_1_and_2_hold_for_random_valid_and_invalid_tables(byte[] seed)
    {
        var rnd = new System.Random(seed.Length == 0 ? 0 : seed.Sum(b => b) + seed.Length);
        string[] tags = { "K1", "K2", "K3", "K4", "", "a\tb", "K1 ", "N" + rnd.Next(5) };
        var rows = Enumerable.Range(0, rnd.Next(0, 8)).Select(_ => new[] { tags[rnd.Next(tags.Length)], rnd.Next(3) == 0 ? "" : "d" + rnd.Next(3) }).ToArray();
        var (doc, reader, _, svc) = Rig();
        reader.Table = Tab(new[] { "Repère", "Description" }, rows);
        var before = Snap(doc);
        int rev = doc.Revision;
        var policy = rnd.Next(2) == 0 ? ImportPolicy.AllOrNothing : ImportPolicy.SkipInvalidRows;
        var p = svc.Preview("r.csv", Comp(policy));
        if (doc.Revision != rev || !Snap(doc).Keys.ToHashSet().SetEquals(before.Keys)) return false.ToProperty().Label("l'aperçu a écrit");
        if (!p.Plan.CanApply)
        {
            if (!Throws(() => svc.Apply(p))) return false.ToProperty().Label("apply accepté malgré CanApply faux");
            return (doc.Revision == rev).ToProperty();
        }
        svc.Apply(p);
        if (doc.Revision != rev + 1) return false.ToProperty().Label("pas une seule étape");
        var after = Snap(doc);
        doc.Undo();
        if (!Snap(doc).OrderBy(k => k.Key.Value).SequenceEqual(before.OrderBy(k => k.Key.Value))) return false.ToProperty().Label("annulation inexacte");
        doc.Redo();
        return Snap(doc).OrderBy(k => k.Key.Value).SequenceEqual(after.OrderBy(k => k.Key.Value)).ToProperty().Label("rétablissement inexact");
    }

    private static bool Throws(Action a)
    {
        try { a(); return false; }
        catch (InvalidOperationException) { return true; }
    }
}
