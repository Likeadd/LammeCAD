using FluentAssertions;
using LammeCAD.Application.Articles;
using LammeCAD.Application.Exchange;
using LammeCAD.Domain;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Symbols;
using Xunit;

namespace LammeCAD.Application.Tests;

public class CatalogVersionServiceTests
{
    /// <summary>Éditeur en mémoire avec journal (sans SQLite : la persistance est testée côté Infrastructure).</summary>
    private sealed class MemEditor : IArticleCatalogEditor
    {
        private readonly SortedDictionary<string, Article> _d = new(StringComparer.Ordinal);
        private readonly List<CatalogVersion> _v = [];
        private readonly List<CatalogChange> _h = [];
        public bool IsReadOnly { get; set; }
        public bool HistoryUsable { get; set; } = true;
        public bool BrokenRows { get; set; }
        public string Currency { get; set; } = "EUR";
        public CatalogVersionInfo? LastInfo;
        public int Writes;
        public IEnumerable<Article> All => _d.Values;
        public Article? Find(string? r) => r == null ? null : _d.GetValueOrDefault(CatalogText.Key(r));
        public IReadOnlyList<Article> Search(ArticleQuery q) => ArticleSearch.Run(_d.Values, q);
        public IReadOnlyList<CatalogVersion> Versions => _v;
        public IReadOnlyList<CatalogChange> ChangesAfter(long t) => BrokenRows ? throw new CatalogHistoryException("ligne corrompue") : _h.Where(c => c.Version > t).ToList();
        public IReadOnlyList<CatalogChange> ChangesOf(long v) => _h.Where(c => c.Version == v).ToList();

        public void Seed(params Article[] a) { foreach (var x in a) _d[x.Key] = x; _v.Add(new CatalogVersion(1, DateTimeOffset.UnixEpoch, CatalogChangeKind.Create, "c", "", "", a.Length, 0, 0, 0)); }

        public void UpsertMany(IReadOnlyList<Article> articles, IReadOnlyList<Article?> before, CatalogVersionInfo info, string currency = "")
        {
            for (int i = 0; i < articles.Count; i++)
                if (!CatalogRollback.Same(Find(articles[i].Reference), before[i])) throw new StaleCatalogException(articles[i].Reference);
            LastInfo = info; Writes++;
            long id = _v[^1].Id + 1;
            for (int i = 0; i < articles.Count; i++) { _h.Add(new CatalogChange(id, articles[i].Key, before[i], articles[i])); _d[articles[i].Key] = articles[i]; }
            _v.Add(new CatalogVersion(id, DateTimeOffset.UnixEpoch, info.Kind, info.Label, info.Source, info.Profile, 0, 0, 0, 0));
        }

        public void Rollback(CatalogRollbackPlan plan)
        {
            Writes++;
            foreach (var a in plan.Upserts) _d[a.Key] = a;
            foreach (var k in plan.Deletes) _d.Remove(k);
        }
    }

    private static Article A(string r, string d = "", string man = "M") => new() { Reference = r, Designation = d, Manufacturer = man };

    private static (MemEditor Ed, CatalogVersionService Svc) Rig(params Article[] seed)
    {
        var ed = new MemEditor();
        ed.Seed(seed);
        return (ed, new CatalogVersionService(() => ed, () => new InMemorySymbolCatalog()));
    }

    [Fact]
    public void No_catalog_open_is_refused()
    {
        var svc = new CatalogVersionService(() => null);
        svc.Invoking(s => s.Versions()).Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void Rollback_preview_counts_and_apply_writes_through_the_editor()
    {
        var (ed, svc) = Rig(A("A", "0"));
        ed.UpsertMany([A("A", "1"), A("B")], [ed.Find("A"), null], new CatalogVersionInfo(CatalogChangeKind.ImportTable, "x"));
        var pv = svc.PreviewRollback(1);
        pv.Plan.IsRefused.Should().BeFalse(string.Join(";", pv.Plan.Refusals));
        (pv.Restored, pv.Deleted, pv.CurrentVersion).Should().Be((1, 1, 2));
        svc.ApplyRollback(pv).Should().BeTrue();
        ed.Find("A")!.Designation.Should().Be("0");
        ed.Find("B").Should().BeNull();
    }

    [Fact]
    public void Rollback_to_current_state_is_a_noop_without_write()
    {
        var (ed, svc) = Rig(A("A"));
        var pv = svc.PreviewRollback(1);
        pv.IsNoop.Should().BeTrue();
        svc.ApplyRollback(pv).Should().BeFalse();
        ed.Writes.Should().Be(0);
    }

    [Fact]
    public void Unusable_history_or_broken_rows_refuse_with_a_message_never_an_exception()
    {
        var (ed, svc) = Rig(A("A"));
        ed.HistoryUsable = false;
        var pv = svc.PreviewRollback(1);
        pv.Plan.IsRefused.Should().BeTrue();
        pv.Plan.Refusals[0].Should().Contain("illisible");
        svc.Invoking(s => s.ApplyRollback(pv)).Should().Throw<InvalidOperationException>();
        ed.HistoryUsable = true; ed.BrokenRows = true;
        svc.PreviewRollback(1).Plan.Refusals[0].Should().Contain("corrompue");
    }

    [Fact]
    public void Apply_rollback_refused_on_read_only_catalog()
    {
        var (ed, svc) = Rig(A("A", "0"));
        ed.UpsertMany([A("A", "1")], [ed.Find("A")], new CatalogVersionInfo(CatalogChangeKind.Edit, "e"));
        var pv = svc.PreviewRollback(1);
        ed.IsReadOnly = true;
        svc.Invoking(s => s.ApplyRollback(pv)).Should().Throw<InvalidOperationException>().WithMessage("*lecture seule*");
    }

    [Fact]
    public void Json_preview_and_apply_use_import_json_with_file_name_only()
    {
        var (ed, svc) = Rig(A("A", "0", "Alpha"), A("B", "0", "Alpha"));
        var file = new ArticleFile { Currency = "EUR", Articles = new[] { A("A", "1", "Alpha"), A("C", "", "Alpha") }.ToValueList() };
        var pv = svc.PreviewJson(@"C:\Users\moi\données\cat.json", file, obsoleteMissing: true);
        pv.FileName.Should().Be("cat.json");
        (pv.Diff.Added.Count, pv.Diff.Changed.Count, pv.Diff.Obsoleted.Count).Should().Be((1, 1, 1));
        pv.CanApply.Should().BeTrue();
        svc.ApplyJson(pv).Should().Be(3);
        ed.LastInfo!.Kind.Should().Be(CatalogChangeKind.ImportJson);
        ed.LastInfo.Source.Should().Be("cat.json");
        ed.Find("B")!.Obsolete.Should().BeTrue();
        ed.Find("A")!.Designation.Should().Be("1");
    }

    [Fact]
    public void Json_stale_catalog_after_preview_throws_and_writes_nothing()
    {
        var (ed, svc) = Rig(A("A", "0"));
        var pv = svc.PreviewJson("x.json", new ArticleFile { Articles = new[] { A("A", "9") }.ToValueList() }, false);
        ed.UpsertMany([A("A", "autre")], [ed.Find("A")], new CatalogVersionInfo(CatalogChangeKind.Edit, "e"));
        var writes = ed.Writes;
        svc.Invoking(s => s.ApplyJson(pv)).Should().Throw<StaleCatalogException>();
        ed.Writes.Should().Be(writes);
        ed.Find("A")!.Designation.Should().Be("autre");
    }

    [Fact]
    public void Json_preview_with_errors_cannot_be_applied_and_unknown_symbols_warn()
    {
        var (_, svc) = Rig(A("A"));
        var bad = svc.PreviewJson("x.json", new ArticleFile { Currency = "USD", Articles = new[] { A("B") }.ToValueList() }, false);
        bad.CanApply.Should().BeFalse();
        svc.Invoking(s => s.ApplyJson(bad)).Should().Throw<InvalidOperationException>();
        var withSym = new Article { Reference = "S", SymbolKeys = new[] { "iec.inconnu" }.ToValueList() };
        var ok = svc.PreviewJson("x.json", new ArticleFile { Articles = new[] { withSym }.ToValueList() }, false);
        ok.CanApply.Should().BeTrue("un symbole inconnu n'est qu'un avertissement");
        ok.SymbolWarnings.Should().ContainSingle().Which.Should().Contain("iec.inconnu");
    }

    [Fact]
    public void Duplicates_are_listed_without_any_write()
    {
        var (ed, svc) = Rig(A("LC1-D09"), A("LC1D09"), A("Z"));
        svc.Duplicates().Should().ContainSingle();
        ed.Writes.Should().Be(0);
    }
}
