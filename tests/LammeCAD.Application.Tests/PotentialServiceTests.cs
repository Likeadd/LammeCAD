using FluentAssertions;
using LammeCAD.Application.Potentials;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Symbols;
using Xunit;

namespace LammeCAD.Application.Tests;

public class PotentialServiceTests
{
    private static bool Unconnected(PotentialResult r, EntityId sym, string pin) =>
        r.Issues.Any(i => i.Kind == IssueKind.UnconnectedPin && i.Subject == new NodeRef(sym, pin));

    [Fact]
    public void Initial_compute_then_incremental_update_raises_Updated_and_tracks_undo_redo()
    {
        var t = new TestEnv();
        var s = t.Sym(100, 100);
        using var svc = new PotentialService(t.Doc, t.Catalog);
        Unconnected(svc.Result, s.Id, "B").Should().BeTrue();
        int n = 0; svc.Updated += (_, _) => n++;

        var w = t.Wire(1, (105, 110), (105, 140));
        n.Should().Be(1);
        Unconnected(svc.Result, s.Id, "B").Should().BeFalse();
        svc.Result.OfPin(s.Id, "B").Should().NotBeNull();
        svc.Result.OfWire(w.Id)!.Members.Should().Contain(new NodeRef(s.Id, "B"));

        t.Doc.Undo();
        Unconnected(svc.Result, s.Id, "B").Should().BeTrue();
        t.Doc.Redo();
        Unconnected(svc.Result, s.Id, "B").Should().BeFalse();
        n.Should().Be(3);
    }

    [Fact]
    public void T_junction_is_reported()
    {
        var t = new TestEnv();
        using var svc = new PotentialService(t.Doc, t.Catalog);
        t.Wire(1, (50, 50), (150, 50));
        t.Wire(2, (100, 50), (100, 100));
        svc.Result.JunctionsOf(t.Folio).Should().Equal(new Point2(100, 50));
    }

    [Fact]
    public void Folio_rename_alone_does_not_recompute_but_folio_delete_removes_its_issues()
    {
        var t = new TestEnv();
        var s = t.Sym(100, 100);
        using var svc = new PotentialService(t.Doc, t.Catalog);
        int n = 0; svc.Updated += (_, _) => n++;
        using (var tx = t.Doc.Begin("rename")) { tx.Update(t.Doc.Get<Folio>(t.Folio)! with { Name = "X" }); tx.Commit(); }
        n.Should().Be(0);
        Unconnected(svc.Result, s.Id, "A").Should().BeTrue();
        using (var tx = t.Doc.Begin("add folio")) { tx.Add(new Folio { Id = EntityId.New(), Name = "F2", Number = 2 }); tx.Commit(); }
        using (var tx = t.Doc.Begin("delete")) { tx.RemoveCascade(t.Folio); tx.Commit(); }
        svc.Result.Issues.Should().BeEmpty();
        svc.Result.Potentials.Should().BeEmpty();
    }

    [Fact]
    public void Load_recomputes_everything()
    {
        var t = new TestEnv();
        t.Sym(100, 100);
        using var svc = new PotentialService(t.Doc, t.Catalog);
        var folio = new Folio { Id = EntityId.New(), Name = "L", Number = 1 };
        var sym = new SymbolInstance { Id = EntityId.New(), FolioId = folio.Id, SymbolKey = TestEnv.SymKey, Position = new Point2(10, 10) };
        t.Doc.Load(new Entity[] { new ProjectInfo { Id = EntityId.New() }, folio, sym });
        svc.Result.Issues.Where(i => i.Kind == IssueKind.UnconnectedPin).Select(i => i.Subject.Entity).Distinct().Should().Equal(sym.Id);
    }

    [Fact]
    public void Catalog_change_needs_Recompute_and_Dispose_detaches()
    {
        var t = new TestEnv();
        var empty = new InMemorySymbolCatalog();
        t.Add(new SymbolInstance { Id = EntityId.New(), FolioId = t.Folio, SymbolKey = "late", Position = new Point2(50, 50) });
        var svc = new PotentialService(t.Doc, empty);
        svc.Result.Issues.Should().Contain(i => i.Kind == IssueKind.UnknownSymbol);
        empty.Add(new SymbolDefinition { Key = "late", ConnectionPoints = ValueList.Of(new ConnectionPoint { Id = "1", Position = new Point2(0, 0) }) });
        svc.Recompute();
        svc.Result.Issues.Should().NotContain(i => i.Kind == IssueKind.UnknownSymbol);
        svc.Dispose();
        var before = svc.Result;
        t.Wire(1, (50, 50), (50, 80));
        svc.Result.Should().BeSameAs(before);
    }

    [Fact]
    public void Incremental_result_equals_a_fresh_full_compute_after_random_edits()
    {
        var t = new TestEnv();
        using var svc = new PotentialService(t.Doc, t.Catalog);
        var rnd = new Random(7);
        var ids = new List<EntityId>();
        for (int i = 0; i < 40; i++)
        {
            double x = rnd.Next(0, 10) * 10, y = rnd.Next(0, 10) * 10;
            switch (rnd.Next(3))
            {
                case 0: ids.Add(t.Sym(x, y).Id); break;
                case 1: ids.Add(t.Wire(i, (x, y), (x + 20, y), (x + 20, y + 20)).Id); break;
                default:
                    if (ids.Count > 0)
                    {
                        var id = ids[rnd.Next(ids.Count)]; ids.Remove(id);
                        using var tx = t.Doc.Begin("del"); tx.Remove(id); tx.Commit();
                    }
                    break;
            }
        }
        t.Doc.Undo(); t.Doc.Undo();
        var fresh = new PotentialEngine(t.Catalog).Compute(t.Doc.All<FolioEntity>());
        svc.Result.Issues.Should().Equal(fresh.Issues);
        svc.Result.Potentials.Select(p => p.Members.ToList()).Should().BeEquivalentTo(fresh.Potentials.Select(p => p.Members.ToList()));
        svc.Result.Junctions.Keys.Should().BeEquivalentTo(fresh.Junctions.Keys);
    }
}
