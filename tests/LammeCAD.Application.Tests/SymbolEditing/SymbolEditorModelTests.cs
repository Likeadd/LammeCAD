using FluentAssertions;
using LammeCAD.Application.Commands;
using LammeCAD.Application.SymbolEditing;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Symbols;
using Xunit;

namespace LammeCAD.Application.Tests.SymbolEditing;

/// <summary>Spec 21 § 1-4 : modèle d'édition (historique dédié), règles, occurrences, fabrique, catalogue composé, raccourcis.</summary>
public class SymbolEditorModelTests
{
    private static SymbolPrimitive Line(double x1, double y1, double x2, double y2) =>
        new() { Kind = PrimitiveKind.Line, Points = ValueList.Of(new Point2(x1, y1), new Point2(x2, y2)) };

    private static SymbolDefinition Coil() => new()
    {
        Key = "user.coil", Name = "Bobine", Category = "Bobines", Role = SymbolRole.Coil, FunctionLetter = "K",
        Primitives = ValueList.Of(new SymbolPrimitive { Kind = PrimitiveKind.Rect, Points = ValueList.Of(new Point2(-5, -5), new Point2(5, 5)) },
            Line(0, -10, 0, -5), Line(0, 5, 0, 10)),
        ConnectionPoints = ValueList.Of(new ConnectionPoint { Id = "A1", Label = "A1", Position = new Point2(0, -10) },
            new ConnectionPoint { Id = "A2", Label = "A2", Position = new Point2(0, 10) }),
    };

    // ---------- modèle ----------

    [Fact]
    public void Adding_moving_and_deleting_primitives_and_pins_is_undone_and_redone_exactly()
    {
        var m = new SymbolEditorModel(new SymbolDefinition { Key = "user.x", Name = "X", Category = "C" });
        var start = m.Symbol;
        m.AddPrimitive(Line(0, 0, 10, 0));
        m.Selection.Should().Equal(SymbolItemRef.Primitive(0));
        m.AddPin(new ConnectionPoint { Id = "", Position = new Point2(1.2, 6.4) });
        m.Symbol.ConnectionPoints[0].Should().Be(new ConnectionPoint { Id = "1", Label = "1", Position = new Point2(0, 5) }, "broche accrochée à 5 mm, prochain numéro libre");
        m.Select(new[] { SymbolItemRef.Primitive(0) });
        m.MoveSelection(new Vector2(1.5, 0.5));
        m.Symbol.Primitives[0].Points.Should().Equal(new Point2(1.5, 0.5), new Point2(11.5, 0.5));
        var moved = m.Symbol;
        m.DeleteSelection();
        m.Symbol.Primitives.Should().BeEmpty();
        m.IsDirty.Should().BeTrue();

        m.Undo(); m.Symbol.Should().Be(moved);
        m.Undo(); m.Symbol.Primitives[0].Points.Should().Equal(new Point2(0, 0), new Point2(10, 0));
        m.Undo(); m.Symbol.ConnectionPoints.Should().BeEmpty();
        m.Undo(); m.Symbol.Should().Be(start);
        m.CanUndo.Should().BeFalse();
        m.IsDirty.Should().BeFalse();
        for (int i = 0; i < 4; i++) m.Redo();
        m.Symbol.Primitives.Should().BeEmpty();
        m.Symbol.ConnectionPoints.Should().HaveCount(1);
        m.CanRedo.Should().BeFalse();
    }

    [Fact]
    public void A_selection_holding_a_pin_moves_by_whole_5_mm_steps()
    {
        var m = new SymbolEditorModel(Coil());
        m.SelectAll();
        m.EffectiveStep(1).Should().Be(5);
        m.MoveSelection(new Vector2(3, 7));
        m.Symbol.ConnectionPoints.Select(c => c.Position).Should().Equal(new Point2(5, -5), new Point2(5, 15));
        m.Symbol.Primitives[1].Points.Should().Equal(new[] { new Point2(5, -5), new Point2(5, 0) }, "le dessin suit le même décalage accroché");
        m.ClearSelection();
        m.Select(new[] { SymbolItemRef.Primitive(0) });
        m.EffectiveStep(0.5).Should().Be(0.5);
    }

    [Fact]
    public void Rotation_and_mirror_keep_pins_on_the_grid_and_transform_arcs()
    {
        var def = Coil() with { Primitives = Coil().Primitives.Add(new SymbolPrimitive { Kind = PrimitiveKind.Arc, Points = ValueList.Of(new Point2(0, 0)), Radius = 3, Start = 0, Sweep = 90 }) };
        var m = new SymbolEditorModel(def);
        m.SelectAll();
        m.RotateSelection();
        m.Symbol.ConnectionPoints.Select(c => c.Position).Should().Equal(new Point2(10, 0), new Point2(-10, 0));
        m.Symbol.Primitives[3].Start.Should().Be(90);
        m.MirrorSelection();
        m.Symbol.ConnectionPoints.Select(c => c.Position).Should().Equal(new Point2(-10, 0), new Point2(10, 0));
        m.Symbol.Primitives[3].Start.Should().Be(90);
        m.Symbol.Primitives[3].Sweep.Should().Be(-90);
        m.Undo(); m.Undo();
        m.Symbol.Should().Be(def);
    }

    [Fact]
    public void Copy_paste_offsets_by_5_mm_and_renames_existing_pin_ids()
    {
        var m = new SymbolEditorModel(Coil());
        m.Select(new[] { SymbolItemRef.Pin(0), SymbolItemRef.Primitive(1) });
        m.Copy();
        m.Paste();
        m.Symbol.ConnectionPoints.Should().HaveCount(3);
        m.Symbol.ConnectionPoints[2].Should().Be(new ConnectionPoint { Id = "1", Label = "1", Position = new Point2(5, -5) });
        m.Symbol.Primitives[3].Points.Should().Equal(new Point2(5, -5), new Point2(5, 0));
        m.Selection.Should().BeEquivalentTo(new[] { SymbolItemRef.Primitive(3), SymbolItemRef.Pin(2) });
        m.Undo();
        m.Symbol.Should().Be(Coil());
        m.Select(new[] { SymbolItemRef.Pin(1) });
        m.Cut();
        m.Symbol.ConnectionPoints.Should().ContainSingle(c => c.Id == "A1");
    }

    [Fact]
    public void Insertion_point_translates_the_drawing_so_the_snapped_point_becomes_the_origin()
    {
        var m = new SymbolEditorModel(Coil());
        m.SetInsertionPoint(new Point2(0.4, -9.2));
        m.Symbol.ConnectionPoints.Select(c => c.Position).Should().Equal(new Point2(0, 0), new Point2(0, 20));
        m.Symbol.Primitives[0].Points[0].Should().Be(new Point2(-5, 5));
        m.Undo();
        m.Symbol.Should().Be(Coil());
    }

    [Fact]
    public void Deleting_a_pin_drops_it_from_internal_links_and_hit_test_prefers_pins()
    {
        var def = Coil() with { InternalLinks = ValueList.Of(new InternalLink { Pins = ValueList.Of("A1", "A2") }) };
        var m = new SymbolEditorModel(def);
        m.HitTest(new Point2(0.3, -9.8), 1).Should().Be(SymbolItemRef.Pin(0));
        m.HitTest(new Point2(5.2, 0), 1).Should().Be(SymbolItemRef.Primitive(0));
        m.HitTest(new Point2(20, 20), 1).Should().BeNull();
        m.ItemsIn(new Rect2(-1, -11, 2, 7)).Should().BeEquivalentTo(new[] { SymbolItemRef.Pin(0), SymbolItemRef.Primitive(1) });
        m.Select(new[] { SymbolItemRef.Pin(1) });
        m.DeleteSelection();
        m.Symbol.InternalLinks.Should().BeEmpty();
    }

    [Fact]
    public void History_is_bounded()
    {
        var m = new SymbolEditorModel(new SymbolDefinition { Key = "user.x", Name = "X", Category = "C" });
        for (int i = 0; i < SymbolEditorModel.MaxHistory + 20; i++) m.AddPrimitive(Line(0, i, 10, i));
        int undone = 0;
        while (m.CanUndo) { m.Undo(); undone++; }
        undone.Should().Be(SymbolEditorModel.MaxHistory);
        m.Symbol.Primitives.Should().HaveCount(20);
    }

    // ---------- règles ----------

    [Fact]
    public void Rules_stop_at_the_size_limits_so_a_hostile_symbol_is_refused_at_once()
    {
        var pins = Enumerable.Range(0, 40_000).Select(_ => new ConnectionPoint { Id = "X", Position = new Point2(0, 0) }).ToValueList();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var issues = SymbolEditorRules.Check(Coil() with { ConnectionPoints = pins });
        sw.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(2), "aucun parcours quadratique d'une entrée hors bornes");
        SymbolEditorRules.HasBlocking(issues).Should().BeTrue();
    }

    [Fact]
    public void Rules_block_off_grid_pins_duplicates_empty_primitives_size_and_bad_keys_with_the_faulty_item()
    {
        SymbolEditorRules.Check(Coil()).Should().BeEmpty();
        var bad = Coil() with
        {
            Key = "iec.coil.mine",
            Primitives = Coil().Primitives.Add(Line(1, 1, 1, 1)).Add(new SymbolPrimitive { Kind = PrimitiveKind.Circle, Points = ValueList.Of(new Point2(0, 0)), Radius = 0 }),
            ConnectionPoints = Coil().ConnectionPoints.Add(new ConnectionPoint { Id = "A1", Position = new Point2(2.5, 0) }),
        };
        var issues = SymbolEditorRules.Check(bad);
        issues.Should().OnlyContain(i => i.IsBlocking);
        issues.Should().Contain(i => i.Message.Contains("user.") && i.Item == null);
        issues.Should().Contain(i => i.Item == SymbolItemRef.Pin(2) && i.Message.Contains("5"));
        issues.Should().Contain(i => i.Item == SymbolItemRef.Pin(2) && i.Message.Contains("double"));
        issues.Should().Contain(i => i.Item == SymbolItemRef.Primitive(3));
        issues.Should().Contain(i => i.Item == SymbolItemRef.Primitive(4));
        issues.Should().Contain(i => i.Message.Contains("bobine"), "règle de rôle du validateur : 3 broches");

        var big = Coil() with { Primitives = Coil().Primitives.Add(Line(-40, 0, 40, 0)) };
        SymbolEditorRules.Check(big).Should().Contain(i => i.Message.Contains("trop grand"));
        SymbolEditorRules.HasBlocking(SymbolEditorRules.Check(new SymbolDefinition { Key = "user.empty", Name = "E", Category = "C" })).Should().BeTrue("aucune primitive");
    }

    [Fact]
    public void Inherited_pins_on_the_25_grid_are_a_warning_until_moved_and_keys_must_be_unique()
    {
        var pin = new ConnectionPoint { Id = "1", Position = new Point2(2.5, -10) };
        var def = Coil() with { Role = SymbolRole.Generic, ConnectionPoints = ValueList.Of(pin) };
        var ctx = new SymbolEditorContext(k => k == "user.shipped", k => k == "user.other", new[] { pin });
        SymbolEditorRules.Check(def, ctx).Should().ContainSingle().Which.Severity.Should().Be(SymbolIssueSeverity.Warning);
        SymbolEditorRules.Check(def with { ConnectionPoints = ValueList.Of(pin with { Position = new Point2(7.5, -10) }) }, ctx)
            .Should().ContainSingle(i => i.IsBlocking);
        SymbolEditorRules.Check(def with { Key = "user.other" }, ctx).Should().Contain(i => i.IsBlocking && i.Message.Contains("user.other"));
        SymbolEditorRules.Check(def with { Key = "user.shipped" }, ctx).Should().Contain(i => i.IsBlocking && i.Message.Contains("user.shipped"));
        SymbolEditorRules.Check(def with { Key = "user.Bad Key" }, ctx).Should().Contain(i => i.IsBlocking);
        SymbolEditorRules.Check(def with { Name = "a\u0007b" }, ctx).Should().Contain(i => i.IsBlocking);
    }

    // ---------- occurrences ----------

    private static readonly EntityId F = EntityId.New();

    private static List<Entity> Project(params Entity[] extra)
    {
        var list = new List<Entity> { new Folio { Id = F, Name = "3" } };
        list.AddRange(extra);
        return list;
    }

    private static SymbolInstance Instance(string key, double x, double y) => new() { Id = EntityId.New(), FolioId = F, SymbolKey = key, Position = new Point2(x, y), Tag = "K1" };

    private static Wire WireTo(params (double X, double Y)[] pts) => new() { Id = EntityId.New(), FolioId = F, Points = pts.Select(p => new Point2(p.X, p.Y)).ToValueList(), Number = "12" };

    [Fact]
    public void Updating_keeps_connections_when_connected_pins_stay_and_refuses_when_one_disappears_or_moves()
    {
        var before = Coil();
        var s = Instance(before.Key, 100, 100);
        var w = WireTo((100, 80), (100, 90));                       // fil sur A1 (100, 90)
        var entities = Project(s, w);

        var redrawn = before with { Primitives = before.Primitives.Add(Line(-5, -5, 5, 5)), ConnectionPoints = before.ConnectionPoints.SetItem(1, before.ConnectionPoints[1] with { Position = new Point2(0, 15) }) };
        var ok = SymbolOccurrences.Analyze(entities, before, redrawn);
        ok.Occurrences.Should().Be(1);
        ok.CanUpdate.Should().BeTrue("A1 raccordée reste en place ; A2 non raccordée peut bouger");

        var removed = SymbolOccurrences.Analyze(entities, before, before with { ConnectionPoints = ValueList.Of(before.ConnectionPoints[1]) });
        removed.CanUpdate.Should().BeFalse();
        removed.Broken.Should().ContainSingle().Which.Should().Match<BrokenConnection>(b => b.Pin == "A1" && b.Removed && b.Folio == "3" && b.Tag == "K1" && b.Wires.Single().Id == w.Id);

        var moved = SymbolOccurrences.Analyze(entities, before, before with { ConnectionPoints = before.ConnectionPoints.SetItem(0, before.ConnectionPoints[0] with { Position = new Point2(0, -15) }) });
        moved.CanUpdate.Should().BeFalse();
        moved.Broken.Single().Removed.Should().BeFalse();

        SymbolOccurrences.Analyze(Project(), before, redrawn).Occurrences.Should().Be(0);
    }

    [Fact]
    public void A_terminal_link_naming_a_removed_pin_is_a_lost_connection()
    {
        var before = Coil();
        var s = Instance(before.Key, 50, 50);
        var strip = EntityId.New();
        var t = new Terminal { Id = EntityId.New(), StripId = strip, Levels = ValueList.Of(new TerminalLevel { Symbol = new SymbolLink(s.Id, "A2") }) };
        var impact = SymbolOccurrences.Analyze(Project(s, t), before, before with { ConnectionPoints = ValueList.Of(before.ConnectionPoints[0]) });
        impact.Broken.Should().ContainSingle().Which.Logical.Should().BeTrue();
    }

    // ---------- comparaison des potentiels (revue P20 symed B1-B3) ----------

    private static ISymbolCatalog CatalogWith(params SymbolDefinition[] defs) => new InMemorySymbolCatalog(defs);

    private static SymbolDefinition Other() => Coil() with { Key = "iec.other", Role = SymbolRole.Generic };

    [Fact]
    public void B1_moving_a_pin_that_overlaps_another_symbol_pin_is_refused_as_a_split()
    {
        var before = Coil();
        var s = Instance(before.Key, 100, 100);                    // A2 en (100, 110)
        var o = Instance("iec.other", 100, 120);                   // A1 de l'autre en (100, 110) : broches superposées, sans fil
        var entities = Project(s, o);
        var moved = before with { ConnectionPoints = before.ConnectionPoints.SetItem(1, before.ConnectionPoints[1] with { Position = new Point2(0, 15) }) };

        SymbolOccurrences.Analyze(entities, before, moved).CanUpdate.Should().BeTrue("l'ancienne analyse ne voyait que les fils");
        var impact = SymbolOccurrences.Analyze(entities, before, moved, CatalogWith(before, Other()));
        impact.CanUpdate.Should().BeFalse();
        impact.Changes.Should().Contain(c => c.Kind == PotentialChangeKind.Split && c.Symbol == s.Id && c.Pin == "A2");
    }

    [Fact]
    public void B2_moving_a_free_pin_onto_a_waiting_wire_end_is_refused_as_a_new_connection()
    {
        var before = Coil();
        var s = Instance(before.Key, 100, 100);
        var w = WireTo((100, 115), (100, 140));                     // extrémité en attente en (100, 115)
        var moved = before with { ConnectionPoints = before.ConnectionPoints.SetItem(1, before.ConnectionPoints[1] with { Position = new Point2(0, 15) }) };

        var impact = SymbolOccurrences.Analyze(Project(s, w), before, moved, CatalogWith(before));
        impact.CanUpdate.Should().BeFalse();
        impact.Changes.Should().Contain(c => c.Kind == PotentialChangeKind.Joined && c.Pin == "A2");
    }

    [Fact]
    public void B3_changing_the_role_of_a_used_symbol_is_refused()
    {
        var before = Coil();
        var s = Instance(before.Key, 100, 100);
        var impact = SymbolOccurrences.Analyze(Project(s), before, before with { Role = SymbolRole.Earth }, CatalogWith(before));
        impact.CanUpdate.Should().BeFalse();
        impact.Changes.Should().Contain(c => c.Kind == PotentialChangeKind.RoleChanged && c.Symbol == s.Id);
    }

    [Fact]
    public void A_drawing_only_change_keeps_identical_potentials_and_is_accepted()
    {
        var before = Coil();
        var s = Instance(before.Key, 100, 100);
        var o = Instance("iec.other", 100, 120);
        var w = WireTo((100, 80), (100, 90));
        var redrawn = before with { Primitives = before.Primitives.Add(Line(-5, -5, 5, 5)) };
        SymbolOccurrences.Analyze(Project(s, o, w), before, redrawn, CatalogWith(before, Other())).CanUpdate.Should().BeTrue();
    }

    // ---------- symboles embarqués dans le projet (revue P20 symed I3) ----------

    [Fact]
    public void Embedded_symbols_from_a_file_are_validated_like_the_user_library()
    {
        var info = new ProjectInfo { Id = EntityId.New(), Name = "p" };
        EmbeddedSymbol E(SymbolDefinition d) => new() { Id = EntityId.New(), Definition = d };
        var ok = LammeCAD.Application.Documents.ProjectDocument.CreateNew("p");
        ok.Invoking(d => d.Load(new Entity[] { info, E(Coil()) })).Should().NotThrow();

        foreach (var bad in new[]
        {
            new Entity[] { info, E(Coil() with { Key = "iec.coil" }) },                                       // espace livré
            new Entity[] { info, E(Coil() with { Primitives = ValueList<SymbolPrimitive>.Empty }) },          // sans dessin
            new Entity[] { info, E(Coil() with { ConnectionPoints = ValueList.Of(new ConnectionPoint { Id = "1", Label = "1", Position = new Point2(2.5, 0) }) }) },  // hors grille, non hérité
            new Entity[] { info, E(Coil()), E(Coil()) },                                                      // clé en double
        })
        {
            var doc = LammeCAD.Application.Documents.ProjectDocument.CreateNew("p");
            doc.Invoking(d => d.Load(bad)).Should().Throw<InvalidDataException>();
        }
    }

    // ---------- fabrique, catalogue, raccourcis ----------

    [Fact]
    public void A_copy_gets_a_free_user_key_and_remembers_its_origin()
    {
        var shipped = Coil() with { Key = "iec.coil.contactor" };
        var taken = new HashSet<string> { "user.coil.contactor" };
        var copy = UserSymbolFactory.Copy(shipped, taken.Contains);
        copy.Key.Should().Be("user.coil.contactor_2");
        copy.Attributes[SymbolEditorRules.SourceKeyAttribute].Should().Be("iec.coil.contactor");
        copy.ConnectionPoints.Should().Equal(shipped.ConnectionPoints);
        UserSymbolFactory.Copy(copy, _ => false).Attributes[SymbolEditorRules.SourceKeyAttribute].Should().Be("iec.coil.contactor");
        UserSymbolFactory.New(k => k == "user.nouveau_symbole", "N").Key.Should().Be("user.nouveau_symbole_2");
        UserSymbolFactory.Sanitize("Été / ÉCLAIRAGE..x").Should().Be("ete_eclairage.x");
    }

    [Fact]
    public void Layered_catalog_adds_only_user_keys_and_never_masks_a_shipped_symbol()
    {
        var shipped = new InMemorySymbolCatalog(new[] { Coil() with { Key = "iec.coil" }, Coil() with { Key = "user.clash", Name = "livré" } });
        var layered = new LayeredSymbolCatalog(shipped, new[] { Coil(), Coil() with { Key = "iec.fake" }, Coil() with { Key = "user.clash", Name = "utilisateur" } });
        layered.Find("user.coil").Should().NotBeNull();
        layered.Find("iec.fake").Should().BeNull();
        layered.Find("user.clash")!.Name.Should().Be("livré");
        layered.All.Should().HaveCount(3);
        LayeredSymbolCatalog.ShippedOf(layered).Should().BeSameAs(shipped);
        layered.IsUser("user.coil").Should().BeTrue();
    }

    [Fact]
    public void Editor_shortcuts_are_canonical_and_keep_the_meaning_of_protected_and_tool_keys()
    {
        foreach (var (gesture, action) in SymbolEditorShortcuts.Map)
        {
            ShortcutRules.TryParse(gesture, out var c).Should().BeTrue(gesture);
            c.Should().Be(gesture);
            if (ShortcutRules.Protected.TryGetValue(gesture, out var owner)) owner.Should().Be(action, gesture);
            if (ShortcutRules.ToolKeys.TryGetValue(gesture, out var tool)) tool.Should().Be(action, gesture);
        }
        SymbolEditorShortcuts.Map.Values.Should().OnlyHaveUniqueItems();
        SymbolEditorShortcuts.Find("ctrl+z").Should().Be("edit.undo");
        SymbolEditorShortcuts.Find("Q").Should().BeNull();
    }
}
