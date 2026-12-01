using FluentAssertions;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Revisions;
using LammeCAD.Application.Verification;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Revisions;
using LammeCAD.Domain.Verification;
using LammeCAD.TestSupport;
using Xunit;

namespace LammeCAD.Application.Tests;

public class RevisionServiceTests
{
    private sealed class FixedClock : IClock
    {
        private int _n;
        public DateTimeOffset UtcNow => new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero).AddMinutes(_n++);
    }

    private static (ProjectDocument Doc, RevisionLog Log, RevisionService Svc) Make(List<Entity>? es = null)
    {
        var doc = new ProjectDocument();
        doc.Load(es ?? RevisionFixtures.R1());
        var log = new RevisionLog();
        return (doc, log, new RevisionService(doc, log, new FixedClock(), () => ""));
    }

    private static List<Entity> Sorted(ProjectDocument d) => d.Entities.OrderBy(e => e.Id.Value).ToList();

    // ---------- ReplaceContent ----------

    [Fact]
    public void ReplaceContent_applies_the_target_in_one_undo_step_and_undo_redo_are_exact()
    {
        var (doc, _, _) = Make();
        var before = Sorted(doc);
        var target = RevisionFixtures.Current();
        using (var tx = doc.Begin("remplacer")) { tx.ReplaceContent(target); tx.Commit(); }
        Sorted(doc).Should().Equal(target.OrderBy(e => e.Id.Value));
        doc.UndoHistory.Count.Should().Be(1);
        doc.Undo();
        Sorted(doc).Should().Equal(before);
        doc.Redo();
        Sorted(doc).Should().Equal(target.OrderBy(e => e.Id.Value));
        doc.EntitiesOf(RevisionFixtures.Id(3)).Should().HaveCount(1, "index par folio tenu à jour");
    }

    [Fact]
    public void ReplaceContent_with_the_same_content_pushes_nothing()
    {
        var (doc, _, _) = Make();
        int rev = doc.Revision;
        using (var tx = doc.Begin("identique")) { tx.ReplaceContent(RevisionFixtures.R1()); tx.Commit(); }
        doc.UndoHistory.Count.Should().Be(0);
        doc.Revision.Should().Be(rev);
    }

    [Fact]
    public void An_invalid_target_throws_and_leaves_everything_unchanged()
    {
        var (doc, _, _) = Make();
        using (var tx0 = doc.Begin("préparer")) { tx0.Add(new Component { Id = RevisionFixtures.Id(500), Tag = "Z" }); tx0.Commit(); }
        var snapshot = Sorted(doc);
        int rev = doc.Revision, undo = doc.UndoHistory.Count;
        var targets = new List<List<Entity>>
        {
            new() { new Component { Id = RevisionFixtures.Id(1) }, new Component { Id = RevisionFixtures.Id(1) } },                                  // Id en double
            new() { new SymbolInstance { Id = RevisionFixtures.Id(1), FolioId = RevisionFixtures.Id(77), SymbolKey = "k" } },                         // référence pendante
            new() { new ProjectInfo { Id = RevisionFixtures.Id(1) }, new ProjectInfo { Id = RevisionFixtures.Id(2) } },                               // deux ProjectInfo
            new() { new Folio { Id = RevisionFixtures.Id(1), Width = double.NaN } },                                                                  // valeur non finie
        };
        foreach (var t in targets)
        {
            using var tx = doc.Begin("invalide");
            tx.Add(new Component { Id = RevisionFixtures.Id(501) });
            tx.Invoking(x => x.ReplaceContent(t)).Should().Throw<InvalidDataException>();
            doc.Contains(RevisionFixtures.Id(501)).Should().BeTrue("la transaction en cours est intacte");
            tx.Rollback();
            Sorted(doc).Should().Equal(snapshot);
            doc.Revision.Should().Be(rev);
            doc.UndoHistory.Count.Should().Be(undo);
        }
    }

    [Fact]
    public void ReplaceContent_rollback_restores_the_previous_state()
    {
        var (doc, _, _) = Make();
        var before = Sorted(doc);
        using (var tx = doc.Begin("annulée")) { tx.ReplaceContent(RevisionFixtures.Current()); tx.Rollback(); }
        Sorted(doc).Should().Equal(before);
        doc.UndoHistory.Count.Should().Be(0);
    }

    [Fact]
    public void ReplaceContent_requires_the_innermost_open_transaction()
    {
        var (doc, _, _) = Make();
        using var outer = doc.Begin("a");
        using var inner = doc.Begin("b");
        outer.Invoking(o => o.ReplaceContent(RevisionFixtures.R1())).Should().Throw<InvalidOperationException>();
    }

    // ---------- G4 : restauration à travers les compositions ----------

    [Fact]
    public void G4_restore_crosses_compositions_in_one_transaction_with_exact_undo_redo()
    {
        var doc = ProjectDocument.CreateNew("G4");
        var strip = new TerminalStrip { Id = RevisionFixtures.Id(100), Tag = "X1" };
        using (var tx = doc.Begin("bornier"))
        {
            tx.Add(strip);
            for (int i = 0; i < 10; i++) tx.Add(new Terminal { Id = RevisionFixtures.Id(101 + i), StripId = strip.Id, Number = (i + 1).ToString() });
            tx.Commit();
        }
        var log = new RevisionLog();
        var svc = new RevisionService(doc, log, new FixedClock(), () => "");
        var r1 = svc.Create("R1", "");
        // état courant : bornier supprimé (cascade), câble avec 3 âmes et armoire avec 2 éléments ajoutés
        using (var tx = doc.Begin("dériver"))
        {
            tx.RemoveCascade(strip.Id);
            var cable = new Cable { Id = RevisionFixtures.Id(200), Tag = "W1", CoreCount = 3 };
            tx.Add(cable);
            for (int i = 0; i < 3; i++) tx.Add(new CableCore { Id = RevisionFixtures.Id(201 + i), CableId = cable.Id, Index = i + 1 });
            var enc = new Enclosure { Id = RevisionFixtures.Id(300), Width = 600, Height = 800, Depth = 250, PlateWidth = 550, PlateHeight = 750 };
            tx.Add(enc);
            for (int i = 0; i < 2; i++)
                tx.Add(new LayoutItem { Id = RevisionFixtures.Id(301 + i), EnclosureId = enc.Id, Kind = LayoutItemKind.Rail, Position = new(10 * i, 10), Size = new(100, 35, 7.5) });
            tx.Commit();
        }
        var s = Sorted(doc);
        int steps = doc.UndoHistory.Count;
        var net = svc.Restore(r1.Info.Id);
        doc.UndoHistory.Count.Should().Be(steps + 1);
        doc.UndoName.Should().Be("Restaurer la révision « R1 »");
        doc.All<Terminal>().Should().HaveCount(10);
        doc.All<Cable>().Should().BeEmpty();
        net.Count(DiffKind.Removed).Should().Be(1 + 3 + 1 + 2);
        net.Count(DiffKind.Added).Should().Be(11);
        doc.Undo();
        Sorted(doc).Should().Equal(s);
        doc.Redo();
        doc.All<Terminal>().Should().HaveCount(10);
    }

    // ---------- invariant 4 ----------

    [Fact]
    public void Restore_summary_equals_compare_and_net_changeset_and_undo_returns_to_S()
    {
        var (doc, log, svc) = Make();
        var r = svc.Create("R1", "");
        using (var tx = doc.Begin("modifs"))
        {
            tx.Remove(RevisionFixtures.Id(30));
            tx.Add(new Component { Id = RevisionFixtures.Id(600), Tag = "N" });
            tx.Update(doc.Get<Component>(RevisionFixtures.Id(10))! with { Tag = "K9" });
            tx.Commit();
        }
        var s = Sorted(doc);
        var expected = ProjectDiff.Compare(s, log.Find(r.Info.Id)!.Content.Load());
        var preview = svc.PreviewRestore(r.Info.Id);
        var net = svc.Restore(r.Info.Id);
        net.Entries.Select(e => (e.Kind, e.Id)).Should().Equal(expected.Entries.Select(e => (e.Kind, e.Id)));
        preview.Entries.Select(e => (e.Kind, e.Id)).Should().Equal(expected.Entries.Select(e => (e.Kind, e.Id)));
        Sorted(doc).Should().Equal(RevisionFixtures.R1().OrderBy(e => e.Id.Value));
        doc.Undo();
        Sorted(doc).Should().Equal(s);
        log.Entries.Should().HaveCount(1, "le journal n'est pas modifié par la restauration");
    }

    [Fact]
    public void Restoring_an_identical_state_creates_no_undo_step_and_returns_an_empty_summary()
    {
        var (doc, _, svc) = Make();
        var r = svc.Create("R1", "");
        svc.Restore(r.Info.Id).IsEmpty.Should().BeTrue();
        doc.UndoHistory.Count.Should().Be(0);
    }

    // ---------- création, noms, limites ----------

    [Fact]
    public void Create_rename_delete_do_not_touch_the_document_or_undo_and_mark_the_log_dirty()
    {
        var (doc, log, svc) = Make();
        int rev = doc.Revision;
        var r = svc.Create("  R1  ", "note");
        r.Info.Name.Should().Be("R1");
        r.Info.EntityCount.Should().Be(doc.Count);
        r.Info.ContentSha256.Should().Be(RevisionPayload.Hash(doc.Entities));
        r.Info.Author.Should().BeEmpty();
        log.IsDirty.Should().BeTrue();
        svc.Rename(r.Info.Id, "R1", "autre");   // son propre nom : accepté
        svc.Rename(r.Info.Id, "R2", "autre");
        log.Entries.Single().Info.Name.Should().Be("R2");
        log.MarkSaved();
        log.IsDirty.Should().BeFalse();
        svc.Delete(r.Info.Id);
        log.Entries.Should().BeEmpty();
        log.IsDirty.Should().BeTrue();
        doc.Revision.Should().Be(rev);
        doc.UndoHistory.Count.Should().Be(0);
        doc.IsDirty.Should().BeFalse();
    }

    [Fact]
    public void Names_are_validated_and_unique_ignoring_case()
    {
        var (_, _, svc) = Make();
        svc.Create("R1", "");
        svc.Invoking(s => s.Create("r1", "")).Should().Throw<InvalidOperationException>().WithMessage("*existe déjà*");
        svc.Invoking(s => s.Create("   ", "")).Should().Throw<ArgumentException>();
        svc.Invoking(s => s.Create(new string('x', 101), "")).Should().Throw<ArgumentException>();
        svc.Invoking(s => s.Create("a\u0007b", "")).Should().Throw<ArgumentException>();
        svc.Invoking(s => s.Create("ok", new string('n', 2001))).Should().Throw<ArgumentException>();
        svc.Create(new string('x', 100), new string('n', 2000));
    }

    [Fact]
    public void Create_and_restore_are_refused_during_an_open_transaction()
    {
        var (doc, _, svc) = Make();
        var r = svc.Create("R1", "");
        using var tx = doc.Begin("ouverte");
        svc.Invoking(s => s.Create("R2", "")).Should().Throw<InvalidOperationException>();
        svc.Invoking(s => s.Restore(r.Info.Id)).Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void The_limit_of_two_hundred_revisions_is_enforced_with_a_french_message()
    {
        var (_, _, svc) = Make();
        for (int i = 0; i < RevisionService.MaxRevisions; i++) svc.Create("R" + i, "");
        svc.Invoking(s => s.Create("de trop", "")).Should().Throw<InvalidOperationException>().WithMessage("*supprimez des révisions*");
    }

    [Fact]
    public void The_total_volume_limit_is_enforced()
    {
        var (doc, log, svc) = Make();
        var info = new RevisionInfo(Guid.NewGuid(), "énorme", "", DateTimeOffset.UnixEpoch, "", 0, "x", false, null, RevisionService.MaxTotalBytes);
        log.Add(new RevisionEntry(info, new MemoryRevisionContent(Array.Empty<Entity>())));
        svc.Invoking(s => s.Create("R1", "")).Should().Throw<InvalidOperationException>().WithMessage("*volume maximal*");
        doc.Count.Should().BeGreaterThan(0);
    }

    [Fact]
    public void Corrupted_revisions_cannot_be_compared_or_restored()
    {
        var (_, log, svc) = Make();
        var info = new RevisionInfo(Guid.NewGuid(), "KO", "", DateTimeOffset.UnixEpoch, "", 0, "x", true, "empreinte", 10);
        log.Add(new RevisionEntry(info, new CorruptedRevisionContent("empreinte")));
        svc.Invoking(s => s.Restore(info.Id)).Should().Throw<InvalidOperationException>().WithMessage("*corrompue*");
        svc.Invoking(s => s.Compare(info.Id, null)).Should().Throw<InvalidOperationException>().WithMessage("*corrompue*");
    }

    [Fact]
    public void Compare_revision_to_current_and_revision_to_revision_match_the_G3_diff()
    {
        var (doc, _, svc) = Make();
        var r1 = svc.Create("R1", "");
        using (var tx = doc.Begin("G3")) { tx.ReplaceContent(RevisionFixtures.Current()); tx.Commit(); }
        var r2 = svc.Create("R2", "");
        var viaCurrent = svc.Compare(r1.Info.Id, null);
        viaCurrent.Entries.Select(e => (e.Kind, e.EntityType)).Should().Equal((DiffKind.Added, "SymbolInstance"), (DiffKind.Removed, "Wire"), (DiffKind.Modified, "Component"));
        svc.Compare(r1.Info.Id, r2.Info.Id).Entries.Select(e => e.Id).Should().Equal(viaCurrent.Entries.Select(e => e.Id));
        svc.Compare(r2.Info.Id, null).IsEmpty.Should().BeTrue();
    }

    [Fact]
    public void Net_folds_first_before_and_last_after_per_entity()
    {
        var a = new Component { Id = RevisionFixtures.Id(1), Tag = "A" };
        var cs1 = new ChangeSet("1", new[] { new EntityChange(a.Id, a, a with { Tag = "B" }), new EntityChange(RevisionFixtures.Id(2), null, a with { Id = RevisionFixtures.Id(2) }) });
        var cs2 = new ChangeSet("2", new[] { new EntityChange(a.Id, a with { Tag = "B" }, a with { Tag = "C" }), new EntityChange(RevisionFixtures.Id(2), a with { Id = RevisionFixtures.Id(2) }, null) });
        var net = ChangeSetDiff.Net(new[] { cs1, cs2 });
        net.Entries.Should().ContainSingle().Which.Should().Match<EntityDiff>(e => e.Kind == DiffKind.Modified && ((Component)e.After!).Tag == "C");
    }

    // ---------- VerificationService ----------

    [Fact]
    public void Settings_change_is_one_undo_step_filter_is_applied_and_the_report_goes_stale()
    {
        var doc = new ProjectDocument();
        doc.Load(VerificationFixtures.G1());
        var svc = new VerificationService(doc, VerificationFixtures.Symbols, () => null, () => null);
        var report = svc.Run(VerificationService.IsDuplicateTagRule);
        report.Findings.Select(f => f.RuleId).Distinct().Should().BeEquivalentTo("tag.duplicate-tag", "tag.duplicate-across-kinds");
        svc.IsStale.Should().BeFalse();
        int steps = doc.UndoHistory.Count;
        svc.SetRule("tag.duplicate-tag", new RuleSetting(false, null));
        doc.UndoHistory.Count.Should().Be(steps + 1);
        doc.UndoName.Should().Be("Réglage de vérification");
        svc.IsStale.Should().BeTrue();
        svc.SettingOf("tag.duplicate-tag").Enabled.Should().BeFalse();
        svc.Run().Findings.Should().NotContain(f => f.RuleId == "tag.duplicate-tag");
        svc.SetRule("tag.duplicate-tag", new RuleSetting(false, null));
        doc.UndoHistory.Count.Should().Be(steps + 1, "réglage inchangé : aucune étape");
        doc.Undo();
        svc.SettingOf("tag.duplicate-tag").Enabled.Should().BeTrue();
        svc.Invoking(s => s.SetRule("inconnue.regle", new RuleSetting(true, null))).Should().Throw<ArgumentException>();
        svc.Invoking(s => s.SetRule("tag.duplicate-tag", new RuleSetting(true, Severity.Info))).Should().NotThrow();
    }

    [Fact]
    public void Create_refuses_a_revision_over_the_per_revision_size_limit_with_a_message_inviting_to_free_space()
    {
        var doc = new ProjectDocument();
        doc.Load(RevisionFixtures.R1());
        var log = new RevisionLog();
        var svc = new RevisionService(doc, log, new FixedClock(), () => "", maxRevisionBytes: 100);
        svc.Invoking(s => s.Create("trop gros", "")).Should().Throw<InvalidOperationException>().WithMessage("*trop volumineux*supprimez*");
        log.Entries.Should().BeEmpty();
        log.IsDirty.Should().BeFalse();
        new RevisionService(doc, log, new FixedClock(), () => "").Create("ok", "").Info.Name.Should().Be("ok");
    }
}
