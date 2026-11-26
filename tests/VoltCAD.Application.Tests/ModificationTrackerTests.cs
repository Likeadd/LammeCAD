using FluentAssertions;
using FsCheck;
using FsCheck.Xunit;
using VoltCAD.Application.Documents;
using VoltCAD.Application.Navigation;
using VoltCAD.Domain;
using VoltCAD.Domain.Entities;
using VoltCAD.Domain.Geometry;
using Xunit;

namespace VoltCAD.Application.Tests;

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
