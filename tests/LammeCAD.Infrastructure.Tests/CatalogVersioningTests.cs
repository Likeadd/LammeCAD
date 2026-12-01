using FluentAssertions;
using FsCheck;
using FsCheck.Xunit;
using Microsoft.Data.Sqlite;
using LammeCAD.Application.Exchange;
using LammeCAD.Domain;
using LammeCAD.Domain.Articles;
using LammeCAD.Infrastructure.Articles;
using LammeCAD.Infrastructure.Persistence;
using Xunit;

namespace LammeCAD.Infrastructure.Tests;

/// <summary>P15 / L5-b [CRITIQUE] : versionnage du catalogue (ADR-0019 § 1), retour arrière, historique corrompu, rétention, concurrence.</summary>
public class CatalogVersioningTests
{
    private static Article A(string r, string d = "") => new() { Reference = r, Designation = d };
    private static CatalogVersionInfo Info(CatalogChangeKind k = CatalogChangeKind.ImportTable, string src = "") => new(k, "test", src);

    private static SqliteArticleCatalog Create(TempDir dir, params Article[] a) => SqliteArticleCatalog.Create(dir.File("c.vlib"), "EUR", a);

    private static void Sql(string path, string sql)
    {
        using var c = new SqliteConnection($"Data Source={path};Pooling=False");
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private static object? Scalar(string path, string sql)
    {
        using var c = new SqliteConnection($"Data Source={path};Pooling=False;Mode=ReadOnly");
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        return cmd.ExecuteScalar();
    }

    private static void Import(SqliteArticleCatalog cat, params Article[] a) =>
        cat.UpsertMany(a, a.Select(x => cat.Find(x.Reference)).ToArray(), Info());

    private static List<Article> Snapshot(IArticleCatalog c) => c.All.Select(a => a with { Updated = null }).ToList();

    [Fact]
    public void Create_writes_version_one_without_history_rows()
    {
        using var dir = new TempDir();
        var cat = Create(dir, A("A"), A("B"));
        cat.Versions.Should().ContainSingle();
        cat.Versions[0].Id.Should().Be(1);
        cat.Versions[0].Kind.Should().Be(CatalogChangeKind.Create);
        cat.Versions[0].Added.Should().Be(2);
        cat.HistoryUsable.Should().BeTrue();
        Scalar(dir.File("c.vlib"), "SELECT count(*) FROM catalog_history").Should().Be(0L);
        Scalar(dir.File("c.vlib"), "SELECT value FROM meta WHERE key='history'").Should().Be("1");
        Scalar(dir.File("c.vlib"), "SELECT value FROM meta WHERE key='format'").Should().Be(SqliteArticleCatalog.FormatName);
        SqliteArticleCatalog.Open(dir.File("c.vlib")).Versions.Should().HaveCount(1);
    }

    [Fact]
    public void Each_write_adds_exactly_one_version_with_counters()
    {
        using var dir = new TempDir();
        var cat = Create(dir, A("A", "1"), A("B", "1"), A("C", "1"));
        cat.Upsert(A("D"));
        cat.Upsert(A("A", "2"));
        cat.Remove("B");
        cat.UpsertMany([A("C", "2") with { Obsolete = true }, A("E")], [cat.Find("C"), null], Info(CatalogChangeKind.ImportJson, "x.json"));
        var v = cat.Versions;
        v.Select(x => x.Id).Should().Equal(1, 2, 3, 4, 5);
        v.Select(x => x.Kind).Should().Equal(CatalogChangeKind.Create, CatalogChangeKind.Edit, CatalogChangeKind.Edit, CatalogChangeKind.Delete, CatalogChangeKind.ImportJson);
        (v[1].Added, v[1].Changed).Should().Be((1, 0));
        (v[2].Added, v[2].Changed).Should().Be((0, 1));
        v[3].Removed.Should().Be(1);
        (v[4].Added, v[4].Obsoleted, v[4].Changed).Should().Be((1, 1, 0));
        v[4].Source.Should().Be("x.json");
        SqliteArticleCatalog.Open(dir.File("c.vlib")).Versions.Select(x => x.Id).Should().Equal(1, 2, 3, 4, 5);
        Scalar(dir.File("c.vlib"), "SELECT count(*) FROM catalog_history").Should().Be(5L);
    }

    [Fact]
    public void Write_without_effective_change_writes_no_version()
    {
        using var dir = new TempDir();
        var cat = Create(dir, A("A", "1"));
        cat.Upsert(A("A", "1"));
        cat.Remove("ABSENT").Should().BeFalse();
        cat.UpsertMany([cat.Find("A")!], [cat.Find("A")], Info());
        cat.UpsertMany([], [], Info());
        cat.Versions.Should().ContainSingle();
    }

    [Fact]
    public void Source_is_reduced_to_a_file_name_never_a_path()
    {
        using var dir = new TempDir();
        var cat = Create(dir);
        cat.UpsertMany([A("A")], [null], Info(src: @"C:\Users\moi\secret\catalogue.csv"));
        cat.Versions[^1].Source.Should().Be("catalogue.csv");
        Scalar(dir.File("c.vlib"), "SELECT source FROM catalog_versions ORDER BY id DESC LIMIT 1").Should().Be("catalogue.csv");
    }

    [Fact]
    public void B2_three_imports_then_rollback_to_version_one_restores_state_and_adds_a_rollback_version()
    {
        using var dir = new TempDir();
        var cat = Create(dir, A("A", "0"), A("B", "0"));
        var state1 = Snapshot(cat);
        Import(cat, A("A", "1"), A("C"));
        Import(cat, A("B", "2"), A("D"));
        cat.Remove("A");
        var before = cat.Versions.Count;

        var plan = CatalogRollback.Plan(cat, cat.Versions, cat.ChangesAfter(1), 1);
        plan.IsRefused.Should().BeFalse(string.Join(";", plan.Refusals));
        cat.Rollback(plan);

        Snapshot(cat).Should().Equal(state1);
        cat.Versions.Should().HaveCount(before + 1);
        cat.Versions[^1].Kind.Should().Be(CatalogChangeKind.Rollback);
        cat.Versions[^1].Label.Should().Contain("1");
        Snapshot(SqliteArticleCatalog.Open(dir.File("c.vlib"))).Should().Equal(state1);

        // idempotent : retour vers l'état courant = plan vide, aucune version
        var again = CatalogRollback.Plan(cat, cat.Versions, cat.ChangesAfter(cat.Versions[^1].Id), cat.Versions[^1].Id);
        again.Upserts.Should().BeEmpty();
        cat.Rollback(again);
        cat.Versions.Should().HaveCount(before + 1);

        // réversible : retour à la version d'avant le retour
        var back = CatalogRollback.Plan(cat, cat.Versions, cat.ChangesAfter(before), before);
        back.IsRefused.Should().BeFalse(string.Join(";", back.Refusals));
        cat.Rollback(back);
        cat.Find("D").Should().NotBeNull();
        cat.Find("A").Should().BeNull();
    }

    [Fact]
    public void Rollback_restores_the_exact_article_including_its_updated_date()
    {
        using var dir = new TempDir();
        var cat = Create(dir, A("A", "0"));
        cat.Upsert(A("A", "1"));
        var v2 = cat.Find("A")!;
        cat.Upsert(A("A", "2"));
        cat.Rollback(CatalogRollback.Plan(cat, cat.Versions, cat.ChangesAfter(2), 2));
        cat.Find("A").Should().Be(v2);
        SqliteArticleCatalog.Open(dir.File("c.vlib")).Find("A").Should().Be(v2);
    }

    [Fact]
    public void ChangesOf_returns_one_version_only()
    {
        using var dir = new TempDir();
        var cat = Create(dir, A("A"));
        cat.Upsert(A("B"));
        cat.Upsert(A("C"));
        cat.ChangesOf(2).Should().ContainSingle().Which.Key.Should().Be("B");
        cat.ChangesAfter(1).Select(c => c.Key).Should().Equal("B", "C");
    }

    [Property(MaxTest = 40, QuietOnSuccess = true)]
    public Property B3_rollback_to_any_retained_version_restores_the_recorded_state(int seed)
    {
        // ~1 500 écritures : la durabilité disque (vérifiée ailleurs) n'est pas l'objet de cette propriété et coûtait 7 min
        SqliteFile.SkipDiskSync.Value = true;
        try { return RollbackRestores(seed); }
        finally { SqliteFile.SkipDiskSync.Value = false; }
    }

    private static Property RollbackRestores(int seed)
    {
        using var dir = new TempDir();
        var rnd = new System.Random(seed);
        var cat = Create(dir, A("R0", "0"), A("R1", "0"));
        var states = new Dictionary<long, List<Article>> { [1] = Snapshot(cat) };
        string[] names = ["A", "B", "C", "D", "E"];
        for (int i = 0; i < 18; i++)
        {
            var n = names[rnd.Next(names.Length)];
            switch (rnd.Next(6))
            {
                case 0: cat.Upsert(A(n, rnd.Next(1000).ToString())); break;
                case 1: cat.Remove(n); break;
                case 2: Import(cat, A(n, rnd.Next(1000).ToString()), A(names[rnd.Next(names.Length)] + "x", "z")); break;
                case 3: cat.UpsertMany([A(n, "m" + rnd.Next(1000))], [cat.Find(n)], Info(CatalogChangeKind.ImportJson)); break;
                case 5: cat = SqliteArticleCatalog.Open(dir.File("c.vlib")); break;
                default:
                    var target = cat.Versions[rnd.Next(cat.Versions.Count)].Id;
                    cat.Rollback(CatalogRollback.Plan(cat, cat.Versions, cat.ChangesAfter(target), target));
                    break;
            }
            if (cat.Versions[^1].Id is var id && !states.ContainsKey(id)) states[id] = Snapshot(cat);
        }
        foreach (var v in cat.Versions.ToList())
        {
            var plan = CatalogRollback.Plan(cat, cat.Versions, cat.ChangesAfter(v.Id), v.Id);
            if (plan.IsRefused) return false.Label("refus : " + string.Join(";", plan.Refusals));
            cat.Rollback(plan);
            if (!Snapshot(cat).SequenceEqual(states[v.Id])) return false.Label($"état de la version {v.Id} non restitué");
        }
        cat = SqliteArticleCatalog.Open(dir.File("c.vlib"));
        var below = cat.Versions[0].Id - 1; // cible « plus ancienne conservée − 1 » (état juste avant la plus ancienne version conservée)
        if (below >= 1 && states.TryGetValue(below, out var belowState))
        {
            var p = CatalogRollback.Plan(cat, cat.Versions, cat.ChangesAfter(below), below);
            if (p.IsRefused) return false.Label("refus min-1 : " + string.Join(";", p.Refusals));
            cat.Rollback(p);
            if (!Snapshot(cat).SequenceEqual(belowState)) return false.Label("état min-1 non restitué");
        }
        return true.ToProperty();
    }

    [Fact]
    public void B4_concurrent_modification_between_preview_and_apply_throws_stale_and_leaves_file_unchanged()
    {
        using var dir = new TempDir();
        var first = Create(dir, A("A", "0"));
        first.Upsert(A("A", "1"));
        var second = SqliteArticleCatalog.Open(dir.File("c.vlib"));
        var plan = CatalogRollback.Plan(first, first.Versions, first.ChangesAfter(1), 1);
        second.Upsert(A("A", "autre"));
        var bytesBefore = Scalar(dir.File("c.vlib"), "SELECT json FROM articles WHERE key='A'");
        FluentActions.Invoking(() => first.Rollback(plan)).Should().Throw<StaleCatalogException>();
        Scalar(dir.File("c.vlib"), "SELECT json FROM articles WHERE key='A'").Should().Be(bytesBefore);
        Scalar(dir.File("c.vlib"), "SELECT count(*) FROM catalog_versions").Should().Be(3L);
        first.Find("A")!.Designation.Should().Be("1", "la mémoire n'est pas modifiée par un refus");
    }

    [Fact]
    public void B4_stale_upsert_many_writes_no_version()
    {
        using var dir = new TempDir();
        var first = Create(dir, A("A", "0"));
        var second = SqliteArticleCatalog.Open(dir.File("c.vlib"));
        second.Upsert(A("A", "1"));
        FluentActions.Invoking(() => first.UpsertMany([A("A", "9")], [first.Find("A")], Info())).Should().Throw<StaleCatalogException>();
        Scalar(dir.File("c.vlib"), "SELECT count(*) FROM catalog_versions").Should().Be(2L);
    }

    [Fact]
    public void B5_failure_during_the_history_write_writes_neither_articles_nor_version()
    {
        using var dir = new TempDir();
        var cat = Create(dir, A("A", "0"));
        cat.Upsert(A("B"));
        Sql(dir.File("c.vlib"), "CREATE TRIGGER boom BEFORE INSERT ON catalog_history BEGIN SELECT RAISE(ABORT, 'panne injectée'); END");
        FluentActions.Invoking(() => cat.UpsertMany([A("A", "1"), A("Z")], [cat.Find("A"), null], Info())).Should().Throw<SqliteException>();
        FluentActions.Invoking(() => cat.Upsert(A("Y"))).Should().Throw<SqliteException>();
        FluentActions.Invoking(() => cat.Remove("B")).Should().Throw<SqliteException>();
        Scalar(dir.File("c.vlib"), "SELECT count(*) FROM articles").Should().Be(2L);
        Scalar(dir.File("c.vlib"), "SELECT count(*) FROM catalog_versions").Should().Be(2L);
        Scalar(dir.File("c.vlib"), "SELECT value FROM meta WHERE key='count'").Should().Be("2");
        cat.Find("Z").Should().BeNull();
        cat.Find("B").Should().NotBeNull();
        cat.Versions.Should().HaveCount(2);
    }

    [Fact]
    public void B5_failure_during_the_version_write_also_rolls_back_the_articles()
    {
        using var dir = new TempDir();
        var cat = Create(dir, A("A", "0"));
        Sql(dir.File("c.vlib"), "CREATE TRIGGER boom BEFORE INSERT ON catalog_versions BEGIN SELECT RAISE(ABORT, 'panne'); END");
        FluentActions.Invoking(() => cat.Upsert(A("B"))).Should().Throw<SqliteException>();
        Scalar(dir.File("c.vlib"), "SELECT count(*) FROM articles").Should().Be(1L);
    }

    [Fact]
    public void B6_retention_keeps_200_versions_and_deletes_old_history_rows()
    {
        using var dir = new TempDir();
        var cat = Create(dir, A("A", "0"));
        for (int i = 2; i <= 205; i++) cat.Upsert(A("A", i.ToString()));
        cat.Versions.Should().HaveCount(CatalogRollback.MaxVersions);
        cat.Versions[0].Id.Should().Be(6);
        Scalar(dir.File("c.vlib"), "SELECT count(*) FROM catalog_versions").Should().Be(200L);
        Scalar(dir.File("c.vlib"), "SELECT count(*) FROM catalog_history WHERE version < 6").Should().Be(0L);
        Scalar(dir.File("c.vlib"), "SELECT count(*) FROM catalog_history").Should().Be(200L);
        var reopened = SqliteArticleCatalog.Open(dir.File("c.vlib"));
        reopened.Versions.Should().HaveCount(200);
        // cible hors rétention refusée ; la plus ancienne conservée − 1 est permise (Create n'est plus conservée)
        CatalogRollback.Plan(cat, cat.Versions, cat.ChangesAfter(2), 2).IsRefused.Should().BeTrue();
        var p = CatalogRollback.Plan(cat, cat.Versions, cat.ChangesAfter(5), 5);
        p.IsRefused.Should().BeFalse(string.Join(";", p.Refusals));
        cat.Rollback(p);
        cat.Find("A")!.Designation.Should().Be("5");
    }

    [Fact]
    public void B7_legacy_vlib_without_history_tables_opens_unchanged_and_first_write_creates_them()
    {
        using var dir = new TempDir();
        var path = dir.File("c.vlib");
        Create(dir, A("A", "0"));
        Sql(path, "DROP TABLE catalog_history; DROP TABLE catalog_versions; DELETE FROM meta WHERE key='history'");
        var legacy = SqliteArticleCatalog.Open(path);
        legacy.Count.Should().Be(1);
        legacy.Versions.Should().BeEmpty();
        legacy.HistoryUsable.Should().BeTrue();
        CatalogRollback.Plan(legacy, legacy.Versions, [], 1).IsRefused.Should().BeTrue();

        legacy.Upsert(A("B"));
        legacy.Versions.Should().ContainSingle().Which.Id.Should().Be(1);
        legacy.Versions[0].Kind.Should().Be(CatalogChangeKind.Edit);
        Scalar(path, "SELECT count(*) FROM sqlite_master WHERE name IN ('catalog_versions','catalog_history')").Should().Be(2L);
        Scalar(path, "SELECT value FROM meta WHERE key='format'").Should().Be(SqliteArticleCatalog.FormatName);
        // les colonnes de articles sont celles du code P14
        using var c = new SqliteConnection($"Data Source={path};Pooling=False;Mode=ReadOnly");
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT group_concat(name) FROM pragma_table_info('articles')";
        cmd.ExecuteScalar().Should().Be("key,family,manufacturer,supplier,obsolete,json");

        // retour à l'état d'avant la première écriture (cible min − 1)
        var plan = CatalogRollback.Plan(legacy, legacy.Versions, legacy.ChangesAfter(0), 0);
        plan.IsRefused.Should().BeFalse(string.Join(";", plan.Refusals));
        legacy.Rollback(plan);
        legacy.Find("B").Should().BeNull();
        legacy.Find("A").Should().NotBeNull();
    }

    [Fact]
    public void B8_corrupted_history_row_opens_the_catalog_but_refuses_rollback()
    {
        using var dir = new TempDir();
        var cat = Create(dir, A("A", "0"));
        cat.Upsert(A("A", "1"));
        Sql(dir.File("c.vlib"), "UPDATE catalog_history SET after_json='{pas du json'");
        var re = SqliteArticleCatalog.Open(dir.File("c.vlib"));
        re.Count.Should().Be(1);
        re.Find("A")!.Designation.Should().Be("1");
        re.HistoryUsable.Should().BeFalse();
        FluentActions.Invoking(() => re.ChangesAfter(1)).Should().Throw<CatalogHistoryException>();
        re.Upsert(A("C"));
        re.Versions[^1].Id.Should().Be(3, "les nouvelles écritures continuent d'ajouter des versions");
        re.Find("C").Should().NotBeNull();
    }

    [Theory]
    [InlineData("-5", "https://x.test/a.pdf", "A")]
    [InlineData("5", "file:///C:/Windows/System32/calc.exe", "A")]
    public void B8bis_valid_json_but_invalid_article_in_history_is_refused_and_catalog_stays_openable(string price, string url, string refKey)
    {
        using var dir = new TempDir();
        var cat = Create(dir, A(refKey, "0"));
        cat.Upsert(A(refKey, "1"));
        var json = $"{{\"reference\":\"{refKey}\",\"designation\":\"0\",\"price\":{price},\"datasheetUrl\":\"{url}\"}}";
        using (var c = new SqliteConnection($"Data Source={dir.File("c.vlib")};Pooling=False"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "UPDATE catalog_history SET before_json=$j";
            cmd.Parameters.AddWithValue("$j", json);
            cmd.ExecuteNonQuery();
        }
        var re = SqliteArticleCatalog.Open(dir.File("c.vlib"));
        FluentActions.Invoking(() => re.ChangesAfter(1)).Should().Throw<CatalogHistoryException>();
        re.HistoryUsable.Should().BeFalse();
        // défense en profondeur : un plan fabriqué à la main n'écrit pas non plus un article invalide
        var bad = new Article { Reference = refKey, Designation = "0", Price = -5m, DatasheetUrl = url };
        var plan = new CatalogRollbackPlan(1, new[] { bad }.ToValueList(), ValueList<string>.Empty, new[] { re.Find(refKey) }.ToValueList(), ValueList<string>.Empty);
        FluentActions.Invoking(() => cat.Rollback(plan)).Should().Throw<Exception>();
        SqliteArticleCatalog.Open(dir.File("c.vlib")).Find(refKey)!.Designation.Should().Be("1");
    }

    [Fact]
    public void M1_second_instance_already_wrote_the_same_thing_memory_follows_the_file()
    {
        using var dir = new TempDir();
        var i1 = Create(dir, A("A", "0"), A("B", "0"));
        var i2 = SqliteArticleCatalog.Open(dir.File("c.vlib"));
        i2.Upsert(A("A", "1"));
        i1.Upsert(A("A", "1"));
        i1.Find("A")!.Designation.Should().Be("1");
        i2.Remove("B");
        i1.Remove("B").Should().BeTrue();
        i1.Find("B").Should().BeNull();
        i1.Count.Should().Be(1);
        i1.Versions.Should().HaveCount(1, "aucune écriture effective, aucune version");
    }

    [Fact]
    public void Currency_is_not_adopted_without_an_effective_change()
    {
        using var dir = new TempDir();
        var cat = SqliteArticleCatalog.Create(dir.File("c.vlib"), "", [A("A", "1")]);
        cat.UpsertMany([cat.Find("A")!], [cat.Find("A")], Info(), "USD");
        cat.Currency.Should().BeEmpty();
        SqliteArticleCatalog.Open(dir.File("c.vlib")).Currency.Should().BeEmpty();
        cat.Versions.Should().ContainSingle();
    }

    [Theory]
    [InlineData("UPDATE catalog_history SET key='a'")]
    [InlineData("UPDATE catalog_history SET version=99")]
    [InlineData("UPDATE catalog_history SET before_json=NULL, after_json=NULL")]
    [InlineData("UPDATE catalog_versions SET kind='nimportequoi'")]
    [InlineData("UPDATE catalog_versions SET created_utc='hier'")]
    [InlineData("UPDATE catalog_versions SET added=-4")]
    [InlineData("DROP TABLE catalog_history")]
    public void Other_history_corruptions_never_prevent_opening(string sql)
    {
        using var dir = new TempDir();
        var cat = Create(dir, A("A", "0"));
        cat.Upsert(A("A", "1"));
        Sql(dir.File("c.vlib"), sql);
        var re = SqliteArticleCatalog.Open(dir.File("c.vlib"));
        re.Count.Should().Be(1);
        re.HistoryUsable.Should().BeFalse();
    }

    [Fact]
    public void Rollback_with_refused_plan_or_read_only_catalog_throws()
    {
        using var dir = new TempDir();
        var cat = Create(dir, A("A"));
        cat.Upsert(A("B"));
        var refused = CatalogRollback.Plan(cat, cat.Versions, [], 77);
        FluentActions.Invoking(() => cat.Rollback(refused)).Should().Throw<InvalidOperationException>();
        var plan = CatalogRollback.Plan(cat, cat.Versions, cat.ChangesAfter(1), 1);
        File.SetAttributes(dir.File("c.vlib"), FileAttributes.ReadOnly);
        try { FluentActions.Invoking(() => cat.Rollback(plan)).Should().Throw<InvalidOperationException>().WithMessage("*lecture seule*"); }
        finally { File.SetAttributes(dir.File("c.vlib"), FileAttributes.Normal); }
        cat.Find("B").Should().NotBeNull();
    }

    [Fact]
    public void Legacy_import_of_a_json_file_is_versioned_as_import_json_and_adopts_currency()
    {
        using var dir = new TempDir();
        var cat = SqliteArticleCatalog.Create(dir.File("c.vlib"), "", [A("A")]);
        cat.Import(new ArticleFile { Currency = "EUR", Articles = new[] { A("B") }.ToValueList() });
        cat.Currency.Should().Be("EUR");
        cat.Versions[^1].Kind.Should().Be(CatalogChangeKind.ImportJson);
        SqliteArticleCatalog.Open(dir.File("c.vlib")).Currency.Should().Be("EUR");
    }

    [Fact]
    public void Upsert_many_currency_adoption_and_mismatch()
    {
        using var dir = new TempDir();
        var cat = SqliteArticleCatalog.Create(dir.File("c.vlib"), "", [A("A")]);
        cat.UpsertMany([A("B")], [null], Info(), "EUR");
        cat.Currency.Should().Be("EUR");
        FluentActions.Invoking(() => cat.UpsertMany([A("C")], [null], Info(), "USD")).Should().Throw<Exception>();
        cat.Find("C").Should().BeNull();
    }
}

/// <summary>Revue L7-h (m1) : sans <see cref="SqliteFile.SkipDiskSync"/>, une connexion reste en <c>synchronous=FULL</c>.</summary>
public class DiskSyncGuardTests
{
    private static long Synchronous(string path)
    {
        using var c = SqliteFile.Connect(path, SqliteOpenMode.ReadWriteCreate);
        return (long)SqliteFile.Scalar(c, "PRAGMA synchronous")!;
    }

    [Fact]
    public async Task Connections_keep_full_synchronous_unless_the_test_flag_is_set()
    {
        using var dir = new TempDir();
        var path = dir.File("s.db");
        Synchronous(path).Should().Be(2);
        SqliteFile.SkipDiskSync.Value = true;
        try { Synchronous(path).Should().Be(0); }
        finally { SqliteFile.SkipDiskSync.Value = false; }
        Synchronous(path).Should().Be(2);
        (await Task.Run(() => Synchronous(path))).Should().Be(2);
    }
}
