using FluentAssertions;
using FsCheck;
using FsCheck.Xunit;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Revisions;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Revisions;
using LammeCAD.TestSupport;
using Xunit;

namespace LammeCAD.Application.Tests;

/// <summary>
/// Invariants 4 (restauration) et 6 (atomicité de <c>ReplaceContent</c>) de la spec P9 § 8, en propriétés FsCheck sur des séquences
/// aléatoires d'opérations entre la révision R et l'état courant S (revue P9, M4).
/// </summary>
public class ReplaceContentPropertyTests
{
    private sealed class FixedClock : IClock
    {
        private int _n;
        public DateTimeOffset UtcNow => new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero).AddMinutes(_n++);
    }

    public enum Op { AddWire, AddText, AddSymbol, AddComponent, MoveWire, WireToOtherFolio, Rename, RenameComponent, RemoveRandom, RemoveCascadeRandom, AddCableLikeGroup }

    public enum Bad { DuplicateId, DanglingFolio, TwoProjectInfo, NonFinite, NullEntity }

    private static void Apply(ProjectDocument doc, System.Random rnd, Op op)
    {
        var all = doc.Entities.Where(e => e is not ProjectInfo).OrderBy(e => e.Id.Value).ToList();
        var folios = doc.Folios.ToList();
        if (folios.Count == 0) return;
        Folio F() => folios[rnd.Next(folios.Count)];
        try
        {
            using var tx = doc.Begin(op.ToString());
            switch (op)
            {
                case Op.AddWire: tx.Add(new Wire { Id = EntityId.New(), FolioId = F().Id, Points = ValueList.Of(new Point2(rnd.Next(100), 0), new Point2(rnd.Next(100), 0)) }); break;
                case Op.AddText: tx.Add(new TextItem { Id = EntityId.New(), FolioId = F().Id, Position = new Point2(rnd.Next(50), 1), Text = "t" + rnd.Next(9) }); break;
                case Op.AddComponent: tx.Add(new Component { Id = EntityId.New(), Tag = "C" + rnd.Next(99), FunctionCode = "K" }); break;
                case Op.AddSymbol:
                    var comps = doc.All<Component>().ToList();
                    tx.Add(new SymbolInstance
                    {
                        Id = EntityId.New(), FolioId = F().Id, SymbolKey = VerificationFixtures.Dev, Position = new Point2(rnd.Next(100), rnd.Next(100)),
                        ComponentId = comps.Count > 0 && rnd.Next(2) == 0 ? comps[rnd.Next(comps.Count)].Id : null,
                    });
                    break;
                case Op.AddCableLikeGroup:   // composant + deux symboles sur deux folios (plusieurs entités liées dans une même transaction)
                    var c = new Component { Id = EntityId.New(), Tag = "G" + rnd.Next(99), FunctionCode = "Q" };
                    tx.Add(c);
                    tx.Add(new SymbolInstance { Id = EntityId.New(), FolioId = F().Id, SymbolKey = VerificationFixtures.Dev, ComponentId = c.Id });
                    tx.Add(new SymbolInstance { Id = EntityId.New(), FolioId = F().Id, SymbolKey = VerificationFixtures.Coil, ComponentId = c.Id });
                    break;
                case Op.MoveWire:
                    if (all.OfType<Wire>().ToList() is { Count: > 0 } ws)
                    {
                        var w = ws[rnd.Next(ws.Count)];
                        tx.Update(w with { Points = new ValueList<Point2>(w.Points.Select(p => new Point2(p.X + 1, p.Y + 2))) });
                    }
                    break;
                case Op.WireToOtherFolio:   // même Id, autre folio (Update le refuse : seul ReplaceContent le permet) : index par folio
                    if (all.OfType<Wire>().ToList() is { Count: > 0 } wf)
                    {
                        var moved = wf[rnd.Next(wf.Count)];
                        var next = doc.Entities.Select(e => e.Id == moved.Id ? moved with { FolioId = F().Id } : e).ToList();
                        tx.ReplaceContent(next);
                    }
                    break;
                case Op.Rename: tx.Update<Folio>(F().Id, x => x with { Title = "titre" + rnd.Next(5) }); break;
                case Op.RenameComponent:
                    if (doc.All<Component>().ToList() is { Count: > 0 } cs) { var k = cs[rnd.Next(cs.Count)]; tx.Update(k with { Tag = "R" + rnd.Next(9) }); }
                    break;
                case Op.RemoveRandom: if (all.Count > 0) tx.Remove(all[rnd.Next(all.Count)].Id); break;
                case Op.RemoveCascadeRandom: if (all.Count > 0) tx.RemoveCascade(all[rnd.Next(all.Count)].Id); break;
            }
            tx.Commit();
        }
        catch (InvalidOperationException) { /* opération refusée par le document (intégrité) : sans effet, la transaction est annulée */ }
    }

    private static ProjectDocument Fresh()
    {
        var doc = new ProjectDocument();
        doc.Load(RevisionFixtures.R1());
        return doc;
    }

    private static Dictionary<EntityId, Entity> Snap(ProjectDocument d) => d.Entities.ToDictionary(e => e.Id);

    private static bool Same(Dictionary<EntityId, Entity> a, Dictionary<EntityId, Entity> b) =>
        a.Count == b.Count && a.All(kv => b.TryGetValue(kv.Key, out var o) && Equals(o, kv.Value));

    /// <summary>Index par folio et par composant identiques à ceux d'un document chargé directement depuis l'ensemble attendu.</summary>
    private static bool IndexesMatch(ProjectDocument doc, IEnumerable<Entity> expected)
    {
        var reference = new ProjectDocument();
        reference.Load(expected);
        foreach (var f in reference.Folios)
            if (!doc.EntitiesOf(f.Id).Select(e => e.Id).OrderBy(i => i.Value).SequenceEqual(reference.EntitiesOf(f.Id).Select(e => e.Id).OrderBy(i => i.Value))) return false;
        foreach (var c in reference.All<Component>())
            if (!doc.SymbolsOf(c.Id).Select(e => e.Id).OrderBy(i => i.Value).SequenceEqual(reference.SymbolsOf(c.Id).Select(e => e.Id).OrderBy(i => i.Value))) return false;
        // aucun folio fantôme : les entités des folios supprimés ne subsistent pas dans les index
        return doc.Folios.Select(f => f.Id).OrderBy(i => i.Value).SequenceEqual(reference.Folios.Select(f => f.Id).OrderBy(i => i.Value));
    }

    private static List<(DiffKind, EntityId, string, string)> Shape(ProjectDiffReport r) =>
        r.Entries.Select(e => (e.Kind, e.Id, e.EntityType, string.Join(",", e.ChangedProperties))).ToList();

    // ---------- invariant 4 ----------

    [Property(MaxTest = 300)]
    public Property Restore_gives_R_in_one_undo_step_and_undo_redo_are_exact(Op[] beforeOps, Op[] afterOps, int seed)
    {
        var rnd = new System.Random(seed);
        var doc = Fresh();
        var log = new RevisionLog();
        var svc = new RevisionService(doc, log, new FixedClock(), () => "");
        foreach (var op in beforeOps) Apply(doc, rnd, op);
        var r = svc.Create("R", "");
        var rSet = Snap(doc);
        foreach (var op in afterOps) Apply(doc, rnd, op);
        var sSet = Snap(doc);
        var sEntities = doc.Entities.ToList();
        int undoBefore = doc.UndoHistory.Count;
        ChangeSet? committed = null;
        doc.Changed += (_, e) => { if (e.Kind == ChangeKind.Commit) committed = e.Effective; };

        var summary = svc.Restore(r.Info.Id);

        bool equalsR = Same(Snap(doc), rSet);
        bool oneStep = doc.UndoHistory.Count == undoBefore + (Same(sSet, rSet) ? 0 : 1);
        var compare = Shape(ProjectDiff.Compare(sEntities, rSet.Values));
        bool summaryA = Shape(summary).SequenceEqual(compare);
        bool summaryB = Shape(committed == null ? new ProjectDiffReport(ValueList<EntityDiff>.Empty) : ChangeSetDiff.Net(new[] { committed })).SequenceEqual(compare);
        bool summaryOk = summaryA && summaryB;
        bool indexR = IndexesMatch(doc, rSet.Values);
        bool undoOk = true, redoOk = true, indexS = true;
        if (!Same(sSet, rSet))
        {
            doc.Undo();
            undoOk = Same(Snap(doc), sSet);
            indexS = IndexesMatch(doc, sSet.Values);
            doc.Redo();
            redoOk = Same(Snap(doc), rSet) && IndexesMatch(doc, rSet.Values);
        }
        return (equalsR && oneStep && summaryOk && indexR && undoOk && redoOk && indexS).ToProperty()
            .Label($"R={equalsR} step={oneStep} summary={summaryA}/{summaryB} n={compare.Count} idxR={indexR} undo={undoOk} redo={redoOk} idxS={indexS}");
    }

    [Fact]
    public void Restore_handles_a_wire_that_changes_folio_under_the_same_id()
    {
        var doc = Fresh();
        var svc = new RevisionService(doc, new RevisionLog(), new FixedClock(), () => "");
        var r = svc.Create("R", "");
        var wire = doc.Get<Wire>(RevisionFixtures.Id(30))!;
        using (var tx = doc.Begin("autre folio"))
        {
            tx.ReplaceContent(doc.Entities.Select(e => e.Id == wire.Id ? wire with { FolioId = RevisionFixtures.Id(4) } : e).ToList());
            tx.Commit();
        }
        var s = Snap(doc);
        svc.Restore(r.Info.Id);
        doc.Get<Wire>(RevisionFixtures.Id(30))!.FolioId.Should().Be(RevisionFixtures.Id(2));
        doc.EntitiesOf(RevisionFixtures.Id(2)).Select(e => e.Id).Should().Contain(RevisionFixtures.Id(30));
        doc.EntitiesOf(RevisionFixtures.Id(4)).Select(e => e.Id).Should().NotContain(RevisionFixtures.Id(30));
        IndexesMatch(doc, RevisionFixtures.R1()).Should().BeTrue();
        doc.UndoHistory.Count.Should().Be(2);
        doc.Undo();
        Same(Snap(doc), s).Should().BeTrue();
        IndexesMatch(doc, s.Values).Should().BeTrue();
        doc.Redo();
        IndexesMatch(doc, RevisionFixtures.R1()).Should().BeTrue();
    }

    [Fact]
    public void ReplaceContent_after_an_Add_in_the_same_transaction_is_one_step_and_the_target_wins()
    {
        var doc = Fresh();
        var target = RevisionFixtures.Current();
        using (var tx = doc.Begin("ajout puis remplacement"))
        {
            tx.Add(new Component { Id = RevisionFixtures.Id(600), Tag = "TMP" });
            tx.ReplaceContent(target);
            tx.Commit();
        }
        doc.UndoHistory.Count.Should().Be(1);
        Same(Snap(doc), target.ToDictionary(e => e.Id)).Should().BeTrue();
        doc.Contains(RevisionFixtures.Id(600)).Should().BeFalse();
        doc.Undo();
        Same(Snap(doc), RevisionFixtures.R1().ToDictionary(e => e.Id)).Should().BeTrue();
        doc.Redo();
        IndexesMatch(doc, target).Should().BeTrue();
    }

    // ---------- invariant 6 ----------

    [Property(MaxTest = 200)]
    public Property An_invalid_target_throws_and_leaves_document_revision_stacks_and_changeset_unchanged(Bad bad, Op[] ops, int seed, bool undoOne, bool pending)
    {
        var rnd = new System.Random(seed);
        var doc = Fresh();
        foreach (var op in ops) Apply(doc, rnd, op);
        if (undoOne && doc.CanUndo) doc.Undo();   // pile de rétablissement non vide
        var valid = doc.Entities.ToList();
        var target = new List<Entity>(valid);
        switch (bad)
        {
            case Bad.DuplicateId: target.Add(valid.First()); break;
            case Bad.DanglingFolio: target.Add(new SymbolInstance { Id = EntityId.New(), FolioId = EntityId.New(), SymbolKey = "k" }); break;
            case Bad.TwoProjectInfo: target.Add(new ProjectInfo { Id = EntityId.New(), Name = "bis" }); break;
            case Bad.NonFinite:
                var i = target.FindIndex(e => e is Folio);
                if (i < 0) return true.ToProperty();
                target[i] = ((Folio)target[i]) with { Width = double.PositiveInfinity };
                break;
            default: target.Add(null!); break;
        }
        int rev = doc.Revision, undo = doc.UndoHistory.Count;
        bool canRedo = doc.CanRedo;
        var redoName = doc.RedoName;
        var before = Snap(doc);

        using var tx = doc.Begin("en cours");
        Component? added = null;
        if (pending) { added = new Component { Id = EntityId.New(), Tag = "PENDING" }; tx.Add(added); }
        var afterPending = Snap(doc);
        bool threw;
        try { tx.ReplaceContent(target); threw = false; }
        catch (InvalidDataException) { threw = true; }

        bool unchanged = Same(Snap(doc), afterPending) && doc.Revision == (pending ? doc.Revision : rev);
        bool stacks = doc.UndoHistory.Count == undo && doc.RedoName == redoName;
        bool stillUsable = true;
        if (pending)
        {
            tx.Commit();   // le ChangeSet en cours n'a pas été touché : seul l'ajout est validé
            stillUsable = doc.Contains(added!.Id) && doc.UndoHistory.Count == undo + 1 && Same(Snap(doc), afterPending);
            doc.Undo();
            stillUsable &= Same(Snap(doc), before);
        }
        else
        {
            tx.Rollback();
            stillUsable = Same(Snap(doc), before) && doc.Revision == rev && doc.CanRedo == canRedo;
        }
        return (threw && unchanged && stacks && stillUsable).ToProperty().Label($"{bad}: threw={threw} unchanged={unchanged} stacks={stacks} usable={stillUsable}");
    }
}
