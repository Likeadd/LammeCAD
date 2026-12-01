using FluentAssertions;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Revisions;
using LammeCAD.Domain.Entities;
using LammeCAD.Infrastructure.Persistence;
using LammeCAD.Infrastructure.Recovery;
using LammeCAD.TestSupport;
using Xunit;

namespace LammeCAD.Infrastructure.Tests;

/// <summary>Spec 15 § 6 (D1, D2) : <see cref="ProjectStore.SaveCopy"/> n'écrit que l'état courant, sans rien déclarer « enregistré ».</summary>
public class SaveCopyTests
{
    private sealed class Clock : IClock
    {
        private int _n;
        public DateTimeOffset UtcNow => new DateTimeOffset(2026, 3, 1, 0, 0, 0, TimeSpan.Zero).AddMinutes(_n++);
    }

    private static (ProjectDocument Doc, RevisionLog Log) WithRevision()
    {
        var doc = new ProjectDocument();
        doc.Load(RevisionFixtures.R1());
        var log = new RevisionLog();
        new RevisionService(doc, log, new Clock(), () => "").Create("R1", "note");
        using var tx = doc.Begin("modif");
        tx.Add(new TextItem { Id = EntityId.New(), FolioId = doc.Folios.First().Id, Text = "après la révision" });
        tx.Commit();
        return (doc, log);
    }

    [Fact]
    public void D1_copy_reads_back_equal_and_leaves_dirty_flags_journal_and_content_untouched()
    {
        using var t = new TempDir();
        var (doc, log) = WithRevision();
        doc.IsDirty.Should().BeTrue();
        log.IsDirty.Should().BeTrue();
        var contentBefore = log.Entries.Select(e => e.Content).ToList();
        var top = doc.UndoHistory.Count;

        var copy = t.File("copie.vcad");
        ProjectStore.SaveCopy(doc, log, copy);

        doc.IsDirty.Should().BeTrue("la copie ne marque rien « enregistré »");
        log.IsDirty.Should().BeTrue("le journal reste « à enregistrer »");
        log.Entries.Select(e => e.Content).Should().Equal(contentBefore, (a, b) => ReferenceEquals(a, b));
        doc.UndoHistory.Should().HaveCount(top);

        var back = ProjectStore.OpenProject(copy);
        back.Warnings.Should().BeEmpty();
        back.Document.Entities.OrderBy(e => e.Id.ToString()).Should().Equal(doc.Entities.OrderBy(e => e.Id.ToString()));
        back.Revisions.Entries.Select(e => e.Info.Id).Should().Equal(log.Entries.Select(e => e.Info.Id));
    }

    [Fact]
    public void Copy_replaces_an_existing_destination_atomically_and_leaves_no_temporary()
    {
        using var t = new TempDir();
        var (doc, log) = WithRevision();
        var dest = t.File("copie.vcad");
        File.WriteAllText(dest, "ancien contenu non projet");
        ProjectStore.SaveCopy(doc, log, dest);
        ProjectStore.OpenProject(dest).Document.Entities.Count().Should().Be(doc.Entities.Count());
        Directory.GetFiles(t.Path).Select(Path.GetFileName).Should().Equal("copie.vcad");
    }

    [Fact]
    public void Copy_is_refused_during_a_transaction_and_writes_nothing()
    {
        using var t = new TempDir();
        var (doc, log) = WithRevision();
        using var tx = doc.Begin("en cours");
        FluentActions.Invoking(() => ProjectStore.SaveCopy(doc, log, t.File("c.vcad"))).Should().Throw<InvalidOperationException>();
        Directory.GetFiles(t.Path).Should().BeEmpty();
    }

    [Fact]
    public void D2_failure_after_temp_written_leaves_existing_destination_intact_and_no_temporary()
    {
        using var t = new TempDir();
        var (doc, log) = WithRevision();
        var dest = t.File("copie.vcad");
        ProjectStore.SaveCopy(doc, log, dest);
        var before = File.ReadAllBytes(dest);

        using (var tx = doc.Begin("autre")) { tx.Add(new TextItem { Id = EntityId.New(), FolioId = doc.Folios.First().Id, Text = "x" }); tx.Commit(); }
        FluentActions.Invoking(() => ProjectStore.SaveCopy(doc, log, dest, _ => throw new IOException("disque plein simulé")))
            .Should().Throw<IOException>();

        File.ReadAllBytes(dest).Should().Equal(before);
        Directory.GetFiles(t.Path).Select(Path.GetFileName).Should().Equal("copie.vcad");
    }

    [Fact]
    public void D2_failure_on_a_new_destination_creates_nothing()
    {
        using var t = new TempDir();
        var (doc, log) = WithRevision();
        FluentActions.Invoking(() => ProjectStore.SaveCopy(doc, log, t.File("neuf.vcad"), _ => throw new IOException("disque plein simulé"))).Should().Throw<IOException>();
        Directory.GetFiles(t.Path).Should().BeEmpty();
    }

    [Fact]
    public void Corrupt_revision_without_content_refuses_the_copy_and_keeps_destination()
    {
        using var t = new TempDir();
        var (doc, log) = WithRevision();
        var dest = t.File("copie.vcad");
        ProjectStore.SaveCopy(doc, log, dest);
        var before = File.ReadAllBytes(dest);
        var info = log.Entries[0].Info with { Corrupted = true };
        log.Replace(info);
        log.Remove(info.Id);
        log.Add(new RevisionEntry(info, new CorruptedRevisionContent("test")));
        FluentActions.Invoking(() => ProjectStore.SaveCopy(doc, log, dest)).Should().Throw<InvalidDataException>();
        File.ReadAllBytes(dest).Should().Equal(before);
        Directory.GetFiles(t.Path).Should().HaveCount(1);
    }
}

/// <summary>Liste de récupération : nombre d'entités lu dans les métadonnées de la copie (aucun changement de format).</summary>
public class AutosaveEntityCountTests
{
    [Fact]
    public void Recoverable_entries_carry_the_entity_count_from_meta()
    {
        using var t = new TempDir();
        var doc = Samples.FullDocument();
        using (var mgr = new AutosaveManager(t.File("auto"))) mgr.Write(doc, null, null);   // instance terminée : copie récupérable
        var entry = new AutosaveManager(t.File("auto")).FindRecoverable().Single();
        entry.EntityCount.Should().Be(doc.Entities.Count());
    }

    [Fact]
    public void Discarding_one_entry_removes_only_that_copy_and_never_a_live_foreign_one()
    {
        using var t = new TempDir();
        var dir = t.File("auto");
        using (var a = new AutosaveManager(dir)) a.Write(Samples.FullDocument(), null, null);
        using (var b = new AutosaveManager(dir)) b.Write(Samples.FullDocument(), null, null);
        using var live = new AutosaveManager(dir);
        live.Write(Samples.FullDocument(), null, null);            // instance vivante : jamais proposée ni supprimée
        var finder = new AutosaveManager(dir);
        var list = finder.FindRecoverable();
        list.Should().HaveCount(2);
        finder.DiscardEntry(list[0]);
        finder.FindRecoverable().Should().ContainSingle().Which.AutosavePath.Should().Be(list[1].AutosavePath);
        finder.DiscardEntry(new RecoveryEntry(live.Write(Samples.FullDocument(), null, null), "", DateTime.UtcNow));
        Directory.GetFiles(dir, "*.autosave.vcad").Should().HaveCount(2, "la copie de l'instance vivante est conservée");
        var outside = t.File("hors.autosave.vcad");
        File.WriteAllText(outside, "x");
        finder.DiscardEntry(new RecoveryEntry(outside, "", DateTime.UtcNow));
        File.Exists(outside).Should().BeTrue("hors du dossier de récupération : jamais supprimé");
    }

    [Fact]
    public void Autosave_settings_default_to_60s_enabled_keep_10_and_are_clamped_on_load()
    {
        using var t = new TempDir();
        var s = new LammeCAD.Infrastructure.Settings.AppSettings();
        s.AutosaveEnabled.Should().BeTrue();
        s.AutosaveIntervalSeconds.Should().Be(60);
        s.BackupKeep.Should().Be(10);
        s.AutosaveIntervalSeconds = 10; s.BackupKeep = 500; s.AutosaveEnabled = false;
        s.Save(t.Path);
        var back = LammeCAD.Infrastructure.Settings.AppSettings.Load(t.Path);
        back.AutosaveIntervalSeconds.Should().Be(30);
        back.BackupKeep.Should().Be(100);
        back.AutosaveEnabled.Should().BeFalse();
        LammeCAD.Infrastructure.Settings.AppSettings.ClampAutosaveSeconds(99999).Should().Be(1800);
    }

    [Fact]
    public void Truncated_autosave_is_never_listed_and_orphan_temporaries_are_ignored()
    {
        using var t = new TempDir();
        var dir = t.File("auto");
        using (var mgr = new AutosaveManager(dir))
        {
            mgr.Write(Samples.FullDocument(), null, null);
        }
        var file = Directory.GetFiles(dir, "*.autosave.vcad").Single();
        File.WriteAllText(file + ".0123456789abcdef.tmp", "temporaire orphelin");
        new AutosaveManager(dir).FindRecoverable().Should().HaveCount(1);
        var bytes = File.ReadAllBytes(file);
        File.WriteAllBytes(file, bytes[..(bytes.Length / 2)]);
        new AutosaveManager(dir).FindRecoverable().Should().BeEmpty("une copie tronquée n'est jamais proposée");
    }
}
