using FluentAssertions;
using LammeCAD.Application.Editing;
using LammeCAD.Application.Tools;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Navigation;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Symbols;
using LammeCAD.TestSupport;
using Xunit;

namespace LammeCAD.Application.Tests;

/// <summary>Spec P12 § 4 (pivoter, miroir, inverser, fils élastiques) et § 5 (remplacer un symbole / un composant, rechercher et remplacer).</summary>
public class EditAndReplaceServiceTests
{
    private static ConnectionPoint Cp(string id, double x, double y) => new() { Id = id, Position = new Point2(x, y) };

    /// <summary>NO et NF de même brochage (1/2), NF à broche 2 décalée (« ncx »), contact à une broche (« one »).</summary>
    private static InMemorySymbolCatalog SameBrochage()
    {
        var cat = RealSymbols.Catalog();
        Rect2Prim(cat, "t.no", SymbolRole.ContactNo, Cp("1", 0, -10), Cp("2", 0, 10));
        Rect2Prim(cat, "t.nc", SymbolRole.ContactNc, Cp("1", 0, -10), Cp("2", 0, 10));
        Rect2Prim(cat, "t.ncx", SymbolRole.ContactNc, Cp("1", 0, -10), Cp("2", 5, 10));
        Rect2Prim(cat, "t.one", SymbolRole.ContactNo, Cp("1", 0, -10));
        return cat;
    }

    private static void Rect2Prim(InMemorySymbolCatalog cat, string key, SymbolRole role, params ConnectionPoint[] pins) => cat.Add(new SymbolDefinition
    {
        Key = key, Role = role, FunctionLetter = "K",
        Primitives = ValueList.Of(new SymbolPrimitive { Kind = PrimitiveKind.Rect, Points = ValueList.Of(new Point2(-5, -10), new Point2(5, 10)) }),
        ConnectionPoints = new ValueList<ConnectionPoint>(pins),
    });

    [Fact]
    public void Four_rotations_and_two_mirrors_are_identity_in_four_and_two_undo_steps()
    {
        var t = new ClipEnv();
        var edit = new EditService(t.Doc, t.Index);
        var before = t.Snapshot();
        for (int i = 0; i < 4; i++) edit.Rotate(t.Folio, new[] { t.Coil.Id, t.W.Id }, 1).Ok.Should().BeTrue();
        t.Snapshot().Should().Equal(before);
        t.Doc.UndoHistory.Should().HaveCount(5);
        t.Doc.UndoName.Should().Be("Pivoter");
        edit.Mirror(t.Folio, new[] { t.Coil.Id, t.Note.Id }).Ok.Should().BeTrue();
        t.Doc.Get<SymbolInstance>(t.Coil.Id)!.Mirror.Should().BeTrue();
        edit.Mirror(t.Folio, new[] { t.Coil.Id, t.Note.Id });
        t.Snapshot().Should().Equal(before);
        edit.Rotate(t.Folio, new[] { t.Coil.Id }, -1);
        t.Doc.Get<SymbolInstance>(t.Coil.Id)!.Rotation.Should().Be(Rotation90.R270);
    }

    [Fact]
    public void Rotating_a_symbol_tied_by_two_unselected_wires_keeps_the_potential_partition()
    {
        var t = new ClipEnv();
        var w2 = new Wire { Id = EntityId.New(), FolioId = t.Folio, Points = ValueList.Of(new Point2(50, 40), new Point2(50, 20), new Point2(80, 20)) };
        using (var tx = t.Doc.Begin("w2")) { tx.Add(w2); tx.Commit(); }
        var engine = new PotentialEngine(t.Catalog);
        var before = ClipEnv.Partition(engine.Compute(t.Doc.All<FolioEntity>()));
        var r = new EditService(t.Doc, t.Index).Rotate(t.Folio, new[] { t.Coil.Id }, 1);
        r.Ok.Should().BeTrue();
        r.Disconnected.Should().Be(0);
        t.Doc.All<Wire>().Should().OnlyContain(w => Wire.IsOrthogonal(w.Points));
        ClipEnv.Partition(engine.Compute(t.Doc.All<FolioEntity>())).Should().BeEquivalentTo(before);
        t.Doc.UndoHistory.Should().HaveCount(3);
    }

    [Fact]
    public void Generated_content_and_empty_selection_are_refused_without_change_set()
    {
        var t = new ClipEnv();
        var gen = new TextItem { Id = EntityId.New(), FolioId = t.Folio, Text = "g", Layer = "gen.x" };
        using (var tx = t.Doc.Begin("g")) { tx.Add(gen); tx.Commit(); }
        var edit = new EditService(t.Doc, t.Index);
        edit.Rotate(t.Folio, new[] { gen.Id, t.Note.Id }, 1).Ok.Should().BeFalse();
        edit.Mirror(t.Folio, Array.Empty<EntityId>()).Ok.Should().BeFalse();
        t.Doc.UndoHistory.Should().HaveCount(2);
        FluentActions.Invoking(() => edit.EditText(gen.Id, "x")).Should().Throw<InvalidOperationException>();
        edit.EditText(t.Note.Id, "nouveau").Should().BeTrue();
        t.Doc.UndoName.Should().Be("Modifier le texte");
    }

    [Fact]
    public void Invert_selection_twice_is_identity_and_skips_generated_content()
    {
        var t = new ClipEnv();
        var gen = new TextItem { Id = EntityId.New(), FolioId = t.Folio, Text = "g", Layer = "gen.x" };
        using (var tx = t.Doc.Begin("g")) { tx.Add(gen); tx.Commit(); }
        var edit = new EditService(t.Doc, t.Index);
        var start = new[] { t.Coil.Id, t.W.Id };
        var inv = edit.InvertSelection(t.Folio, start);
        inv.Should().BeEquivalentTo(new[] { t.C1.Id, t.C2.Id, t.Note.Id });
        edit.InvertSelection(t.Folio, inv).Should().BeEquivalentTo(start);
    }

    [Fact]
    public void Replacing_no_by_nc_of_same_pinout_keeps_wires_tag_component_and_undo_is_exact()
    {
        var t = new ClipEnv(SameBrochage());
        var s = new SymbolInstance { Id = EntityId.New(), FolioId = t.Folio, SymbolKey = "t.no", Position = new Point2(200, 100), ComponentId = t.K1.Id, Tag = "K1" };
        var w = new Wire { Id = EntityId.New(), FolioId = t.Folio, Points = ValueList.Of(new Point2(200, 110), new Point2(200, 140)) };
        using (var tx = t.Doc.Begin("s")) { tx.Add(s); tx.Add(w); tx.Commit(); }
        var before = t.Snapshot();
        var svc = new SymbolReplaceService(t.Doc, t.Index);
        var plan = svc.Plan(new[] { s.Id }, "t.nc", false);
        plan.Refused.Should().BeEmpty();
        svc.Apply(plan).Replaced.Should().Be(1);
        var after = t.Doc.Get<SymbolInstance>(s.Id)!;
        after.Should().Be(s with { SymbolKey = "t.nc" });
        t.Doc.Get<Wire>(w.Id).Should().Be(w);
        t.Doc.UndoName.Should().Be("Remplacer le symbole");
        t.Doc.Undo();
        t.Snapshot().Should().Equal(before);
    }

    [Fact]
    public void Moved_pin_drags_its_wire_and_missing_connected_pin_is_refused_or_detached_when_forced()
    {
        var t = new ClipEnv(SameBrochage());
        var s = new SymbolInstance { Id = EntityId.New(), FolioId = t.Folio, SymbolKey = "t.no", Position = new Point2(200, 100) };
        var w = new Wire { Id = EntityId.New(), FolioId = t.Folio, Points = ValueList.Of(new Point2(200, 110), new Point2(200, 140)) };
        var strip = new TerminalStrip { Id = EntityId.New(), Tag = "X1" };
        var term = new Terminal { Id = EntityId.New(), StripId = strip.Id, Number = "1", Levels = ValueList.Of(new TerminalLevel { Symbol = new SymbolLink(s.Id, "2") }) };
        using (var tx = t.Doc.Begin("s")) { tx.Add(s); tx.Add(w); tx.Add(strip); tx.Add(term); tx.Commit(); }
        var svc = new SymbolReplaceService(t.Doc, t.Index);

        int steps = t.Doc.UndoHistory.Count;
        var refused = svc.Plan(new[] { s.Id }, "t.one", false);
        refused.Refused.Single().MissingPins.Should().Equal("2");
        FluentActions.Invoking(() => svc.Apply(refused)).Should().Throw<InvalidOperationException>();
        t.Doc.UndoHistory.Should().HaveCount(steps);

        var moved = svc.Apply(svc.Plan(new[] { s.Id }, "t.ncx", false));
        moved.Disconnected.Should().Be(0);
        var pts = t.Doc.Get<Wire>(w.Id)!.Points;
        pts[0].Should().Be(new Point2(205, 110));
        Wire.IsOrthogonal(pts).Should().BeTrue();
        t.Doc.Undo();

        var forced = svc.Apply(svc.Plan(new[] { s.Id }, "t.one", true));
        forced.DetachedLinks.Should().Be(1);
        forced.Disconnected.Should().Be(1);
        t.Doc.Get<Terminal>(term.Id)!.Levels[0].Symbol.Should().BeNull();
        t.Doc.Undo();
        t.Doc.Get<Terminal>(term.Id)!.Levels[0].Symbol.Should().Be(new SymbolLink(s.Id, "2"));
    }

    [Fact]
    public void Component_replace_is_one_transaction_and_lists_refusals()
    {
        var t = new ClipEnv();
        var svc = new SymbolReplaceService(t.Doc, t.Index);
        var plan = svc.PlanComponent(t.Doc.All<SymbolInstance>().Select(x => x.Id), RealSymbols.ContactNo, RealSymbols.ContactNc, false);
        plan.Items.Should().HaveCount(2);
        plan.Accepted.Should().HaveCount(2, "les contacts ne sont pas raccordés");
        svc.Apply(plan).Replaced.Should().Be(2);
        t.Doc.UndoHistory.Should().HaveCount(2);
        t.Doc.All<SymbolInstance>().Count(x => x.SymbolKey == RealSymbols.ContactNc).Should().Be(2);

        var w = new Wire { Id = EntityId.New(), FolioId = t.Folio, Points = ValueList.Of(new Point2(100, 60), new Point2(100, 90)) };
        using (var tx = t.Doc.Begin("w")) { tx.Add(w); tx.Commit(); }
        var back = svc.PlanComponent(t.Doc.All<SymbolInstance>().Select(x => x.Id), RealSymbols.ContactNc, RealSymbols.ContactNo, false);
        back.Refused.Should().ContainSingle(i => i.Symbol == t.C1.Id);
        FluentActions.Invoking(() => svc.Apply(back)).Should().Throw<InvalidOperationException>();
        svc.Apply(back, acceptPartial: true).Replaced.Should().Be(1);
        t.Doc.Get<SymbolInstance>(t.C1.Id)!.SymbolKey.Should().Be(RealSymbols.ContactNc);
    }

    [Fact]
    public void Find_replace_three_texts_and_a_tag_is_one_undo_step_and_refuses_stale_plans()
    {
        var t = new ClipEnv();
        using (var tx = t.Doc.Begin("txt"))
        {
            tx.Add(new TextItem { Id = EntityId.New(), FolioId = t.Folio, Text = "note 2" });
            tx.Add(new TextItem { Id = EntityId.New(), FolioId = t.Folio, Text = "note 3" });
            tx.Commit();
        }
        var before = t.Snapshot();
        var svc = new FindReplaceService(t.Doc, t.Catalog);
        var plan = svc.Plan(new FindQuery("note|K1", UseRegex: true, Fields: FindFields.Texts | FindFields.Tags), "Z").Value!;
        plan.Accepted.Should().Be(4);
        svc.Apply(plan).Should().Be(4);
        t.Doc.UndoName.Should().Be("Rechercher et remplacer");
        t.Doc.All<SymbolInstance>().Should().OnlyContain(s => s.Tag == "Z");
        t.Doc.Get<Component>(t.K1.Id)!.Tag.Should().Be("Z");
        t.Doc.Undo();
        t.Snapshot().Should().Equal(before);

        var stale = svc.Plan(new FindQuery("note"), "x").Value!;
        using (var tx = t.Doc.Begin("edit")) { tx.Update(t.Note with { Text = "notes" }); tx.Commit(); }
        int steps = t.Doc.UndoHistory.Count;
        FluentActions.Invoking(() => svc.Apply(stale)).Should().Throw<InvalidOperationException>();
        t.Doc.UndoHistory.Should().HaveCount(steps);
    }

    [Fact]
    public void Find_replace_producing_a_duplicate_tag_refuses_that_row_and_applies_the_others()
    {
        var t = new ClipEnv();
        var k2 = new SymbolInstance { Id = EntityId.New(), FolioId = t.Folio, SymbolKey = RealSymbols.Coil, Position = new Point2(300, 50), Tag = "K2" };
        using (var tx = t.Doc.Begin("k2")) { tx.Add(k2); tx.Commit(); }
        var svc = new FindReplaceService(t.Doc, t.Catalog);
        var plan = svc.Plan(new FindQuery("K1|note", UseRegex: true, Fields: FindFields.Texts | FindFields.Tags), "K2").Value!;
        plan.Rows.Should().ContainSingle(r => r.Field == BulkEdit.Tag && r.Refusal != null);
        svc.Apply(plan).Should().Be(1);
        t.Doc.Get<Component>(t.K1.Id)!.Tag.Should().Be("K1");
        t.Doc.Get<TextItem>(t.Note.Id)!.Text.Should().Be("K2");
    }

    [Fact]
    public void Rubber_band_by_endpoint_counts_ends_that_cannot_stay_orthogonal()
    {
        var t = new TestEnv();
        var w = t.Wire(1, (0, 0), (10, 0));
        var r = WireRubberBand.Compute(t.Doc, t.Index, t.Folio, Array.Empty<EntityId>(), new[] { new Point2(0, 0), new Point2(10, 0) },
            p => p.Near(new Point2(0, 0)) ? new Point2(0, 5) : new Point2(20, 7));
        r.Moved.Should().BeEmpty();
        r.Disconnected.Should().Be(2);
        t.Doc.Get<Wire>(w.Id).Should().Be(w);
    }

    [Fact]
    public void Rubber_band_carries_a_t_branch_along_with_the_rerouted_wire()
    {
        var t = new TestEnv();
        var main = t.Wire(1, (0, 0), (0, 40));
        var branch = t.Wire(2, (0, 20), (30, 20));
        var r = WireRubberBand.Compute(t.Doc, t.Index, t.Folio, Array.Empty<EntityId>(), new[] { new Point2(0, 0), new Point2(0, 40) },
            p => new Point2(p.X + 10, p.Y));
        r.Disconnected.Should().Be(0);
        r.Moved.Single(w => w.Id == main.Id).Points.Should().Equal(new Point2(10, 0), new Point2(10, 40));
        r.Moved.Single(w => w.Id == branch.Id).Points.Should().Equal(new[] { new Point2(10, 20), new Point2(30, 20) }, "la dérivation rejoint le fil déplacé");
    }

    [Fact]
    public void Rubber_band_moves_both_ends_of_a_rung_between_two_rerouted_rails()
    {
        var t = new TestEnv();
        var l = t.Wire(1, (0, 0), (0, 40));
        var n = t.Wire(2, (50, 0), (50, 40));
        var rung = t.Wire(3, (0, 20), (50, 20));
        var r = WireRubberBand.Compute(t.Doc, t.Index, t.Folio, Array.Empty<EntityId>(),
            new[] { new Point2(0, 0), new Point2(0, 40), new Point2(50, 0), new Point2(50, 40) }, p => new Point2(p.X + 10, p.Y));
        r.Disconnected.Should().Be(0);
        r.Moved.Single(w => w.Id == rung.Id).Points.Should().Equal(new[] { new Point2(10, 20), new Point2(60, 20) }, "l'échelon suit les deux rails");
        r.Moved.Should().Contain(w => w.Id == l.Id).And.Contain(w => w.Id == n.Id);
    }
}
