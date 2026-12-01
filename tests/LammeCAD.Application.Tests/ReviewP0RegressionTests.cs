using FluentAssertions;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Scene;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Symbols;
using Xunit;

namespace LammeCAD.Application.Tests;

/// <summary>Non-régression de la revue P0 (docs/reviews/review-p0-critical.md) — chaque test échouait avant correction.</summary>
public class ReviewP0RegressionTests
{
    private static (ProjectDocument d, EntityId f) New()
    {
        var d = ProjectDocument.CreateNew("p");
        return (d, d.Folios.First().Id);
    }

    private static TextItem Text(EntityId folio, string s = "a") => new() { Id = EntityId.New(), FolioId = folio, Text = s };

    private static List<Entity> Snapshot(ProjectDocument d) => d.Entities.OrderBy(e => e.Id.Value).ToList();

    // ---------- B1 : valeurs non finies ----------

    public static TheoryData<string> NonFiniteCases => new()
    {
        "text.position.nan", "text.height.inf", "text.angle.nan", "wire.point.inf", "shape.point.nan", "shape.radius.inf",
        "shape.start.nan", "shape.sweep.inf", "shape.stroke.nan", "symbol.position.inf", "folio.width.nan", "folio.height.inf", "folio.grid.nan",
    };

    private static Entity NonFinite(string c, EntityId f) => c switch
    {
        "text.position.nan" => Text(f) with { Position = new Point2(double.NaN, 0) },
        "text.height.inf" => Text(f) with { Height = double.PositiveInfinity },
        "text.angle.nan" => Text(f) with { Angle = double.NaN },
        "wire.point.inf" => new Wire { Id = EntityId.New(), FolioId = f, Points = ValueList.Of(new Point2(0, 0), new Point2(double.PositiveInfinity, 0)) },
        "shape.point.nan" => new GraphicShape { Id = EntityId.New(), FolioId = f, Kind = ShapeKind.Line, Points = ValueList.Of(new Point2(0, double.NaN), new Point2(1, 1)) },
        "shape.radius.inf" => new GraphicShape { Id = EntityId.New(), FolioId = f, Kind = ShapeKind.Circle, Points = ValueList.Of(new Point2(0, 0)), Radius = double.PositiveInfinity },
        "shape.start.nan" => new GraphicShape { Id = EntityId.New(), FolioId = f, Kind = ShapeKind.Arc, Points = ValueList.Of(new Point2(0, 0)), Radius = 1, StartAngle = double.NaN, SweepAngle = 90 },
        "shape.sweep.inf" => new GraphicShape { Id = EntityId.New(), FolioId = f, Kind = ShapeKind.Arc, Points = ValueList.Of(new Point2(0, 0)), Radius = 1, SweepAngle = double.NegativeInfinity },
        "shape.stroke.nan" => new GraphicShape { Id = EntityId.New(), FolioId = f, Kind = ShapeKind.Line, Points = ValueList.Of(new Point2(0, 0), new Point2(1, 1)), Stroke = new Stroke(double.NaN) },
        "symbol.position.inf" => new SymbolInstance { Id = EntityId.New(), FolioId = f, SymbolKey = "k", Position = new Point2(0, double.NegativeInfinity) },
        "folio.width.nan" => new Folio { Id = EntityId.New(), Width = double.NaN },
        "folio.height.inf" => new Folio { Id = EntityId.New(), Height = double.PositiveInfinity },
        "folio.grid.nan" => new Folio { Id = EntityId.New(), GridSpacing = double.NaN },
        _ => throw new ArgumentOutOfRangeException(nameof(c)),
    };

    [Theory]
    [MemberData(nameof(NonFiniteCases))]
    public void B1_non_finite_values_are_rejected_and_document_stays_serializable(string c)
    {
        var (d, f) = New();
        var before = Snapshot(d);
        using (var tx = d.Begin("x"))
        {
            FluentActions.Invoking(() => tx.Add(NonFinite(c, f))).Should().Throw<ArgumentException>();
        }
        Snapshot(d).Should().Equal(before);
        foreach (var e in d.Entities) DomainJson.Serialize(e);   // levait ArgumentException (NumberHandling.Strict)
    }

    [Fact]
    public void B1_update_to_infinity_is_rejected()
    {
        var (d, f) = New();
        var t = Text(f);
        using (var tx = d.Begin("a")) { tx.Add(t); tx.Commit(); }
        using var tx2 = d.Begin("b");
        FluentActions.Invoking(() => tx2.Update<TextItem>(t.Id, x => x with { Height = 1e308 * 10 })).Should().Throw<ArgumentException>();
        d.Get(t.Id).Should().Be(t);
    }

    // ---------- M1 : transactions imbriquées ----------

    [Fact]
    public void M1_parent_cannot_be_used_or_committed_while_a_child_is_open()
    {
        var (d, f) = New();
        var outer = d.Begin("outer");
        var inner = d.Begin("inner");
        FluentActions.Invoking(() => outer.Add(Text(f))).Should().Throw<InvalidOperationException>();
        FluentActions.Invoking(() => outer.Commit()).Should().Throw<InvalidOperationException>();
        var b = Text(f, "inner");
        inner.Add(b);
        inner.Commit();
        var a = Text(f, "outer");
        outer.Add(a);
        outer.Commit();
        d.UndoHistory.Should().ContainSingle().Which.Changes.Select(c => c.Id).Should().BeEquivalentTo(new[] { a.Id, b.Id });
        var after = Snapshot(d);
        d.Undo(); d.Redo();
        Snapshot(d).Should().Equal(after);
    }

    [Fact]
    public void M1_disposing_parent_rolls_back_open_child_which_becomes_unusable()
    {
        var (d, f) = New();
        var before = Snapshot(d);
        var outer = d.Begin("outer");
        var inner = d.Begin("inner");
        inner.Add(Text(f));
        outer.Dispose();
        Snapshot(d).Should().Equal(before);
        d.InTransaction.Should().BeFalse();
        d.UndoHistory.Should().BeEmpty();
        FluentActions.Invoking(() => inner.Add(Text(f, "ghost"))).Should().Throw<InvalidOperationException>();
        Snapshot(d).Should().Equal(before);
    }

    [Fact]
    public void M1_child_rollback_keeps_parent_changes()
    {
        var (d, f) = New();
        var outer = d.Begin("outer");
        var a = Text(f, "a");
        outer.Add(a);
        var inner = d.Begin("inner");
        var b = Text(f, "b");
        inner.Add(b);
        inner.Rollback();
        d.Contains(a.Id).Should().BeTrue();
        d.Contains(b.Id).Should().BeFalse();
        outer.Commit();
        d.UndoHistory.Should().ContainSingle().Which.Changes.Should().ContainSingle(c => c.Id == a.Id);
    }

    // ---------- M2 : UndoLimit ----------

    [Fact]
    public void M2_eviction_keeps_document_dirty()
    {
        var (d, f) = New();
        d.UndoLimit = 2;
        for (int i = 0; i < 3; i++) { using var tx = d.Begin("t" + i); tx.Add(Text(f, "t" + i)); tx.Commit(); }
        d.Undo(); d.Undo();
        d.CanUndo.Should().BeFalse();
        d.IsDirty.Should().BeTrue("la première modification est toujours appliquée");
        d.Redo(); d.Redo();
        d.MarkSaved();
        d.IsDirty.Should().BeFalse();
    }

    [Fact]
    public void M2_lowering_limit_evicts_all_extra_steps_on_next_commit()
    {
        var (d, f) = New();
        for (int i = 0; i < 5; i++) { using var tx = d.Begin("t"); tx.Add(Text(f)); tx.Commit(); }
        d.UndoLimit = 1;
        using (var tx = d.Begin("last")) { tx.Add(Text(f)); tx.Commit(); }
        d.UndoHistory.Should().ContainSingle();
    }

    // ---------- M3 : validation au chargement ----------

    [Fact]
    public void M3_load_rejects_duplicates_orphans_invalid_shapes_and_leaves_document_unchanged()
    {
        var (d, f) = New();
        var info = d.Info!;
        var folio = d.Get<Folio>(f)!;
        var before = Snapshot(d);
        var t = Text(f);
        var cases = new Entity[][]
        {
            new Entity[] { info, folio, t, t with { Text = "dup" } },
            new Entity[] { info, folio, Text(EntityId.New()) },
            new Entity[] { info, folio, new GraphicShape { Id = EntityId.New(), FolioId = f, Kind = ShapeKind.Line, Points = ValueList<Point2>.Empty } },
            new Entity[] { info, folio, info with { Id = EntityId.New() } },
            new Entity[] { info, folio, new SymbolInstance { Id = EntityId.New(), FolioId = f, SymbolKey = "k", ComponentId = EntityId.New() } },
            new Entity[] { info, folio, new SymbolInstance { Id = EntityId.New(), FolioId = f, SymbolKey = null! } },
            new Entity[] { info, folio, new Wire { Id = EntityId.New(), FolioId = f, Points = ValueList.Of(new Point2(0, 0), new Point2(5, 5)) } },
        };
        foreach (var c in cases)
        {
            FluentActions.Invoking(() => d.Load(c)).Should().Throw<InvalidDataException>();
            Snapshot(d).Should().Equal(before);
        }
    }

    // ---------- M5 : supprimer puis recréer ----------

    [Fact]
    public void M5_remove_then_add_on_other_folio_is_delete_plus_insert_and_scene_index_has_no_ghost()
    {
        var (d, f) = New();
        var f2 = new Folio { Id = EntityId.New(), Number = 2 };
        var t = Text(f);
        using (var tx = d.Begin("a")) { tx.Add(f2); tx.Add(t); tx.Commit(); }
        var index = new SceneIndex(d, new InMemorySymbolCatalog());
        var all = new Rect2(-1e6, -1e6, 2e6, 2e6);
        index.Query(f, all).Should().Contain(t.Id);

        using (var tx = d.Begin("move")) { tx.Remove(t.Id); tx.Add(t with { FolioId = f2.Id }); tx.Commit(); }

        var changes = d.UndoHistory[^1].Changes;
        changes.Should().HaveCount(2);
        changes[0].After.Should().BeNull();
        changes[1].Before.Should().BeNull();
        index.Query(f, all).Should().NotContain(t.Id);
        index.Query(f2.Id, all).Should().Contain(t.Id);

        d.Undo();
        d.Get(t.Id).Should().Be(t);
        index.Query(f, all).Should().Contain(t.Id);
        index.Query(f2.Id, all).Should().NotContain(t.Id);
    }

    [Fact]
    public void M5_remove_then_add_with_other_type_is_delete_plus_insert()
    {
        var (d, f) = New();
        var t = Text(f);
        using (var tx = d.Begin("a")) { tx.Add(t); tx.Commit(); }
        var w = new Wire { Id = t.Id, FolioId = f, Points = ValueList.Of(new Point2(0, 0), new Point2(10, 0)) };
        using (var tx = d.Begin("swap")) { tx.Remove(t.Id); tx.Add(w); tx.Commit(); }
        d.UndoHistory[^1].Changes.Should().NotContain(c => c.Before != null && c.After != null);
        d.Undo();
        d.Get(t.Id).Should().Be(t);
        d.Redo();
        d.Get(t.Id).Should().Be(w);
    }

    // ---------- M6 : enregistrement pendant une transaction ----------

    [Fact]
    public void M6_mark_saved_is_refused_during_a_transaction()
    {
        var (d, f) = New();
        using (var tx = d.Begin("drag"))
        {
            tx.Add(Text(f));
            d.InTransaction.Should().BeTrue();
            FluentActions.Invoking(d.MarkSaved).Should().Throw<InvalidOperationException>();
        }
        d.InTransaction.Should().BeFalse();
        d.IsDirty.Should().BeFalse();
    }

    // ---------- mineurs ----------

    [Fact]
    public void m1_changed_handler_cannot_open_a_transaction_and_redo_is_preserved()
    {
        var (d, f) = New();
        using (var tx = d.Begin("a")) { tx.Add(Text(f)); tx.Commit(); }
        d.Changed += (_, e) =>
        {
            if (e.Kind != ChangeKind.Undo) return;
            using var tx = d.Begin("auto");
            tx.Add(Text(f, "auto"));
            tx.Commit();
        };
        FluentActions.Invoking(d.Undo).Should().Throw<InvalidOperationException>();
        d.CanRedo.Should().BeTrue();
        d.InTransaction.Should().BeFalse();
    }

    [Fact]
    public void m2_a_throwing_subscriber_does_not_starve_the_next_ones()
    {
        var (d, f) = New();
        int seen = 0;
        d.Changed += (_, _) => throw new InvalidOperationException("abonné défaillant");
        d.Changed += (_, _) => seen++;
        using var tx = d.Begin("a");
        tx.Add(Text(f));
        FluentActions.Invoking(tx.Commit).Should().Throw<InvalidOperationException>().WithMessage("abonné défaillant");
        seen.Should().Be(1);
        d.CanUndo.Should().BeTrue();
    }

    [Fact]
    public void m3_undo_history_cannot_be_mutated_by_casting()
    {
        var (d, f) = New();
        using (var tx = d.Begin("a")) { tx.Add(Text(f)); tx.Commit(); }
        (d.UndoHistory as List<ChangeSet>).Should().BeNull();
        (d.UndoHistory as IList<ChangeSet>)!.IsReadOnly.Should().BeTrue();
    }

    [Fact]
    public void m4_component_index_follows_edits_undo_and_cascade()
    {
        var (d, f) = New();
        var comp = new Component { Id = EntityId.New(), Tag = "K1" };
        var s = new SymbolInstance { Id = EntityId.New(), FolioId = f, SymbolKey = "k", ComponentId = comp.Id };
        using (var tx = d.Begin("a")) { tx.Add(comp); tx.Add(s); tx.Commit(); }
        d.SymbolsOf(comp.Id).Should().ContainSingle();
        using (var tx = d.Begin("rm")) { FluentActions.Invoking(() => tx.Remove(comp.Id)).Should().Throw<InvalidOperationException>(); }
        using (var tx = d.Begin("cascade")) { tx.RemoveCascade(comp.Id); tx.Commit(); }
        d.SymbolsOf(comp.Id).Should().BeEmpty();
        d.Get<SymbolInstance>(s.Id)!.ComponentId.Should().BeNull();
        d.Undo();
        d.SymbolsOf(comp.Id).Should().ContainSingle().Which.Should().Be(s);
    }
}
