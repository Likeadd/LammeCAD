using FluentAssertions;
using FsCheck;
using FsCheck.Xunit;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Navigation;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using Xunit;

namespace LammeCAD.Application.Tests;

/// <summary>Spec 18 § 5 : indicateurs de modification (base = entités au dernier enregistrement).</summary>
public class ModificationTrackerTests
{
    private static GraphicShape Line(EntityId folio, double x = 0) => new()
    {
        Id = EntityId.New(), FolioId = folio, Kind = ShapeKind.Line, Points = ValueList.Of(new Point2(x, 0), new Point2(x + 10, 0)),
    };

    private sealed class Rig
    {
        public ProjectDocument Doc { get; } = ProjectDocument.CreateNew("T");
        public ModificationTracker Tracker { get; } = new();
        public EntityId Folio { get; }

        public Rig()
        {
            Folio = Doc.Folios.First().Id;
            Tracker.Reset(Doc.Entities);
            Doc.Changed += (_, e) => Tracker.Apply(e.Effective);
        }

        public void Do(Action<Transaction> a)
        {
            using var tx = Doc.Begin("t");
            a(tx);
            tx.Commit();
        }

        public GraphicShape AddLine(double x = 0)
        {
            var l = Line(Folio, x);
            Do(t => t.Add(l));
            return l;
        }

        public void Save()
        {
            Doc.MarkSaved();
            Tracker.Reset(Doc.Entities);
        }
    }

    [Fact]
    public void A_new_tracker_marks_nothing()
    {
        var r = new Rig();
        r.Tracker.HasModifications.Should().BeFalse();
        r.Tracker.IsModified(r.Folio).Should().BeFalse();
        r.Tracker.IsFolioContentModified(r.Folio).Should().BeFalse();
    }

    [Fact]
    public void A_change_marks_the_entity_and_exact_undo_clears_the_mark()
    {
        var r = new Rig();
        var f = r.Doc.Get<Folio>(r.Folio)!;
        r.Do(t => t.Update(f with { Name = "Autre" }));
        r.Tracker.IsModified(r.Folio).Should().BeTrue();
        r.Doc.Undo();
        r.Tracker.IsModified(r.Folio).Should().BeFalse();
        r.Tracker.HasModifications.Should().BeFalse();
        r.Doc.Redo();
        r.Tracker.IsModified(r.Folio).Should().BeTrue();
    }

    [Fact]
    public void Writing_the_saved_value_back_by_hand_clears_the_mark()
    {
        var r = new Rig();
        var f = r.Doc.Get<Folio>(r.Folio)!;
        r.Do(t => t.Update(f with { Name = "Autre" }));
        r.Do(t => t.Update(f with { Name = f.Name }));   // égalité de valeur, pas de référence
        r.Tracker.HasModifications.Should().BeFalse();
    }

    [Fact]
    public void Saving_clears_every_mark_and_moves_the_base()
    {
        var r = new Rig();
        r.AddLine();
        r.Save();
        r.Tracker.HasModifications.Should().BeFalse();
        r.Doc.Undo();   // en deçà de l'enregistrement : différent de la base
        r.Tracker.HasModifications.Should().BeTrue();
        r.Doc.Redo();
        r.Tracker.HasModifications.Should().BeFalse();
    }

    [Fact]
    public void A_deletion_marks_the_parent_folio_and_undo_clears_it()
    {
        var r = new Rig();
        var line = r.AddLine();
        r.Save();
        r.Do(t => t.Remove(line.Id));
        r.Tracker.IsModified(r.Folio).Should().BeTrue("la suppression marque le folio parent");
        r.Tracker.IsFolioContentModified(r.Folio).Should().BeTrue();
        r.Doc.Undo();
        r.Tracker.IsModified(r.Folio).Should().BeFalse();
        r.Tracker.IsFolioContentModified(r.Folio).Should().BeFalse();
    }

    [Fact]
    public void A_changed_drawing_entity_flags_the_folio_content_without_marking_the_folio_entity()
    {
        var r = new Rig();
        var line = r.AddLine();
        r.Tracker.IsModified(line.Id).Should().BeTrue();
        r.Tracker.IsModified(r.Folio).Should().BeFalse();
        r.Tracker.IsFolioContentModified(r.Folio).Should().BeTrue();
        r.Doc.Undo();
        r.Tracker.IsFolioContentModified(r.Folio).Should().BeFalse();
    }

    [Fact]
    public void Adding_then_deleting_leaves_no_mark()
    {
        var r = new Rig();
        var line = r.AddLine();
        r.Do(t => t.Remove(line.Id));
        r.Tracker.HasModifications.Should().BeFalse();
        r.Tracker.IsFolioContentModified(r.Folio).Should().BeFalse();
    }

    [Fact]
    public void Reset_forgets_everything()
    {
        var r = new Rig();
        var line = r.AddLine();
        r.Tracker.Reset(r.Doc.Entities);
        r.Tracker.IsModified(line.Id).Should().BeFalse();
        r.Tracker.Marked.Should().BeEmpty();
    }

    /// <summary>Après toute suite faire / annuler / rétablir (enregistrements compris), l'ensemble marqué égale la différence complète avec la base.</summary>
    [Property(MaxTest = 200)]
    public void Marked_set_equals_the_full_difference(byte[] ops)
    {
        var r = new Rig();
        var saved = r.Doc.Entities.ToDictionary(e => e.Id);
        var rnd = new System.Random(ops.Aggregate(17, (h, b) => h * 31 + b));
        foreach (var op in ops.Take(60))
        {
            var lines = r.Doc.All<GraphicShape>().OrderBy(l => l.Id.Value).ToList();
            var folios = r.Doc.Folios.ToList();
            switch (op % 8)
            {
                case 0: r.Do(t => t.Add(Line(folios[rnd.Next(folios.Count)].Id, rnd.Next(3)))); break;
                case 1 when lines.Count > 0:
                    var l = lines[rnd.Next(lines.Count)];
                    r.Do(t => t.Update(l with { ZOrder = rnd.Next(2) }));
                    break;
                case 2 when lines.Count > 0: r.Do(t => t.Remove(lines[rnd.Next(lines.Count)].Id)); break;
                case 3:
                    var f = folios[rnd.Next(folios.Count)];
                    r.Do(t => t.Update(f with { Name = rnd.Next(2) == 0 ? "A" : "B" }));
                    break;
                case 4: r.Do(t => t.Add(new Folio { Id = EntityId.New(), Name = "n", Number = folios.Count + 1 })); break;
                case 5: if (r.Doc.CanUndo) r.Doc.Undo(); break;
                case 6: if (r.Doc.CanRedo) r.Doc.Redo(); break;
                default:
                    if (rnd.Next(3) == 0) { r.Save(); saved = r.Doc.Entities.ToDictionary(e => e.Id); }
                    else if (folios.Count > 1) r.Do(t => t.RemoveCascade(folios[^1].Id));
                    break;
            }
            var current = r.Doc.Entities.ToDictionary(e => e.Id);
            var expected = saved.Keys.Union(current.Keys)
                .Where(id => !Equals(saved.GetValueOrDefault(id), current.GetValueOrDefault(id))).ToHashSet();
            expected.UnionWith(saved.Values.OfType<FolioEntity>().Where(e => !current.ContainsKey(e.Id)).Select(e => e.FolioId).ToList());
            r.Tracker.Marked.Should().BeEquivalentTo(expected);
            r.Tracker.HasModifications.Should().Be(expected.Count > 0);
        }
    }
}

/// <summary>Revue L7-c à f, m2 : une entité recréée sur un autre folio marque aussi le folio de départ.</summary>
public class ModificationTrackerMoveTests
{
    [Fact]
    public void Moving_an_entity_to_another_folio_marks_both_folios()
    {
        var doc = ProjectDocument.CreateNew("T");
        var first = doc.Folios.First().Id;
        var second = EntityId.New();
        var line = new GraphicShape { Id = EntityId.New(), FolioId = first, Kind = ShapeKind.Line, Points = ValueList.Of(new Point2(0, 0), new Point2(10, 0)) };
        using (var tx = doc.Begin("base")) { tx.Add(new Folio { Id = second, Name = "F2", Number = 2 }); tx.Add(line); tx.Commit(); }
        var tracker = new ModificationTracker();
        tracker.Reset(doc.Entities);
        doc.Changed += (_, e) => tracker.Apply(e.Effective);

        using (var tx = doc.Begin("déplacement")) { tx.Remove(line.Id); tx.Add(line with { FolioId = second }); tx.Commit(); }
        tracker.IsFolioContentModified(second).Should().BeTrue("arrivée");
        tracker.IsFolioContentModified(first).Should().BeTrue("départ");

        doc.Undo();
        tracker.IsFolioContentModified(first).Should().BeFalse("annulation exacte");
        tracker.IsFolioContentModified(second).Should().BeFalse();
    }
}

/// <summary>Lectures par type mémorisées : toujours identiques à <see cref="ProjectDocument.All{T}"/>.</summary>
public class IndexedReadTests
{
    [Fact]
    public void Indexed_follows_every_write_rollback_undo_and_load()
    {
        var doc = ProjectDocument.CreateNew("T");
        void Same()
        {
            doc.Indexed<Folio>().Should().Equal(doc.All<Folio>());
            doc.Indexed<FolioEntity>().Should().Equal(doc.All<FolioEntity>());
        }
        Same();
        var deferred = doc.Indexed<Folio>();
        var second = new Folio { Id = EntityId.New(), Name = "F2", Number = 2 };
        using (var tx = doc.Begin("ajout"))
        {
            tx.Add(second);
            deferred.Should().HaveCount(2, "évaluation différée, visible dans la transaction");
            Same();
        }
        Same();
        doc.Indexed<Folio>().Should().HaveCount(1, "annulation de la transaction");
        using (var tx = doc.Begin("ajout")) { tx.Add(second); tx.Commit(); }
        Same();
        using (var tx = doc.Begin("renommage")) { tx.Update(second with { Name = "autre" }); tx.Commit(); }
        doc.Indexed<Folio>().Should().Contain(f => f.Name == "autre");
        doc.Undo();
        Same();
        doc.Undo();
        doc.Indexed<Folio>().Should().HaveCount(1);
        foreach (var f in doc.Indexed<Folio>())
        {
            using var tx = doc.Begin("pendant l'énumération");
            tx.Add(new GraphicShape { Id = EntityId.New(), FolioId = f.Id, Kind = ShapeKind.Line, Points = ValueList.Of(new Point2(0, 0), new Point2(1, 0)) });
            tx.Commit();
        }
        Same();
        doc.Load(new Entity[] { new ProjectInfo { Id = EntityId.New(), Name = "N" } });
        doc.Indexed<Folio>().Should().BeEmpty();
        Same();
    }
}

/// <summary>Chaque chemin d'écriture invalide les lectures mémorisées (revue L7-h) : le cache est chaud avant chaque écriture.</summary>
public class IndexedInvalidationTests
{
    private readonly ProjectDocument _doc = ProjectDocument.CreateNew("T");

    private void Same(string step)
    {
        _doc.Indexed<Entity>().Should().Equal(_doc.All<Entity>(), step);
        _doc.Indexed<Folio>().Should().Equal(_doc.All<Folio>(), step);
        _doc.Indexed<FolioEntity>().Should().Equal(_doc.All<FolioEntity>(), step);
        _doc.Indexed<GraphicShape>().Should().Equal(_doc.All<GraphicShape>(), step);
        _doc.Indexed<Cable>().Should().Equal(_doc.All<Cable>(), step);
    }

    private void Commit(Action<Transaction> a)
    {
        using var tx = _doc.Begin("t");
        a(tx);
        tx.Commit();
    }

    private GraphicShape Line() => new()
    {
        Id = EntityId.New(), FolioId = _doc.Folios.First().Id, Kind = ShapeKind.Line, Points = ValueList.Of(new Point2(0, 0), new Point2(1, 0)),
    };

    private static Cable NewCable(string tag) => new() { Id = EntityId.New(), Tag = tag, CoreCount = 2 };

    [Fact]
    public void Add_update_remove_with_undo_and_redo()
    {
        var cable = NewCable("W1");
        Same("initial");
        Commit(t => t.Add(cable));
        Same("ajout");
        Commit(t => t.Update(cable with { Tag = "W2" }));
        Same("mise à jour");
        Commit(t => t.Remove(cable.Id));
        Same("suppression");
        for (int i = 0; i < 3; i++) { _doc.Undo(); Same("annulation " + i); }
        _doc.Indexed<Cable>().Should().BeEmpty();
        for (int i = 0; i < 3; i++) { _doc.Redo(); Same("rétablissement " + i); }
    }

    [Fact]
    public void Nested_rollback_and_cascade_rollback()
    {
        var cable = NewCable("W1");
        Commit(t => { t.Add(cable); t.Add(Line()); });
        using (var outer = _doc.Begin("externe"))
        {
            outer.Update(cable with { Tag = "externe" });
            Same("externe");
            using (var inner = _doc.Begin("interne"))
            {
                inner.Update(cable with { Tag = "interne" });
                inner.Add(Line());
                Same("interne");
            }
            Same("interne annulée");
            _doc.Indexed<Cable>().Single().Tag.Should().Be("externe");
            outer.RemoveCascade(_doc.Folios.First().Id);
            Same("cascade");
        }
        Same("tout annulé");
        _doc.Indexed<Cable>().Single().Tag.Should().Be("W1");
        _doc.Indexed<GraphicShape>().Should().ContainSingle();

        // la parente annule une enfant encore ouverte
        var parent = _doc.Begin("parente");
        var child = _doc.Begin("enfant");
        child.Remove(cable.Id);
        Same("enfant ouverte");
        parent.Rollback();
        Same("parente annulée");
        _doc.Indexed<Cable>().Should().ContainSingle();
    }

    [Fact]
    public void Replace_content_including_a_type_change_under_the_same_id_then_rollback_undo_redo()
    {
        var cable = NewCable("W1");
        Commit(t => t.Add(cable));
        var shape = Line() with { Id = cable.Id };
        var target = _doc.Entities.Where(e => e.Id != cable.Id).Append(shape).ToList();
        Same("initial");
        using (var tx = _doc.Begin("remplacement"))
        {
            tx.ReplaceContent(target);
            Same("remplacé");
        }
        Same("remplacement annulé");
        Commit(t => t.ReplaceContent(target));
        Same("remplacement validé");
        _doc.Indexed<Cable>().Should().BeEmpty();
        _doc.Undo();
        Same("annulation");
        _doc.Indexed<Cable>().Should().ContainSingle();
        _doc.Redo();
        Same("rétablissement");
        _doc.Indexed<GraphicShape>().Should().ContainSingle();
    }

    [Fact]
    public void A_refused_load_keeps_and_an_accepted_load_replaces_the_reads()
    {
        Commit(t => t.Add(NewCable("W1")));
        Same("initial");
        var twice = NewCable("X");
        FluentActions.Invoking(() => _doc.Load(new Entity[] { twice, twice })).Should().Throw<InvalidDataException>();
        Same("chargement refusé");
        _doc.Indexed<Cable>().Single().Tag.Should().Be("W1");
        _doc.Load(new Entity[] { NewCable("W9") });
        Same("chargement accepté");
        _doc.Indexed<Cable>().Single().Tag.Should().Be("W9");
        _doc.Indexed<Folio>().Should().BeEmpty();
    }
}
