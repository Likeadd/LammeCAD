using FluentAssertions;
using LammeCAD.Application.Documents;
using LammeCAD.Infrastructure.Locking;
using LammeCAD.Infrastructure.Persistence;
using LammeCAD.Infrastructure.Recovery;
using LammeCAD.Infrastructure.Settings;
using Xunit;

namespace LammeCAD.Infrastructure.Tests;

public class SupportServicesTests
{
    [Fact]
    public void Settings_round_trip_and_recent_list_is_bounded_without_duplicates()
    {
        using var t = new TempDir();
        var s = AppSettings.Load(t.Path);
        s.RecentProjects.Should().BeEmpty();

        for (int i = 0; i < 15; i++) s.AddRecent(t.File($"p{i}.vcad"));
        s.AddRecent(t.File("P14.VCAD"));
        s.ShortcutOverrides["file.save"] = "Ctrl+Alt+S";
        s.Save(t.Path);

        var r = AppSettings.Load(t.Path);
        r.RecentProjects.Should().HaveCount(AppSettings.MaxRecent);
        r.RecentProjects[0].Should().EndWith("P14.VCAD");
        r.RecentProjects.Select(p => p.ToLowerInvariant()).Should().OnlyHaveUniqueItems();
        r.ShortcutOverrides["file.save"].Should().Be("Ctrl+Alt+S");
    }

    [Fact]
    public void Corrupted_settings_fall_back_to_defaults()
    {
        using var t = new TempDir();
        File.WriteAllText(t.File("settings.json"), "{ pas du json");
        AppSettings.Load(t.Path).RecentProjects.Should().BeEmpty();
    }

    [Fact]
    public void Autosave_untitled_document_is_recoverable_then_discarded()
    {
        using var t = new TempDir();
        var mgr = new AutosaveManager(t.File("auto"));
        var doc = Samples.FullDocument();

        var file = mgr.Write(doc, null);

        doc.IsDirty.Should().BeTrue("l'autosave ne marque pas le document comme enregistré");
        var found = mgr.FindRecoverable().Should().ContainSingle().Subject;
        found.SourcePath.Should().BeEmpty();
        ProjectStore.Open(file).Count.Should().Be(doc.Count);

        mgr.Discard(null);
        mgr.FindRecoverable().Should().BeEmpty();
    }

    [Fact]
    public void Autosave_is_offered_only_when_newer_than_saved_project()
    {
        using var t = new TempDir();
        var mgr = new AutosaveManager(t.File("auto"));
        var project = t.File("p.vcad");
        var doc = Samples.FullDocument();

        mgr.Write(doc, project);
        ProjectStore.Save(doc, project);   // enregistré après l'autosave : rien à récupérer
        mgr.FindRecoverable().Should().BeEmpty();

        mgr.Write(doc, project);           // autosave plus récent que le fichier
        File.SetLastWriteTimeUtc(project, DateTime.UtcNow.AddMinutes(-5));
        mgr.FindRecoverable().Should().ContainSingle().Which.SourcePath.Should().Be(Path.GetFullPath(project));

        File.Delete(project);              // projet disparu : récupération proposée
        mgr.FindRecoverable().Should().ContainSingle();
    }

    [Fact]
    public void Autosave_ignores_unreadable_copies()
    {
        using var t = new TempDir();
        var mgr = new AutosaveManager(t.File("auto"));
        Directory.CreateDirectory(t.File("auto"));
        File.WriteAllText(t.File("auto/x.autosave.vcad"), new string('x', 3000));
        mgr.FindRecoverable().Should().BeEmpty();
    }

    [Fact]
    public void Lock_is_exclusive_and_released_on_dispose()
    {
        using var t = new TempDir();
        var project = t.File("p.vcad");

        using (var first = ProjectFileLock.TryAcquire(project))
        {
            first.Should().NotBeNull();
            ProjectFileLock.TryAcquire(project).Should().BeNull();
            ProjectFileLock.ReadOwner(project).Should().Contain($"pid={Environment.ProcessId}");
        }

        File.Exists(ProjectFileLock.LockPathFor(project)).Should().BeFalse();
        using var again = ProjectFileLock.TryAcquire(project);
        again.Should().NotBeNull();
    }

    [Fact]
    public void Orphan_lock_file_does_not_block()
    {
        using var t = new TempDir();
        var project = t.File("p.vcad");
        File.WriteAllText(ProjectFileLock.LockPathFor(project), "ancien processus");
        using var l = ProjectFileLock.TryAcquire(project);
        l.Should().NotBeNull();
    }
}
