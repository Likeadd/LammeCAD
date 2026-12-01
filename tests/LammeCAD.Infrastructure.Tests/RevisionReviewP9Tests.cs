using System.Diagnostics;
using System.Text;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Revisions;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Revisions;
using LammeCAD.Infrastructure.Persistence;
using LammeCAD.Infrastructure.Plugins;
using LammeCAD.TestSupport;
using Xunit;

namespace LammeCAD.Infrastructure.Tests;

/// <summary>Non-régressions de la revue P9 (M2, M3, m1, m6, m7, m9). Les limites de <c>ProjectStore</c> sont des statiques : tests séquentiels.</summary>
[CollectionDefinition("revision-limits", DisableParallelization = true)]
public sealed class RevisionLimitsCollection { }

[Collection("revision-limits")]
public class RevisionReviewP9Tests : IDisposable
{
    private sealed class Clock : IClock
    {
        private int _n;
        public DateTimeOffset UtcNow => new DateTimeOffset(2026, 3, 1, 0, 0, 0, TimeSpan.Zero).AddMinutes(_n++);
    }

    private readonly int _rows = ProjectStore.MaxRevisionRows;
    private readonly long _row = ProjectStore.MaxRevisionRowBytes, _total = ProjectStore.MaxRevisionTotalBytes, _budget = ProjectStore.OpenVerifyBudgetBytes;

    public void Dispose()
    {
        ProjectStore.MaxRevisionRows = _rows;
        ProjectStore.MaxRevisionRowBytes = _row;
        ProjectStore.MaxRevisionTotalBytes = _total;
        ProjectStore.OpenVerifyBudgetBytes = _budget;
        ProjectStore.ReadHook = null;
    }

    private static (ProjectDocument Doc, RevisionLog Log, RevisionService Svc) Make(params string[] names)
    {
        var doc = new ProjectDocument();
        doc.Load(RevisionFixtures.R1());
        var log = new RevisionLog();
        var svc = new RevisionService(doc, log, new Clock(), () => "");
        foreach (var n in names) svc.Create(n, "");
        return (doc, log, svc);
    }

    private static void Exec(string path, string sql, params (string, object)[] ps)
    {
        using var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (k, v) in ps) cmd.Parameters.AddWithValue(k, v);
        cmd.ExecuteNonQuery();
    }

    private static List<string> Ids(string path)
    {
        using var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false, Mode = SqliteOpenMode.ReadOnly }.ToString());
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT id FROM revisions";
        using var r = cmd.ExecuteReader();
        var l = new List<string>();
        while (r.Read()) l.Add(r.GetString(0));
        return l;
    }

    /// <summary>Table sans clé primaire (fichier reçu) pour pouvoir y forger des doublons.</summary>
    private const string DropPrimaryKey = "CREATE TABLE r2 AS SELECT * FROM revisions; DROP TABLE revisions; ALTER TABLE r2 RENAME TO revisions;";

    // ---------- M2 ----------

    [Fact]
    public void M2_a_forged_file_of_5000_tiny_revisions_is_refused_fast_and_without_large_allocations()
    {
        using var t = new TempDir();
        var (doc, log, _) = Make("R1");
        var path = t.File("many.vcad");
        ProjectStore.Save(doc, log, path);
        // 5 000 lignes de 283 octets de charge utile compressible (scénario de la revue) : ici un GZip valide minimal répété
        var gz = RevisionCodec.Compress(new byte[250 * 1024]);
        Exec(path, "WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i+1 FROM n WHERE i<5000) " +
            "INSERT INTO revisions SELECT 'x'||i, 'n'||i, '', '2026-01-01T00:00:00.0000000Z', '', 0, '00', $p FROM n", ("$p", gz));
        long before = GC.GetTotalAllocatedBytes(true);
        var sw = Stopwatch.StartNew();
        Action open = () => ProjectStore.OpenProject(path);
        open.Should().Throw<ProjectCorruptedException>().WithMessage("*5001 révisions*");
        sw.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(1));
        (GC.GetTotalAllocatedBytes(true) - before).Should().BeLessThan(64L * 1024 * 1024);
        // la CLI (lecture seule, sans révisions) ouvre toujours le projet
        ProjectStore.OpenReadOnly(path, withRevisions: false).Document.Count.Should().Be(doc.Count);
        // jamais écrasé en silence par une surcharge sans journal
        Action save = () => ProjectStore.Save(doc, path);
        save.Should().Throw<InvalidDataException>().WithMessage("*refusé*");
    }

    [Fact]
    public void M2_per_revision_and_total_byte_limits_are_applied_at_read_time()
    {
        using var t = new TempDir();
        var (doc, log, _) = Make("R1", "R2");
        var path = t.File("p.vcad");
        ProjectStore.Save(doc, log, path);
        ProjectStore.OpenProject(path).Warnings.Should().BeEmpty();
        ProjectStore.MaxRevisionRowBytes = 10;
        Action a = () => ProjectStore.OpenProject(path);
        a.Should().Throw<ProjectCorruptedException>().WithMessage("*256 Mio*");
        ProjectStore.MaxRevisionRowBytes = _row;
        ProjectStore.MaxRevisionTotalBytes = 10;
        Action b = () => ProjectStore.OpenProject(path);
        b.Should().Throw<ProjectCorruptedException>().WithMessage("*1 Gio*");
    }

    [Fact]
    public void M2_the_global_decompression_budget_defers_the_fingerprint_check_to_the_moment_of_use()
    {
        using var t = new TempDir();
        var (doc, log, _) = Make("R1", "R2");
        var path = t.File("p.vcad");
        ProjectStore.Save(doc, log, path);
        using (var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString()))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT payload FROM revisions WHERE name='R2'";
            var p = (byte[])cmd.ExecuteScalar()!;
            p[p.Length / 2] ^= 0xFF;
            cmd.CommandText = "UPDATE revisions SET payload=$p WHERE name='R2'";
            cmd.Parameters.AddWithValue("$p", p);
            cmd.ExecuteNonQuery();
        }
        ProjectStore.OpenVerifyBudgetBytes = 1;  // budget épuisé dès la première révision : rien n'est vérifié à l'ouverture
        var file = ProjectStore.OpenProject(path);
        file.Warnings.Should().BeEmpty();
        file.Revisions.Entries.Should().OnlyContain(e => !e.Info.Corrupted);
        // empreinte vérifiée à l'emploi : la révision altérée est refusée, l'autre est lisible
        file.Revisions.Entries.Single(e => e.Info.Name == "R2").Content.Invoking(x => x.Load()).Should().Throw<InvalidDataException>();
        file.Revisions.Entries.Single(e => e.Info.Name == "R1").Content.Load().Should().HaveCount(RevisionFixtures.R1().Count);
        var svc = new RevisionService(file.Document, file.Revisions, new Clock(), () => "");
        svc.Invoking(s => s.Restore(file.Revisions.Entries.Single(e => e.Info.Name == "R2").Info.Id)).Should().Throw<InvalidOperationException>().WithMessage("*illisible*");
        // avec un budget suffisant, la même altération est signalée dès l'ouverture
        ProjectStore.OpenVerifyBudgetBytes = _budget;
        ProjectStore.OpenProject(path).Warnings.Should().ContainSingle().Which.Should().Contain("R2");
    }

    // ---------- M3 ----------

    [Fact]
    public void M3_duplicate_revision_rows_are_isolated_and_the_project_can_still_be_saved()
    {
        using var t = new TempDir();
        var (doc, log, _) = Make("R1");
        var path = t.File("dup.vcad");
        ProjectStore.Save(doc, log, path);
        Exec(path, DropPrimaryKey + " INSERT INTO revisions SELECT * FROM revisions;");   // même identifiant, même casse
        var file = ProjectStore.OpenProject(path);
        file.Revisions.Entries.Should().HaveCount(2);
        file.Revisions.Entries.Select(e => e.Info.Id).Distinct().Should().HaveCount(2);
        file.Revisions.Entries.Count(e => e.Info.Corrupted).Should().Be(1);
        file.Warnings.Should().ContainSingle().Which.Should().Contain("en double");

        ProjectStore.Save(file.Document, file.Revisions, t.File("out.vcad"));   // « Enregistrer sous » : plus d'erreur SQLite brute
        ProjectStore.Save(file.Document, file.Revisions, path);
        var ids = Ids(path);
        ids.Should().HaveCount(2).And.OnlyHaveUniqueItems();
        ProjectStore.OpenProject(path).Revisions.Entries.Should().HaveCount(2);
        // surcharge sans journal sur une destination à doublons : réussit, identifiants uniques
        Exec(path, DropPrimaryKey + " INSERT INTO revisions SELECT * FROM revisions;");
        Action act = () => ProjectStore.Save(doc, path);
        act.Should().NotThrow();
        Ids(path).Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public void M3_identifiers_differing_only_by_case_or_unreadable_are_deduplicated_and_delete_removes_one_revision()
    {
        using var t = new TempDir();
        var (doc, log, _) = Make("R1");
        var path = t.File("case.vcad");
        ProjectStore.Save(doc, log, path);
        Exec(path, DropPrimaryKey + " INSERT INTO revisions SELECT upper(id), name || 'bis', note, created_utc, author, entity_count, content_sha256, payload FROM revisions;" +
            " INSERT INTO revisions SELECT 'not-a-guid', 'X', '', created_utc, '', 0, '00', x'00' FROM revisions LIMIT 1;" +
            " INSERT INTO revisions SELECT 'not-a-guid', 'Y', '', created_utc, '', 0, '00', x'00' FROM revisions LIMIT 1;");
        var file = ProjectStore.OpenProject(path);
        file.Revisions.Entries.Should().HaveCount(4);
        file.Revisions.Entries.Select(e => e.Info.Id).Distinct().Should().HaveCount(4);
        var svc = new RevisionService(file.Document, file.Revisions, new Clock(), () => "");
        var target = file.Revisions.Entries.First(e => e.Info.Name == "R1bis");
        svc.Delete(target.Info.Id);
        file.Revisions.Entries.Should().HaveCount(3, "une seule révision est supprimée");
        file.Revisions.Entries.Should().Contain(e => e.Info.Name == "R1");
        ProjectStore.Save(file.Document, file.Revisions, path);
        Ids(path).Should().OnlyContain(i => i == i.ToLowerInvariant()).And.OnlyHaveUniqueItems();
    }

    [Fact]
    public void M3_the_log_constructor_refuses_duplicate_identifiers()
    {
        var (_, log, _) = Make("R1");
        var e = log.Entries[0];
        Action a = () => new RevisionLog(new[] { e, e });
        a.Should().Throw<ArgumentException>().WithMessage("*double*");
    }

    // ---------- m1 ----------

    [Fact]
    public void M1_the_read_only_open_reads_a_copy_so_the_ui_can_save_during_the_analysis()
    {
        using var t = new TempDir();
        var (doc, log, _) = Make("R1");
        var path = t.File("lr.vcad");
        ProjectStore.Save(doc, log, path);
        string? read = null;
        Exception? saveError = null;
        ProjectStore.ReadHook = f =>
        {
            read = f;
            // l'interface enregistre pendant que la CLI lit (scénario `lockrep` de la revue)
            try { ProjectStore.Save(doc, log, path); } catch (Exception ex) { saveError = ex; }
        };
        ProjectStore.OpenReadOnly(path).Document.Count.Should().Be(doc.Count);
        read.Should().NotBeNull().And.NotBe(path, "la lecture porte sur une copie");
        saveError.Should().BeNull();
        File.Exists(read!).Should().BeFalse("la copie est supprimée");
    }

    // ---------- m7 / m9 ----------

    [Fact]
    public void M7_a_revision_over_the_per_revision_limit_is_refused_at_open_instead_of_being_rewritten_empty()
    {
        using var t = new TempDir();
        var (doc, log, _) = Make("R1");
        var path = t.File("big.vcad");
        ProjectStore.Save(doc, log, path);
        ProjectStore.MaxRevisionRowBytes = 8;
        Action a = () => ProjectStore.OpenProject(path);
        a.Should().Throw<ProjectCorruptedException>();
        Action s = () => ProjectStore.Save(doc, path);
        s.Should().Throw<InvalidDataException>("aucune réécriture à vide de la ligne");
        ProjectStore.MaxRevisionRowBytes = _row;
        ProjectStore.OpenProject(path).Revisions.Entries.Single().Content.Load().Should().NotBeEmpty();
    }

    [Fact]
    public void M9_a_falsified_entity_count_makes_the_revision_unusable_and_a_long_note_is_corrupted()
    {
        using var t = new TempDir();
        var (doc, log, _) = Make("R1", "R2");
        var path = t.File("meta.vcad");
        ProjectStore.Save(doc, log, path);
        Exec(path, "UPDATE revisions SET entity_count = 999 WHERE name='R1'; UPDATE revisions SET note = $n WHERE name='R2'", ("$n", new string('x', 2001)));
        var file = ProjectStore.OpenProject(path);
        var r1 = file.Revisions.Entries.Single(e => e.Info.Name == "R1");
        r1.Info.Corrupted.Should().BeFalse();
        r1.Content.Invoking(c => c.Load()).Should().Throw<InvalidDataException>().WithMessage("*incohérent*");
        file.Revisions.Entries.Single(e => e.Info.Name == "R2").Info.Should().Match<RevisionInfo>(i => i.Corrupted && i.CorruptionReason == "note trop longue");
        new RevisionService(file.Document, file.Revisions, new Clock(), () => "").Invoking(s => s.Restore(r1.Info.Id)).Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void M9_unknown_root_properties_of_a_payload_are_refused()
    {
        var json = Encoding.UTF8.GetString(RevisionPayload.Canonical(RevisionFixtures.R1()));
        var forged = Encoding.UTF8.GetBytes(json.Insert(json.Length - 1, ",\"extra\":1"));
        Action a = () => RevisionPayload.Parse(forged, ProjectStore.MaxEntityJsonBytes);
        a.Should().Throw<InvalidDataException>().WithMessage("*propriété racine inconnue*");
        RevisionPayload.Parse(Encoding.UTF8.GetBytes(json), ProjectStore.MaxEntityJsonBytes).Should().NotBeEmpty();
    }

    // ---------- m6 ----------

    [Fact]
    public void M6_the_plugin_hash_delimits_files_so_two_file_sets_cannot_collide()
    {
        var nl = ((char)10).ToString();
        var x = Encoding.UTF8.GetBytes("{}");
        var y = Encoding.UTF8.GetBytes("[]");
        var merged = x.Concat(Encoding.UTF8.GetBytes("b.json" + nl)).Concat(y).ToArray();
        var one = PluginLoader.Hash(new Dictionary<string, byte[]> { ["a.json"] = merged });
        var two = PluginLoader.Hash(new Dictionary<string, byte[]> { ["a.json"] = x, ["b.json"] = y });
        one.Should().NotBe(two);
        two.Should().Be(PluginLoader.Hash(new Dictionary<string, byte[]> { ["b.json"] = y, ["a.json"] = x }), "indépendant de l'ordre d'insertion");
    }
}
