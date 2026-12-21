using FluentAssertions;
using LammeCAD.Application.Documents;
using LammeCAD.Domain.Entities;
using LammeCAD.Infrastructure.Persistence;
using LammeCAD.Infrastructure.Recovery;
using Xunit;

namespace LammeCAD.Infrastructure.Tests;

/// <summary>Copie de récupération écrite hors du fil de l'interface : même contenu, instantané figé, jamais recréée après suppression.</summary>
public class AutosaveBackgroundTests
{
    private static ProjectDocument Doc(int texts)
    {
        var d = ProjectDocument.CreateNew("p");
        using var tx = d.Begin("x");
        for (int i = 0; i < texts; i++) tx.Add(new TextItem { Id = EntityId.New(), FolioId = d.Folios.First().Id, Text = "t" + i });
        tx.Commit();
        return d;
    }

    [Fact]
    public async Task Background_copy_has_the_content_at_call_time_even_if_the_document_changes_meanwhile()
    {
        using var t = new TempDir();
        using var mgr = new AutosaveManager(t.File("auto"));
        var d = Doc(50);
        var expected = d.Entities.Count();
        var write = mgr.WriteInBackground(d, null, null);
        write.Should().NotBeNull();
        using (var tx = d.Begin("après")) { tx.Add(new TextItem { Id = EntityId.New(), FolioId = d.Folios.First().Id, Text = "plus tard" }); tx.Commit(); }
        var file = await write!;
        ProjectStore.Open(file).Entities.Count().Should().Be(expected, "instantané pris à l'appel");
        mgr.FindRecoverable().Should().ContainSingle(e => e.AutosavePath == file);
    }

    [Fact]
    public async Task A_copy_discarded_while_being_written_is_never_recreated()
    {
        using var t = new TempDir();
        using var mgr = new AutosaveManager(t.File("auto"));
        var d = Doc(3000);
        for (int i = 0; i < 5; i++)
        {
            var write = mgr.WriteInBackground(d, null, null);
            write.Should().NotBeNull();
            mgr.Discard(null);   // attend une écriture en cours, puis supprime ; une écriture pas encore commencée est abandonnée
            var file = await write!;
            File.Exists(file).Should().BeFalse($"essai {i} : copie supprimée, pas de récupération proposée à tort");
            mgr.FindRecoverable().Should().BeEmpty();
        }
    }

    [Fact]
    public async Task Revue_m1_a_project_saved_after_the_snapshot_is_not_older_than_the_copy()
    {
        using var t = new TempDir();
        using var mgr = new AutosaveManager(t.File("auto"));
        var d = Doc(3000);
        var path = t.File("p.vcad");
        ProjectStore.Save(d, path);
        var file = await mgr.WriteInBackground(d, null, path)!;
        var meta = ProjectStore.ReadMeta(file);
        var taken = DateTime.Parse(meta["snapshot_utc"], null, System.Globalization.DateTimeStyles.RoundtripKind).ToUniversalTime();
        var ended = DateTime.Parse(meta["saved_utc"], null, System.Globalization.DateTimeStyles.RoundtripKind).ToUniversalTime();
        ended.Should().BeOnOrAfter(taken);
        // enregistré par l'utilisateur pendant l'écriture de la copie : le fichier contient déjà tout ce que la copie contient
        File.SetLastWriteTimeUtc(path, taken.AddTicks((ended - taken).Ticks / 2 + 1));
        mgr.FindRecoverable().Should().BeEmpty("la copie date de son instantané, antérieur à l'enregistrement");
        File.SetLastWriteTimeUtc(path, taken.AddSeconds(-5));
        mgr.FindRecoverable().Should().ContainSingle().Which.SavedUtc.Should().Be(taken);
    }

    [Fact]
    public async Task A_second_request_during_a_write_is_skipped_and_the_next_one_works()
    {
        using var t = new TempDir();
        using var mgr = new AutosaveManager(t.File("auto"));
        var d = Doc(3000);
        var first = mgr.WriteInBackground(d, null, null);
        var second = mgr.WriteInBackground(d, null, null);
        first.Should().NotBeNull();
        var file = await first!;
        if (second != null) (await second).Should().Be(file);   // la première a pu finir entre les deux appels
        (await mgr.WriteInBackground(d, null, null)!).Should().Be(file);
        File.Exists(file).Should().BeTrue();
    }
}
