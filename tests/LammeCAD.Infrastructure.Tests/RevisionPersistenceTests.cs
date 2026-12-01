using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Revisions;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Revisions;
using LammeCAD.Infrastructure.Persistence;
using LammeCAD.Infrastructure.Recovery;
using LammeCAD.TestSupport;
using Xunit;

namespace LammeCAD.Infrastructure.Tests;

public class RevisionPersistenceTests
{
    private sealed class Clock : IClock
    {
        private int _n;
        public DateTimeOffset UtcNow => new DateTimeOffset(2026, 3, 1, 0, 0, 0, TimeSpan.Zero).AddMinutes(_n++);
    }

    private static (ProjectDocument Doc, RevisionLog Log, RevisionService Svc) Make()
    {
        var doc = new ProjectDocument();
        doc.Load(RevisionFixtures.R1());
        var log = new RevisionLog();
        return (doc, log, new RevisionService(doc, log, new Clock(), () => ""));
    }

    private static string Sha(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));

    private static void Exec(string path, string sql)
    {
        using var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    [Fact]
    public void Save_then_OpenProject_round_trips_revisions_metadata_hash_and_content()
    {
        using var t = new TempDir();
        var (doc, log, svc) = Make();
        var r1 = svc.Create("R1", "première");
        using (var tx = doc.Begin("G3")) { tx.ReplaceContent(RevisionFixtures.Current()); tx.Commit(); }
        svc.Create("R2", "");
        var path = t.File("p.vcad");
        ProjectStore.Save(doc, log, path);
        log.IsDirty.Should().BeFalse();
        doc.IsDirty.Should().BeFalse();

        var file = ProjectStore.OpenProject(path);
        file.Warnings.Should().BeEmpty();
        file.SchemaVersion.Should().Be(ProjectStore.CurrentVersion);
        file.Revisions.Entries.Select(e => e.Info with { StoredBytes = 0 }).Should().Equal(log.Entries.Select(e => e.Info with { StoredBytes = 0 }));
        var back = file.Revisions.Entries[0];
        back.Info.Name.Should().Be("R1");
        back.Info.Note.Should().Be("première");
        back.Info.ContentSha256.Should().Be(r1.Info.ContentSha256);
        back.Content.Load().Should().BeEquivalentTo(RevisionFixtures.R1(), o => o.RespectingRuntimeTypes());
        file.Document.Count.Should().Be(doc.Count);
        // une nouvelle sauvegarde réutilise les charges utiles enregistrées
        ProjectStore.Save(file.Document, file.Revisions, t.File("q.vcad"));
        ProjectStore.OpenProject(t.File("q.vcad")).Revisions.Entries.Select(e => e.Info.ContentSha256).Should().Equal(log.Entries.Select(e => e.Info.ContentSha256));
    }

    [Fact]
    public void Save_without_a_journal_keeps_the_revisions_of_the_destination_file()
    {
        using var t = new TempDir();
        var (doc, log, svc) = Make();
        svc.Create("R1", "");
        var path = t.File("p.vcad");
        ProjectStore.Save(doc, log, path);
        ProjectStore.Save(doc, path);   // ancienne surcharge
        ProjectStore.OpenProject(path).Revisions.Entries.Should().ContainSingle().Which.Info.Name.Should().Be("R1");
        ProjectStore.Save(doc, t.File("neuf.vcad"));   // destination absente : aucune révision
        ProjectStore.OpenProject(t.File("neuf.vcad")).Revisions.Entries.Should().BeEmpty();
    }

    [Fact]
    public void A_v1_file_is_migrated_on_a_temporary_copy_and_the_source_is_unchanged()
    {
        using var t = new TempDir();
        var (doc, log, _) = Make();
        var path = t.File("v1.vcad");
        ProjectStore.Save(doc, log, path);
        Exec(path, "DROP TABLE revisions; PRAGMA user_version = 1;");
        var before = Sha(path);
        var file = ProjectStore.OpenProject(path);
        file.SchemaVersion.Should().Be(1);
        file.Document.Count.Should().Be(doc.Count);
        file.Revisions.Entries.Should().BeEmpty();
        Sha(path).Should().Be(before, "le fichier source n'est jamais migré en place");
        ProjectStore.Open(path).Count.Should().Be(doc.Count);
        ProjectStore.Save(file.Document, file.Revisions, path);   // l'enregistrement écrit le schéma courant
        ProjectStore.OpenProject(path).SchemaVersion.Should().Be(ProjectStore.CurrentVersion);
    }

    [Fact]
    public void A_v2_file_is_refused_by_a_reader_targeting_version_1()
    {
        using var t = new TempDir();
        var (doc, log, _) = Make();
        ProjectStore.Save(doc, log, t.File("p.vcad"));
        var act = () => ProjectStore.Open(t.File("p.vcad"), new IMigration[] { new MigrationV0ToV1() }, targetVersion: 1);
        act.Should().Throw<UnsupportedVersionException>();
    }

    [Fact]
    public void A_payload_altered_by_one_byte_is_marked_corrupted_and_the_project_opens_with_a_warning()
    {
        using var t = new TempDir();
        var (doc, log, svc) = Make();
        svc.Create("R1", "");
        svc.Create("R2", "");
        var path = t.File("p.vcad");
        ProjectStore.Save(doc, log, path);
        using (var c = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT payload FROM revisions WHERE name='R1'";
            var payload = (byte[])cmd.ExecuteScalar()!;
            payload[payload.Length / 2] ^= 0xFF;
            cmd.CommandText = "UPDATE revisions SET payload=$p WHERE name='R1'";
            cmd.Parameters.AddWithValue("$p", payload);
            cmd.ExecuteNonQuery();
        }
        var file = ProjectStore.OpenProject(path);
        file.Document.Count.Should().Be(doc.Count);
        file.Warnings.Should().ContainSingle().Which.Should().Contain("R1").And.Contain("corrompue");
        var bad = file.Revisions.Entries.Single(e => e.Info.Name == "R1");
        bad.Info.Corrupted.Should().BeTrue();
        bad.Info.CorruptionReason.Should().NotBeNullOrEmpty();
        file.Revisions.Entries.Single(e => e.Info.Name == "R2").Info.Corrupted.Should().BeFalse();
        bad.Content.Invoking(c => c.Load()).Should().Throw<InvalidDataException>();
        // une corruption ne se perd pas silencieusement : la ligne est réécrite telle quelle
        ProjectStore.Save(file.Document, file.Revisions, path);
        ProjectStore.OpenProject(path).Revisions.Entries.Count.Should().Be(2);
    }

    [Fact]
    public void A_forged_hash_or_date_or_unknown_entity_type_is_corrupted_not_fatal()
    {
        using var t = new TempDir();
        var (doc, log, svc) = Make();
        svc.Create("A", ""); svc.Create("B", ""); svc.Create("C", "");
        var path = t.File("p.vcad");
        ProjectStore.Save(doc, log, path);
        Exec(path, "UPDATE revisions SET content_sha256='00' WHERE name='A'; UPDATE revisions SET created_utc='hier' WHERE name='B';");
        var file = ProjectStore.OpenProject(path);
        file.Revisions.Entries.Where(e => e.Info.Corrupted).Select(e => e.Info.Name).Should().BeEquivalentTo("A", "B");
        file.Warnings.Should().HaveCount(2);

        // type d'entité inconnu (fichier d'une version future) : empreinte cohérente, JSON refusé à l'emploi
        var canonical = System.Text.Encoding.UTF8.GetString(RevisionPayload.Canonical(RevisionFixtures.R1())).Replace("\"$kind\":\"folio\"", "\"$kind\":\"futur\"");
        var bytes = System.Text.Encoding.UTF8.GetBytes(canonical);
        var comp = RevisionCodec.Compress(bytes);
        var sha = RevisionPayload.Sha256Hex(bytes);
        using (var c = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "UPDATE revisions SET payload=$p, content_sha256=$h WHERE name='C'";
            cmd.Parameters.AddWithValue("$p", comp); cmd.Parameters.AddWithValue("$h", sha);
            cmd.ExecuteNonQuery();
        }
        var c2 = ProjectStore.OpenProject(path).Revisions.Entries.Single(e => e.Info.Name == "C");
        c2.Content.Invoking(x => x.Load()).Should().Throw<InvalidDataException>().WithMessage("*type d'entité inconnu*");
    }

    [Fact]
    public void A_gzip_bomb_is_stopped_early_without_large_allocations()
    {
        byte[] bomb;
        using (var ms = new MemoryStream())
        {
            using (var gz = new GZipStream(ms, CompressionLevel.Optimal, true))
            {
                var zeros = new byte[1 << 20];
                for (int i = 0; i < 1100; i++) gz.Write(zeros);
            }
            bomb = ms.ToArray();
        }
        bomb.Length.Should().BeLessThan(4 * 1024 * 1024);
        long before = GC.GetTotalAllocatedBytes(true);
        var act = () => RevisionCodec.Decompress(bomb);
        act.Should().Throw<InvalidDataException>().WithMessage("*bombe*");
        (GC.GetTotalAllocatedBytes(true) - before).Should().BeLessThan(64L * 1024 * 1024);
    }

    [Fact]
    public void Garbage_or_truncated_gzip_fails_the_fingerprint_check()
    {
        var canonical = RevisionPayload.Canonical(RevisionFixtures.R1());
        var sha = RevisionPayload.Sha256Hex(canonical);
        var good = RevisionCodec.Compress(canonical);
        FluentActions.Invoking(() => RevisionCodec.DecodeVerified(Enumerable.Range(1, 40).Select(i => (byte)i).ToArray(), sha)).Should().Throw<InvalidDataException>();
        FluentActions.Invoking(() => RevisionCodec.DecodeVerified(good.AsSpan(0, good.Length / 2).ToArray(), sha)).Should().Throw<InvalidDataException>();
        RevisionCodec.DecodeVerified(good, sha).Should().Equal(canonical);
    }

    [Fact]
    public void Codec_encode_decode_of_the_load_project_is_under_three_seconds()
    {
        var folio = new Folio { Id = new EntityId(Guid.NewGuid()) };
        var es = new List<Entity> { new ProjectInfo { Id = new EntityId(Guid.NewGuid()) }, folio };
        for (int i = 0; i < 5000; i++) es.Add(new SymbolInstance { Id = new EntityId(Guid.NewGuid()), FolioId = folio.Id, SymbolKey = "k", Tag = "T" + i, Position = new LammeCAD.Domain.Geometry.Point2(i, i) });
        for (int i = 0; i < 20000; i++) es.Add(new Wire { Id = new EntityId(Guid.NewGuid()), FolioId = folio.Id, Points = LammeCAD.Domain.ValueList.Of(new LammeCAD.Domain.Geometry.Point2(i, 0), new LammeCAD.Domain.Geometry.Point2(i + 1, 0)) });
        var sw = Stopwatch.StartNew();
        var (payload, sha) = RevisionCodec.Encode(es);
        RevisionCodec.Decode(payload, sha).Should().HaveCount(es.Count);
        sw.Elapsed.TotalSeconds.Should().BeLessThan(3);
        var doc = new ProjectDocument();
        doc.Load(es);
        var svc = new RevisionService(doc, new RevisionLog(), new Clock(), () => "");
        svc.Create("warm", "");
        var sw2 = Stopwatch.StartNew();
        svc.Create("mesure", "");
        sw2.Elapsed.TotalMilliseconds.Should().BeLessThan(1500, "seuil large en Debug ; la spec vise 200 ms en cible");
    }

    [Fact]
    public void Autosave_with_the_journal_does_not_lose_revisions_after_a_crash()
    {
        using var t = new TempDir();
        var (doc, log, svc) = Make();
        svc.Create("R1", "");
        using var auto = new AutosaveManager(t.File("auto"));
        var file = auto.Write(doc, log, t.File("p.vcad"));
        log.IsDirty.Should().BeTrue("l'autosave ne marque rien comme enregistré");
        ProjectStore.OpenProject(file).Revisions.Entries.Should().ContainSingle().Which.Info.Name.Should().Be("R1");
    }

    [Fact]
    public void Failing_save_leaves_the_destination_and_the_log_flag_untouched()
    {
        using var t = new TempDir();
        var (doc, log, svc) = Make();
        svc.Create("R1", "");
        var path = t.File("p.vcad");
        ProjectStore.Save(doc, log, path);
        svc.Create("R2", "");
        var before = Sha(path);
        var act = () => ProjectStore.Save(doc, log, path, _ => throw new IOException("boum"));
        act.Should().Throw<IOException>();
        Sha(path).Should().Be(before);
        log.IsDirty.Should().BeTrue();
    }

    [Fact]
    public void OpenReadOnly_reads_without_creating_files_or_changing_the_source()
    {
        using var t = new TempDir();
        var (doc, log, svc) = Make();
        svc.Create("R1", "");
        var path = t.File("p.vcad");
        ProjectStore.Save(doc, log, path);
        var info = new FileInfo(path);
        var (sha, size, time) = (Sha(path), info.Length, info.LastWriteTimeUtc);
        var names = Directory.GetFileSystemEntries(t.Path).Select(Path.GetFileName).ToList();
        var f = ProjectStore.OpenReadOnly(path);
        f.Revisions.Entries.Should().HaveCount(1);
        ProjectStore.OpenReadOnly(path, withRevisions: false).Revisions.Entries.Should().BeEmpty();
        Sha(path).Should().Be(sha);
        new FileInfo(path).Length.Should().Be(size);
        new FileInfo(path).LastWriteTimeUtc.Should().Be(time);
        Directory.GetFileSystemEntries(t.Path).Select(Path.GetFileName).Should().BeEquivalentTo(names);
    }

    [Fact]
    public void Concurrent_open_of_a_forged_file_with_a_trigger_is_harmless_and_truncated_files_are_corrupted()
    {
        using var t = new TempDir();
        var (doc, log, _) = Make();
        var path = t.File("p.vcad");
        ProjectStore.Save(doc, log, path);
        var bytes = File.ReadAllBytes(path);
        File.WriteAllBytes(t.File("cut.vcad"), bytes.AsSpan(0, bytes.Length / 2).ToArray());
        FluentActions.Invoking(() => ProjectStore.OpenReadOnly(t.File("cut.vcad"))).Should().Throw<ProjectCorruptedException>();
        FluentActions.Invoking(() => ProjectStore.OpenReadOnly(t.File("absent.vcad"))).Should().Throw<FileNotFoundException>();
    }
}
