using FluentAssertions;
using Microsoft.Data.Sqlite;
using LammeCAD.Application.Documents;
using LammeCAD.Domain.Entities;
using LammeCAD.Infrastructure.Persistence;
using Xunit;

namespace LammeCAD.Infrastructure.Tests;

public class ProjectStoreTests
{
    [Fact]
    public void RoundTrip_preserves_every_entity_type()
    {
        using var t = new TempDir();
        var doc = Samples.FullDocument();
        doc.Entities.Select(e => e.GetType()).Distinct().Should().HaveCount(7);
        var path = t.File("a.vcad");

        ProjectStore.Save(doc, path);
        var loaded = ProjectStore.Open(path);

        loaded.Count.Should().Be(doc.Count);
        foreach (var e in doc.Entities) loaded.Get(e.Id).Should().Be(e);
        doc.IsDirty.Should().BeFalse();
        loaded.IsDirty.Should().BeFalse();
        Directory.GetFiles(t.Path).Should().ContainSingle();
    }

    [Fact]
    public void Save_overwrites_existing_file()
    {
        using var t = new TempDir();
        var path = t.File("a.vcad");
        ProjectStore.Save(ProjectDocument.CreateNew("A"), path);
        var doc = Samples.FullDocument();
        ProjectStore.Save(doc, path);
        ProjectStore.Open(path).Count.Should().Be(doc.Count);
        Directory.GetFiles(t.Path).Should().ContainSingle();
    }

    [Fact]
    public void Failure_during_write_leaves_original_intact_and_removes_temp()
    {
        using var t = new TempDir();
        var path = t.File("a.vcad");
        var original = Samples.FullDocument();
        ProjectStore.Save(original, path);
        var bytes = File.ReadAllBytes(path);

        var other = ProjectDocument.CreateNew("Autre");
        var act = () => ProjectStore.Save(other, path, tmp =>
        {
            File.Exists(tmp).Should().BeTrue();
            throw new IOException("disque plein simulé");
        });

        act.Should().Throw<IOException>();
        File.ReadAllBytes(path).Should().Equal(bytes);
        Directory.GetFiles(t.Path).Should().ContainSingle();
        other.IsDirty.Should().BeFalse("CreateNew n'a pas d'historique ; MarkSaved n'est pas appelé en cas d'échec");
    }

    [Fact]
    public void Failure_marks_nothing_saved()
    {
        using var t = new TempDir();
        var doc = Samples.FullDocument();
        doc.IsDirty.Should().BeTrue();
        var act = () => ProjectStore.Save(doc, t.File("a.vcad"), _ => throw new IOException("x"));
        act.Should().Throw<IOException>();
        doc.IsDirty.Should().BeTrue();
        File.Exists(t.File("a.vcad")).Should().BeFalse();
    }

    [Fact]
    public void Truncated_file_throws_ProjectCorrupted()
    {
        using var t = new TempDir();
        var path = t.File("a.vcad");
        ProjectStore.Save(Samples.FullDocument(), path);
        var bytes = File.ReadAllBytes(path);
        File.WriteAllBytes(path, bytes[..(bytes.Length / 2)]);

        var act = () => ProjectStore.Open(path);
        act.Should().Throw<ProjectCorruptedException>();
    }

    [Fact]
    public void Garbage_file_throws_ProjectCorrupted()
    {
        using var t = new TempDir();
        var path = t.File("a.vcad");
        File.WriteAllText(path, new string('x', 5000));
        var act = () => ProjectStore.Open(path);
        act.Should().Throw<ProjectCorruptedException>();
    }

    [Fact]
    public void Foreign_sqlite_file_is_refused()
    {
        using var t = new TempDir();
        var path = t.File("a.vcad");
        using (var c = SqliteFile.Connect(path, SqliteOpenMode.ReadWriteCreate)) SqliteFile.Exec(c, "CREATE TABLE x(a)");
        var act = () => ProjectStore.Open(path);
        act.Should().Throw<ProjectCorruptedException>();
    }

    [Fact]
    public void Newer_version_throws_UnsupportedVersion()
    {
        using var t = new TempDir();
        var path = t.File("a.vcad");
        ProjectStore.Save(ProjectDocument.CreateNew("A"), path);
        using (var c = SqliteFile.Connect(path, SqliteOpenMode.ReadWrite)) SqliteFile.Exec(c, "PRAGMA user_version = 99");

        var act = () => ProjectStore.Open(path);
        act.Should().Throw<UnsupportedVersionException>().Which.Found.Should().Be(99);
    }

    [Fact]
    public void Invalid_entity_json_is_explicit_error()
    {
        using var t = new TempDir();
        var path = t.File("a.vcad");
        ProjectStore.Save(Samples.FullDocument(), path);
        using (var c = SqliteFile.Connect(path, SqliteOpenMode.ReadWrite))
            SqliteFile.Exec(c, "UPDATE entities SET json='{\"$kind\":\"inconnu\"}' WHERE rowid=(SELECT min(rowid) FROM entities)");

        var act = () => ProjectStore.Open(path);
        act.Should().Throw<ProjectCorruptedException>();
    }

    [Fact]
    public void Missing_entity_is_detected()
    {
        using var t = new TempDir();
        var path = t.File("a.vcad");
        ProjectStore.Save(Samples.FullDocument(), path);
        using (var c = SqliteFile.Connect(path, SqliteOpenMode.ReadWrite))
            SqliteFile.Exec(c, "DELETE FROM entities WHERE rowid=(SELECT min(rowid) FROM entities)");

        var act = () => ProjectStore.Open(path);
        act.Should().Throw<ProjectCorruptedException>();
    }

    [Fact]
    public void Oversized_entity_is_refused_on_save()
    {
        using var t = new TempDir();
        var doc = ProjectDocument.CreateNew("A");
        using (var tx = doc.Begin("big"))
        {
            tx.Update<ProjectInfo>(doc.Info!.Id, i => i with { Client = new string('x', ProjectStore.MaxEntityJsonBytes + 1) });
            tx.Commit();
        }
        var act = () => ProjectStore.Save(doc, t.File("a.vcad"));
        act.Should().Throw<InvalidDataException>();
        Directory.GetFiles(t.Path).Should().BeEmpty();
    }

    private sealed class SyntheticV2ToV3 : IMigration
    {
        public int From => 2;
        public void Apply(SqliteConnection c) => SqliteFile.Exec(c, "INSERT INTO meta(key,value) VALUES('migrated','yes')");
    }

    [Fact]
    public void Synthetic_v0_file_is_migrated_to_v1_and_loads()
    {
        using var t = new TempDir();
        var src = Samples.FullDocument();
        var path = t.File("old.vcad");
        // Fichier v0 : pas de meta, pas de folio_id, user_version = 0.
        using (var c = SqliteFile.Connect(path, SqliteOpenMode.ReadWriteCreate))
        {
            SqliteFile.Exec(c, "CREATE TABLE entities(id TEXT PRIMARY KEY, kind TEXT NOT NULL, json TEXT NOT NULL)");
            foreach (var e in src.Entities)
            {
                var json = DomainJson.Serialize(e);
                SqliteFile.Exec(c, "INSERT INTO entities VALUES($i,$k,$j)", ("$i", e.Id.ToString()), ("$k", e.GetType().Name), ("$j", json));
            }
        }
        var before = File.ReadAllBytes(path);

        var loaded = ProjectStore.Open(path);

        loaded.Count.Should().Be(src.Count);
        foreach (var e in src.Entities) loaded.Get(e.Id).Should().Be(e);
        File.ReadAllBytes(path).Should().Equal(before, "l'ouverture ne modifie pas le fichier d'origine");

        // Après enregistrement, le fichier est en v1 avec folio_id renseigné.
        ProjectStore.Save(loaded, path);
        using var c2 = SqliteFile.Connect(path, SqliteOpenMode.ReadOnly);
        Convert.ToInt32(SqliteFile.Scalar(c2, "PRAGMA user_version")).Should().Be(ProjectStore.CurrentVersion);
        Convert.ToInt32(SqliteFile.Scalar(c2, "SELECT count(*) FROM entities WHERE folio_id IS NOT NULL")).Should().Be(5);
    }

    [Fact]
    public void Migrations_are_applied_in_order()
    {
        using var t = new TempDir();
        var path = t.File("a.vcad");
        ProjectStore.Save(Samples.FullDocument(), path);
        using (var c = SqliteFile.Connect(path, SqliteOpenMode.ReadWrite)) SqliteFile.Exec(c, "PRAGMA user_version = 2");   // fichier tel qu'écrit en v2 (schéma et contenu inchangés)

        var doc = ProjectStore.Open(path, new IMigration[] { new SyntheticV2ToV3() }, targetVersion: 3);
        doc.Count.Should().BeGreaterThan(0);
    }

    [Fact]
    public void Missing_migration_step_is_an_error()
    {
        using var t = new TempDir();
        var path = t.File("a.vcad");
        ProjectStore.Save(ProjectDocument.CreateNew("A"), path);
        var act = () => ProjectStore.Open(path, Array.Empty<IMigration>(), targetVersion: ProjectStore.CurrentVersion + 1);
        act.Should().Throw<ProjectCorruptedException>();
    }

    [Fact]
    public void Missing_file_throws_FileNotFound()
    {
        var act = () => ProjectStore.Open(Path.Combine(Path.GetTempPath(), "lammecad-nope-" + Guid.NewGuid().ToString("N") + ".vcad"));
        act.Should().Throw<FileNotFoundException>();
    }
}
