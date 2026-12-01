using FluentAssertions;
using FsCheck;
using FsCheck.Xunit;
using LammeCAD.Application.Documents;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using Xunit;

namespace LammeCAD.Application.Tests;

public class DocumentTests
{
    private static (ProjectDocument doc, EntityId folio) New()
    {
        var doc = ProjectDocument.CreateNew("T");
        return (doc, doc.Folios.First().Id);
    }

    private static GraphicShape Line(EntityId folio, double x = 0, double y = 0) => new()
    {
        Id = EntityId.New(), FolioId = folio, Kind = ShapeKind.Line, Points = ValueList.Of(new Point2(x, y), new Point2(x + 10, y)),
    };

    private static Dictionary<EntityId, Entity> Snapshot(ProjectDocument d) => d.Entities.ToDictionary(e => e.Id);

    /// <summary>P11 L1 : la révision (clé du cache raster) croît à chaque ChangeSet appliqué, annulation et rétablissement compris ; jamais sinon.</summary>
    [Fact]
    public void Revision_is_monotonic_and_moves_on_commit_undo_redo_and_load_only()
    {
        var (doc, f) = New();
        var seen = new List<int> { doc.Revision };
        void Step(bool moves)
        {
            if (moves) doc.Revision.Should().BeGreaterThan(seen[^1]); else doc.Revision.Should().Be(seen[^1]);
            seen.Add(doc.Revision);
        }
        using (var tx = doc.Begin("Ligne")) { tx.Add(Line(f)); tx.Commit(); }
        Step(true);
        doc.Undo(); Step(true);
        doc.Redo(); Step(true);
        doc.Redo(); Step(false);                                   // rien à rétablir
        using (var tx = doc.Begin("vide")) tx.Commit();             // ChangeSet vide : non appliqué
        Step(false);
        using (var tx = doc.Begin("abandon")) tx.Add(Line(f));      // transaction abandonnée
        Step(false);
        doc.Undo(); doc.Undo(); Step(true);
        doc.Undo(); Step(false);                                   // pile vide
        doc.Load(doc.Entities.ToList()); Step(true);
    }

    [Fact]
    public void Commit_then_undo_then_redo_restores_exact_states()
    {
        var (doc, f) = New();
        var before = Snapshot(doc);
        var s = Line(f);
        using (var tx = doc.Begin("Ligne")) { tx.Add(s); tx.Commit(); }
        var after = Snapshot(doc);
        after.Should().HaveCount(before.Count + 1);
        doc.IsDirty.Should().BeTrue();

        doc.Undo();
        Snapshot(doc).Should().BeEquivalentTo(before);
        doc.IsDirty.Should().BeFalse("revenir à l'état chargé = propre");
        doc.Redo();
        Snapshot(doc).Should().BeEquivalentTo(after);
    }

    [Fact]
    public void Dispose_without_commit_rolls_back()
    {
        var (doc, f) = New();
        var before = Snapshot(doc);
        using (var tx = doc.Begin("x")) { tx.Add(Line(f)); }
        Snapshot(doc).Should().BeEquivalentTo(before);
        doc.CanUndo.Should().BeFalse();
    }

    [Fact]
    public void Nested_transactions_form_a_single_undo_step()
    {
        var (doc, f) = New();
        using (var outer = doc.Begin("Déplacer"))
        {
            using (var a = doc.Begin("a")) { a.Add(Line(f, 0, 0)); a.Commit(); }
            using (var b = doc.Begin("b")) { b.Add(Line(f, 0, 5)); b.Commit(); }
            outer.Commit();
        }
        doc.UndoHistory.Should().HaveCount(1);
        doc.UndoHistory[0].Changes.Should().HaveCount(2);
        doc.Undo();
        doc.EntitiesOf(f).Should().BeEmpty();
    }

    [Fact]
    public void Nested_rollback_only_reverts_the_inner_part()
    {
        var (doc, f) = New();
        using var outer = doc.Begin("o");
        var kept = Line(f, 0, 0);
        outer.Add(kept);
        using (var inner = doc.Begin("i")) { inner.Add(Line(f, 0, 9)); inner.Rollback(); }
        outer.Commit();
        doc.EntitiesOf(f).Select(e => e.Id).Should().Equal(kept.Id);
    }

    [Fact]
    public void Changes_to_the_same_entity_are_coalesced_and_noops_dropped()
    {
        var (doc, f) = New();
        var s = Line(f);
        using (var tx = doc.Begin("a")) { tx.Add(s); tx.Commit(); }
        using (var tx = doc.Begin("b"))
        {
            tx.Update(s with { ZOrder = 1 });
            tx.Update(s with { ZOrder = 2 });
            tx.Update(s);                      // retour à l'état initial → no-op
            tx.Commit();
        }
        doc.UndoHistory.Should().HaveCount(1, "une transaction sans effet n'est pas empilée");

        using (var tx = doc.Begin("c")) { var tmp = Line(f, 1, 1); tx.Add(tmp); tx.Remove(tmp.Id); tx.Commit(); }
        doc.UndoHistory.Should().HaveCount(1, "ajout puis suppression = rien");
    }

    [Fact]
    public void New_commit_clears_redo_stack()
    {
        var (doc, f) = New();
        using (var t = doc.Begin("a")) { t.Add(Line(f)); t.Commit(); }
        doc.Undo();
        doc.CanRedo.Should().BeTrue();
        using (var t = doc.Begin("b")) { t.Add(Line(f, 5, 5)); t.Commit(); }
        doc.CanRedo.Should().BeFalse();
    }

    [Fact]
    public void Integrity_rules_are_enforced()
    {
        var (doc, f) = New();
        using var tx = doc.Begin("x");
        var orphan = Line(EntityId.New());
        tx.Invoking(t => t.Add(orphan)).Should().Throw<InvalidOperationException>().WithMessage("*folio inconnu*");
        var diag = new Wire { Id = EntityId.New(), FolioId = f, Points = ValueList.Of(new Point2(0, 0), new Point2(5, 5)) };
        tx.Invoking(t => t.Add(diag)).Should().Throw<ArgumentException>();
        var badSym = new SymbolInstance { Id = EntityId.New(), FolioId = f, SymbolKey = "k", ComponentId = EntityId.New() };
        tx.Invoking(t => t.Add(badSym)).Should().Throw<InvalidOperationException>().WithMessage("*composant inconnu*");
        var badArc = new GraphicShape { Id = EntityId.New(), FolioId = f, Kind = ShapeKind.Arc, Points = ValueList.Of(new Point2(0, 0)), Radius = 5, SweepAngle = 0 };
        tx.Invoking(t => t.Add(badArc)).Should().Throw<ArgumentException>();
        tx.Invoking(t => t.Add(new ProjectInfo { Id = EntityId.New() })).Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void Folio_removal_requires_cascade_and_is_undoable()
    {
        var (doc, f) = New();
        var s1 = Line(f); var s2 = Line(f, 0, 3);
        using (var t = doc.Begin("fill")) { t.Add(s1); t.Add(s2); t.Commit(); }
        var before = Snapshot(doc);
        using (var t = doc.Begin("rm")) { t.Invoking(x => x.Remove(f)).Should().Throw<InvalidOperationException>(); }
        using (var t = doc.Begin("rm")) { t.RemoveCascade(f); t.Commit(); }
        doc.Folios.Should().BeEmpty();
        doc.Count.Should().Be(1);   // ProjectInfo seul
        doc.Undo();
        Snapshot(doc).Should().BeEquivalentTo(before);
        doc.EntitiesOf(f).Should().HaveCount(2);
    }

    [Fact]
    public void Component_cascade_detaches_symbols()
    {
        var (doc, f) = New();
        var comp = new Component { Id = EntityId.New(), Tag = "KM1" };
        var sym = new SymbolInstance { Id = EntityId.New(), FolioId = f, SymbolKey = "iec.contact.no", ComponentId = comp.Id };
        using (var t = doc.Begin("add")) { t.Add(comp); t.Add(sym); t.Commit(); }
        using (var t = doc.Begin("rm")) { t.Invoking(x => x.Remove(comp.Id)).Should().Throw<InvalidOperationException>(); }
        using (var t = doc.Begin("rm")) { t.RemoveCascade(comp.Id); t.Commit(); }
        doc.Get<SymbolInstance>(sym.Id)!.ComponentId.Should().BeNull();
        doc.Contains(comp.Id).Should().BeFalse();
        doc.Undo();
        doc.Get<SymbolInstance>(sym.Id)!.ComponentId.Should().Be(comp.Id);
    }

    [Fact]
    public void Changed_event_delivers_effective_changes_for_commit_undo_redo()
    {
        var (doc, f) = New();
        var log = new List<(ChangeKind k, int adds, int removes)>();
        doc.Changed += (_, e) => log.Add((e.Kind, e.Effective.Changes.Count(c => c.After != null && c.Before == null), e.Effective.Changes.Count(c => c.After == null)));
        using (var t = doc.Begin("a")) { t.Add(Line(f)); t.Commit(); }
        doc.Undo(); doc.Redo();
        log.Should().Equal((ChangeKind.Commit, 1, 0), (ChangeKind.Undo, 0, 1), (ChangeKind.Redo, 1, 0));
    }

    [Fact]
    public void IsDirty_follows_the_saved_point()
    {
        var (doc, f) = New();
        using (var t = doc.Begin("a")) { t.Add(Line(f)); t.Commit(); }
        doc.MarkSaved(); doc.IsDirty.Should().BeFalse();
        using (var t = doc.Begin("b")) { t.Add(Line(f, 0, 7)); t.Commit(); }
        doc.IsDirty.Should().BeTrue();
        doc.Undo(); doc.IsDirty.Should().BeFalse();
        doc.Undo(); doc.IsDirty.Should().BeTrue();
        doc.Redo(); doc.IsDirty.Should().BeFalse();
    }

    // ---- propriété : une séquence aléatoire d'opérations suivie de N undo restaure l'état initial, N redo restaure l'état final ----
    public enum Op { AddLine, MoveRandom, RemoveRandom, AddText, Rename }

    [Property(MaxTest = 300)]
    public Property Random_operations_are_fully_reversible(Op[] ops, int seed)
    {
        var (doc, f) = New();
        var rnd = new System.Random(seed);
        var initial = Snapshot(doc);
        int steps = 0;
        foreach (var op in ops)
        {
            var ids = doc.EntitiesOf(f).Select(e => e.Id).ToList();
            using var tx = doc.Begin(op.ToString());
            switch (op)
            {
                case Op.AddLine: tx.Add(Line(f, rnd.Next(100), rnd.Next(100))); break;
                case Op.AddText: tx.Add(new TextItem { Id = EntityId.New(), FolioId = f, Text = "t" + rnd.Next(), Position = new Point2(rnd.Next(50), rnd.Next(50)) }); break;
                case Op.MoveRandom when ids.Count > 0:
                    var id = ids[rnd.Next(ids.Count)];
                    if (doc.Get(id) is GraphicShape gs) tx.Update(gs with { Points = new ValueList<Point2>(gs.Points.Select(p => new Point2(p.X + 1, p.Y + 2))) });
                    else if (doc.Get(id) is TextItem ti) tx.Update(ti with { Position = new Point2(ti.Position.X + 3, ti.Position.Y) });
                    break;
                case Op.RemoveRandom when ids.Count > 0: tx.Remove(ids[rnd.Next(ids.Count)]); break;
                case Op.Rename: tx.Update<Folio>(f, x => x with { Title = "titre" + rnd.Next(5) }); break;
            }
            tx.Commit();
        }
        steps = doc.UndoHistory.Count;
        var final = Snapshot(doc);

        for (int i = 0; i < steps; i++) doc.Undo();
        bool undoOk = SameState(Snapshot(doc), initial);
        for (int i = 0; i < steps; i++) doc.Redo();
        bool redoOk = SameState(Snapshot(doc), final);
        return (undoOk && redoOk).ToProperty().Label($"steps={steps}");
    }

    private static bool SameState(Dictionary<EntityId, Entity> a, Dictionary<EntityId, Entity> b) =>
        a.Count == b.Count && a.All(kv => b.TryGetValue(kv.Key, out var o) && Equals(o, kv.Value));
}
