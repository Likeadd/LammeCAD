using FluentAssertions;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Revisions;
using LammeCAD.Domain.Entities;
using LammeCAD.Infrastructure.Persistence;
using LammeCAD.TestSupport;
using Xunit;

namespace LammeCAD.Infrastructure.Tests;

/// <summary>Spec 15 § 6 (D3, D2, D4) : sauvegardes de secours, rotation limitée au motif, écriture atomique. Horloge injectée : aucun temps réel.</summary>
public class BackupStoreTests
{
    private sealed class FakeClock
    {
        public DateTime Now { get; set; } = new(2026, 11, 21, 8, 0, 0, DateTimeKind.Utc);
        public DateTime Get() => Now;
        public void Tick() => Now = Now.AddSeconds(1);
    }

    private static ProjectDocument Doc()
    {
        var d = new ProjectDocument();
        d.Load(RevisionFixtures.R1());
        return d;
    }

    [Fact]
    public void FolderFor_is_next_to_the_project_and_named_after_it()
    {
        BackupStore.FolderFor(Path.Combine("c", "projets", "usine.vcad")).Should().Be(Path.Combine("c", "projets", "usine.backups"));
    }

    [Fact]
    public void Create_writes_a_readable_utc_stamped_backup_and_lists_it()
    {
        using var t = new TempDir();
        var clock = new FakeClock();
        var store = new BackupStore(clock.Get);
        var doc = Doc();
        var project = t.File("usine.vcad");
        var e = store.Create(doc, new RevisionLog(), project, 10);
        Path.GetFileName(e.Path).Should().Be("usine.20261121-080000Z.vcad");
        Path.GetDirectoryName(e.Path).Should().Be(BackupStore.FolderFor(project));
        e.CreatedUtc.Should().Be(clock.Now);
        e.Bytes.Should().BeGreaterThan(0);
        store.List(project).Should().ContainSingle().Which.Path.Should().Be(e.Path);
        store.Open(e).Document.Entities.OrderBy(x => x.Id.ToString()).Should().Equal(doc.Entities.OrderBy(x => x.Id.ToString()));
        File.Exists(project).Should().BeFalse("la sauvegarde n'écrit jamais le projet lui-même");
    }

    [Fact]
    public void D3_twelve_backups_with_keep_ten_leave_ten_newest_and_touch_nothing_else()
    {
        using var t = new TempDir();
        var clock = new FakeClock();
        var store = new BackupStore(clock.Get);
        var project = t.File("usine.vcad");
        var folder = BackupStore.FolderFor(project);
        Directory.CreateDirectory(folder);
        var others = new[] { "notes.txt", "autre.20200101-000000Z.vcad", "usine.manuel.vcad", "usine.20261121-0800Z.vcad", "usine.20261121-080000Z.vcad.bak" };
        foreach (var o in others) File.WriteAllText(Path.Combine(folder, o), "ne pas toucher");
        var doc = Doc();
        var made = new List<BackupEntry>();
        for (int i = 0; i < 12; i++) { made.Add(store.Create(doc, new RevisionLog(), project, 10)); clock.Tick(); }

        var left = store.List(project);
        left.Should().HaveCount(10);
        left.Select(x => x.Path).Should().BeEquivalentTo(made.Skip(2).Select(x => x.Path));
        left[0].CreatedUtc.Should().BeAfter(left[^1].CreatedUtc, "plus récent d'abord");
        File.Exists(made[0].Path).Should().BeFalse();
        File.Exists(made[1].Path).Should().BeFalse();
        foreach (var o in others) File.ReadAllText(Path.Combine(folder, o)).Should().Be("ne pas toucher");
    }

    [Fact]
    public void Same_second_collision_gets_a_numeric_suffix_and_rotation_keeps_the_latest()
    {
        using var t = new TempDir();
        var clock = new FakeClock();
        var store = new BackupStore(clock.Get);
        var project = t.File("p.vcad");
        var a = store.Create(Doc(), new RevisionLog(), project, 2);
        var b = store.Create(Doc(), new RevisionLog(), project, 2);
        var c = store.Create(Doc(), new RevisionLog(), project, 2);
        Path.GetFileName(a.Path).Should().Be("p.20261121-080000Z.vcad");
        Path.GetFileName(b.Path).Should().Be("p.20261121-080000Z-1.vcad");
        Path.GetFileName(c.Path).Should().Be("p.20261121-080000Z-2.vcad");
        store.List(project).Select(x => x.Path).Should().Equal(c.Path, b.Path);
        File.Exists(a.Path).Should().BeFalse();
    }

    [Fact]
    public void M3_clock_set_back_never_deletes_the_backup_just_written()
    {
        using var t = new TempDir();
        var clock = new FakeClock();
        var store = new BackupStore(clock.Get);
        var project = t.File("p.vcad");
        store.Create(Doc(), new RevisionLog(), project, 2);
        clock.Tick();
        store.Create(Doc(), new RevisionLog(), project, 2);
        clock.Now = clock.Now.AddHours(-1);
        var e = store.Create(Doc(), new RevisionLog(), project, 2);
        File.Exists(e.Path).Should().BeTrue();
        store.List(project).Select(x => x.Path).Should().Contain(e.Path);
        var e2 = store.Create(Doc(), new RevisionLog(), project, 2);
        File.Exists(e2.Path).Should().BeTrue();
        Directory.GetFiles(BackupStore.FolderFor(project)).Length.Should().BeLessThanOrEqualTo(3);
    }

    [Fact]
    public void M2_protected_file_survives_rotation_even_when_it_is_the_oldest()
    {
        using var t = new TempDir();
        var clock = new FakeClock();
        var store = new BackupStore(clock.Get);
        var project = t.File("p.vcad");
        var made = new List<BackupEntry>();
        for (int i = 0; i < 10; i++) { made.Add(store.Create(Doc(), new RevisionLog(), project, 10)); clock.Tick(); }
        var safety = store.Create(Doc(), new RevisionLog(), project, 10, protect: made[0].Path);
        File.Exists(made[0].Path).Should().BeTrue("le fichier restauré n'est jamais supprimé par la sauvegarde de sécurité");
        File.Exists(safety.Path).Should().BeTrue();
        var one = store.Create(Doc(), new RevisionLog(), project, 1, protect: made[0].Path);
        File.Exists(one.Path).Should().BeTrue();
        File.Exists(made[0].Path).Should().BeTrue();
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(-5, 1)]
    [InlineData(1, 1)]
    [InlineData(500, 100)]
    public void Keep_is_clamped_to_1_100(int keep, int expected)
    {
        BackupStore.ClampKeep(keep).Should().Be(expected);
    }

    [Fact]
    public void Keep_below_one_still_keeps_the_new_backup()
    {
        using var t = new TempDir();
        var clock = new FakeClock();
        var store = new BackupStore(clock.Get);
        var project = t.File("p.vcad");
        store.Create(Doc(), new RevisionLog(), project, 3); clock.Tick();
        var last = store.Create(Doc(), new RevisionLog(), project, 0);
        store.List(project).Should().ContainSingle().Which.Path.Should().Be(last.Path);
    }

    [Fact]
    public void D2_failed_write_creates_nothing_and_never_rotates_existing_backups()
    {
        using var t = new TempDir();
        var clock = new FakeClock();
        var store = new BackupStore(clock.Get);
        var project = t.File("p.vcad");
        var first = store.Create(Doc(), new RevisionLog(), project, 1);
        clock.Tick();
        FluentActions.Invoking(() => store.Create(Doc(), new RevisionLog(), project, 1, _ => throw new IOException("disque plein simulé"))).Should().Throw<IOException>();
        store.List(project).Should().ContainSingle().Which.Path.Should().Be(first.Path);
        Directory.GetFiles(BackupStore.FolderFor(project)).Should().Equal(first.Path);
    }

    [Fact]
    public void Truncated_backup_is_refused_on_open_and_orphan_temporaries_are_not_listed()
    {
        using var t = new TempDir();
        var clock = new FakeClock();
        var store = new BackupStore(clock.Get);
        var project = t.File("p.vcad");
        var e = store.Create(Doc(), new RevisionLog(), project, 10);
        File.WriteAllText(e.Path + ".0123456789abcdef.tmp", "temporaire orphelin");
        store.List(project).Should().ContainSingle();
        var bytes = File.ReadAllBytes(e.Path);
        File.WriteAllBytes(e.Path, bytes[..(bytes.Length / 3)]);
        FluentActions.Invoking(() => store.Open(e)).Should().Throw<ProjectCorruptedException>();
    }

    [Fact]
    public void List_of_a_project_without_backups_is_empty_and_unsaved_path_is_refused()
    {
        using var t = new TempDir();
        var store = new BackupStore();
        store.List(t.File("rien.vcad")).Should().BeEmpty();
        FluentActions.Invoking(() => store.Create(Doc(), new RevisionLog(), "", 10)).Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Backup_does_not_mark_the_document_saved()
    {
        using var t = new TempDir();
        var store = new BackupStore();
        var doc = Doc();
        using (var tx = doc.Begin("m")) { tx.Add(new TextItem { Id = EntityId.New(), FolioId = doc.Folios.First().Id, Text = "x" }); tx.Commit(); }
        store.Create(doc, new RevisionLog(), t.File("p.vcad"), 10);
        doc.IsDirty.Should().BeTrue();
    }
}
