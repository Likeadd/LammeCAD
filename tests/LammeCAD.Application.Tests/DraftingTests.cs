using FluentAssertions;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Editing;
using LammeCAD.Application.Scene;
using LammeCAD.Application.Tagging;
using LammeCAD.Application.Tools;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Symbols;
using Xunit;

namespace LammeCAD.Application.Tests;

/// <summary>P23 : dessin rapide (pose sur fil, accrochage séparé, fils multiples, répétition, contact de bobine, alignement).</summary>
public class DraftingTests
{
    private sealed class Env
    {
        public MacroEnv M { get; } = new();
        public SceneIndex Index { get; }
        public Snapper Snapper { get; }
        public Selection Selection { get; } = new();
        public ToolContext Ctx { get; }
        public ProjectDocument Doc => M.Doc;
        public EntityId Folio => M.Folio;

        public Env()
        {
            Index = new SceneIndex(Doc, M.Catalog);
            Snapper = new Snapper(Doc, Index);
            Selection.Attach(Doc);
            Ctx = new ToolContext(Doc, Selection, Index, Snapper, Folio) { Zoom = 3, Tagging = M.Tagging };
        }

        public Wire AddWire(params (double X, double Y)[] p)
        {
            var w = new Wire { Id = EntityId.New(), FolioId = Folio, Points = p.Select(q => new Point2(q.X, q.Y)).ToValueList() };
            using var tx = Doc.Begin("fil");
            tx.Add(w);
            tx.Commit();
            return w;
        }

        public SymbolInstance AddSymbol(string key, double x, double y, Rotation90 rot = Rotation90.R0, string tag = "", ValueMap? attributes = null)
        {
            var s = new SymbolInstance { Id = EntityId.New(), FolioId = Folio, SymbolKey = key, Position = new Point2(x, y), Rotation = rot, Tag = tag, Attributes = attributes ?? ValueMap.Empty };
            using var tx = Doc.Begin("symbole");
            tx.Add(s);
            tx.Commit();
            return s;
        }

        public static void Click(Tool tool, double x, double y, bool alt = false)
        {
            var p = new PointerInfo(new Point2(x, y), Alt: alt);
            tool.PointerMove(p); tool.PointerDown(p); tool.PointerUp(p);
        }

        public Point2 Pin(SymbolInstance s, string pin) => s.Transform.Apply(M.Catalog.Find(s.SymbolKey)!.Pin(pin)!.Position);
    }

    // ---------- a. pose sur un fil ----------

    [Fact]
    public void Symbol_dropped_on_a_vertical_wire_cuts_it_and_connects_both_halves_in_one_undo_step()
    {
        var t = new Env();
        var w = t.AddWire((100, 50), (100, 150));
        int steps = t.Doc.UndoHistory.Count;
        var tool = new InsertSymbolTool(t.Ctx, "iec.contact.no");
        Env.Click(tool, 100, 100);
        t.Doc.UndoHistory.Count.Should().Be(steps + 1, "coupe + pose + repérage = une étape");
        var sym = t.Doc.All<SymbolInstance>().Single();
        sym.Rotation.Should().Be(Rotation90.R0);
        var wires = t.Doc.All<Wire>().OrderBy(x => x.Points[0].Y).ToList();
        wires.Should().HaveCount(2);
        wires[0].Points.Should().Equal(new Point2(100, 50), t.Pin(sym, "13"));
        wires[1].Points.Should().Equal(t.Pin(sym, "14"), new Point2(100, 150));
        var pot = t.M.Potentials();
        pot.OfPin(sym.Id, "13")!.Id.Should().NotBe(pot.OfPin(sym.Id, "14")!.Id, "le contact est ouvert : deux potentiels");
        pot.OfPin(sym.Id, "13")!.Members.Should().Contain(m => m.Entity == wires[0].Id);
        pot.OfPin(sym.Id, "14")!.Members.Should().Contain(m => m.Entity == wires[1].Id);
        t.Doc.Undo();
        t.Doc.All<Wire>().Should().ContainSingle().Which.Should().Be(w);
        t.Doc.All<SymbolInstance>().Should().BeEmpty();
    }

    [Fact]
    public void Symbol_dropped_on_a_horizontal_wire_turns_to_follow_the_wire()
    {
        var t = new Env();
        t.AddWire((50, 100), (150, 100));
        var tool = new InsertSymbolTool(t.Ctx, "iec.coil.contactor");
        tool.PointerMove(new PointerInfo(new Point2(100, 100)));
        tool.OnWire.Should().BeTrue();
        tool.GhostSymbol!.Rotation.Should().BeOneOf(Rotation90.R90, Rotation90.R270);
        Env.Click(tool, 100, 100);
        var sym = t.Doc.All<SymbolInstance>().Single();
        t.Pin(sym, "A1").Y.Should().BeApproximately(100, 1e-9);
        t.Pin(sym, "A2").Y.Should().BeApproximately(100, 1e-9);
        var ends = t.Doc.All<Wire>().SelectMany(w => new[] { w.Points[0], w.Points[^1] }).ToList();
        ends.Should().Contain(t.Pin(sym, "A1")).And.Contain(t.Pin(sym, "A2"));
        t.Doc.All<Wire>().Should().HaveCount(2);
    }

    [Fact]
    public void Alt_or_the_option_leaves_the_wire_untouched_and_a_symbol_off_wire_changes_nothing_else()
    {
        var t = new Env();
        var w = t.AddWire((100, 50), (100, 150));
        Env.Click(new InsertSymbolTool(t.Ctx, "iec.contact.no"), 100, 100, alt: true);
        t.Doc.All<Wire>().Should().ContainSingle().Which.Should().Be(w);
        t.Ctx.InsertOnWire = false;
        Env.Click(new InsertSymbolTool(t.Ctx, "iec.contact.no"), 100, 100);
        t.Doc.All<Wire>().Should().ContainSingle().Which.Should().Be(w);
        t.Ctx.InsertOnWire = true;
        Env.Click(new InsertSymbolTool(t.Ctx, "iec.contact.no"), 300, 100);
        t.Doc.All<Wire>().Should().ContainSingle().Which.Should().Be(w);
    }

    [Theory]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, true)]
    public void Revue_M3_a_hidden_locked_or_generated_wire_is_never_cut_by_a_symbol_insertion(bool visible, bool unlocked, bool generated)
    {
        var t = new Env();
        var w = t.AddWire((100, 50), (100, 150));
        using (var tx = t.Doc.Begin("calque"))
        {
            var layer = generated ? LammeCAD.Domain.Reports.GeneratedContent.LayerPrefix + "strip" : "cache";
            if (!generated) tx.Add(new LayerDefinition { Id = EntityId.New(), Name = layer, Visible = visible, Locked = !unlocked });
            tx.Update(w = w with { Layer = layer });
            tx.Commit();
        }
        Env.Click(new InsertSymbolTool(t.Ctx, "iec.contact.no"), 100, 100);
        t.Doc.All<SymbolInstance>().Should().ContainSingle("le symbole est posé");
        t.Doc.All<Wire>().Should().ContainSingle().Which.Should().Be(w, "le fil caché, verrouillé ou généré reste intact");
    }

    [Fact]
    public void Three_pole_contact_cuts_one_wire_per_pole()
    {
        var t = new Env();
        foreach (var x in new[] { 90.0, 100, 110 }) t.AddWire((x, 50), (x, 150));
        Env.Click(new InsertSymbolTool(t.Ctx, "iec.contact.power3p"), 100, 100);
        t.Doc.All<Wire>().Should().HaveCount(6);
        var sym = t.Doc.All<SymbolInstance>().Single();
        WireInsertService.ThroughPairs(t.M.Catalog.Find("iec.contact.power3p")!).Should().HaveCount(3);
        t.M.Potentials().OfPin(sym.Id, "1")!.Id.Should().NotBe(t.M.Potentials().OfPin(sym.Id, "2")!.Id);
    }

    [Fact]
    public void Wire_cut_drops_the_manual_number_of_the_second_half_and_a_zero_length_half_disappears()
    {
        var t = new Env();
        var w = t.AddWire((100, 50), (100, 150));
        using (var tx = t.Doc.Begin("num")) { tx.Update(w with { Number = "L1", NumberLocked = true }); tx.Commit(); }
        Env.Click(new InsertSymbolTool(t.Ctx, "iec.contact.no"), 100, 100);
        var wires = t.Doc.All<Wire>().OrderBy(x => x.Points[0].Y).ToList();
        wires[0].Number.Should().Be("L1");
        wires[1].Number.Should().BeNull();
        wires[1].NumberLocked.Should().BeFalse();
        // un fil qui commence exactement sur la broche 13 : la première moitié est de longueur nulle et disparaît
        var t2 = new Env();
        t2.AddWire((100, 90), (100, 150));
        Env.Click(new InsertSymbolTool(t2.Ctx, "iec.contact.no"), 100, 100);
        var only = t2.Doc.All<Wire>().ToList();
        only.Should().ContainSingle();
        only[0].Points[0].Should().Be(new Point2(100, 110));
    }

    // ---------- b. accrochage ----------

    [Fact]
    public void Symbol_grid_snap_is_separate_from_wires_and_texts()
    {
        var t = new Env();
        var raw = new Point2(23.3, 41.8);
        t.Snapper.Snap(raw, t.Folio, null, SnapFor.Symbol).Kind.Should().Be(SnapKind.Grid);
        t.Snapper.SymbolGridEnabled = false;
        t.Snapper.Snap(raw, t.Folio, null, SnapFor.Symbol).Should().Be(new SnapResult(raw, SnapKind.None));
        t.Snapper.Snap(raw, t.Folio).Kind.Should().Be(SnapKind.Grid);
        t.Snapper.Snap(raw, t.Folio, null, SnapFor.Text).Kind.Should().Be(SnapKind.Grid);
        t.Snapper.TextGridEnabled = false;
        t.Snapper.Snap(raw, t.Folio, null, SnapFor.Text).Kind.Should().Be(SnapKind.None);
        t.Snapper.Snap(raw, t.Folio).Kind.Should().Be(SnapKind.Grid);
        t.Snapper.GridEnabled = false;
        t.Snapper.SymbolGridEnabled = true;
        t.Snapper.Snap(raw, t.Folio, null, SnapFor.Symbol).Kind.Should().Be(SnapKind.None, "la grille générale coupe tout");
    }

    [Fact]
    public void Insert_tool_without_grid_keeps_the_free_position_but_still_snaps_to_pins()
    {
        var t = new Env();
        t.Snapper.SymbolGridEnabled = false;
        var tool = new InsertSymbolTool(t.Ctx, "iec.contact.no");
        tool.PointerMove(new PointerInfo(new Point2(33.3, 77.7)));
        tool.GhostSymbol!.Position.Should().Be(new Point2(33.3, 77.7), "origine du symbole au curseur, sans grille");
        var other = t.AddSymbol("iec.contact.no", 200, 200);
        var target = t.Pin(other, "14");
        tool.PointerMove(new PointerInfo(new Point2(target.X + 0.4, target.Y - 10 + 0.3)));
        t.Pin(tool.GhostSymbol!, "14").Should().Be(target);
    }

    [Fact]
    public void A_pin_wins_over_a_closer_wire_end()
    {
        var t = new Env();
        t.AddWire((10, 10), (10, 60));
        var s = t.AddSymbol("iec.contact.no", 10.5, 20);   // broche 13 en (10,5, 10)
        t.Snapper.GridEnabled = false;
        var r = t.Snapper.Snap(new Point2(10, 10), t.Folio);
        r.Kind.Should().Be(SnapKind.Pin);
        r.Point.Should().Be(t.Pin(s, "13"));
    }

    // ---------- c. fils multiples ----------

    [Fact]
    public void Offset_keeps_bends_parallel()
    {
        var o = MultiWireService.Offset(new[] { new Point2(0, 0), new Point2(100, 0), new Point2(100, 100) }, 5);
        o.Should().Equal(new Point2(0, 5), new Point2(95, 5), new Point2(95, 100));
        Wire.IsOrthogonal(o).Should().BeTrue();
        MultiWireService.Offset(new[] { new Point2(0, 0), new Point2(0, 100) }, 5).Should().Equal(new Point2(-5, 0), new Point2(-5, 100));
    }

    [Theory]
    [InlineData("l123", 3)]
    [InlineData("l123n", 4)]
    [InlineData("l123npe", 5)]
    [InlineData("dc", 2)]
    public void Multi_wire_tool_draws_the_whole_set_in_one_transaction_with_classes(string preset, int count)
    {
        var t = new Env();
        var p = MultiWireService.Find(preset)!;
        int steps = t.Doc.UndoHistory.Count;
        var tool = new MultiWireTool(t.Ctx, p, 10);
        Env.Click(tool, 100, 50);
        var end = new PointerInfo(new Point2(100, 150));
        tool.PointerMove(end); tool.PointerDown(end);
        tool.KeyDown(ToolKey.Enter);
        var wires = t.Doc.All<Wire>().OrderBy(w => w.Points[0].X).ToList();
        wires.Should().HaveCount(count);
        t.Doc.UndoHistory.Count.Should().Be(steps + 1);
        wires.Select(w => w.Class).Should().BeEquivalentTo(p.Classes);
        wires.Select(w => w.Points[0].X).Distinct().Should().HaveCount(count);
        (wires[^1].Points[0].X - wires[0].Points[0].X).Should().BeApproximately(10.0 * (count - 1), 1e-9);
        wires.All(w => w.Points[0].Y == 50 && w.Points[w.Points.Count - 1].Y == 150).Should().BeTrue();
        t.Selection.Ids.Should().BeEquivalentTo(tool.LastCreated);
        t.Doc.Undo();
        t.Doc.All<Wire>().Should().BeEmpty();
    }

    [Fact]
    public void Multi_wire_refuses_a_bad_pitch_and_a_non_orthogonal_path_without_writing()
    {
        var t = new Env();
        var p = MultiWireService.Find("l123")!;
        MultiWireService.Create(t.Doc, t.Folio, new[] { new Point2(0, 0), new Point2(0, 50) }, p, 0, "0", 1).Refusal.Should().NotBeNull();
        MultiWireService.Create(t.Doc, t.Folio, new[] { new Point2(0, 0), new Point2(30, 50) }, p, 5, "0", 1).Refusal.Should().NotBeNull();
        MultiWireService.Create(t.Doc, t.Folio, new[] { new Point2(0, 0), new Point2(0, 50) }, p, double.NaN, "0", 1).Refusal.Should().NotBeNull();
        t.Doc.All<Wire>().Should().BeEmpty();
    }

    [Fact]
    public void Multi_wire_conductors_land_on_the_poles_of_a_three_pole_contact()
    {
        var t = new Env();
        var s = t.AddSymbol("iec.contact.power3p", 100, 100);
        // pas de 10 mm = écart des pôles ; le tracé de référence suit la broche 1 (x = 90), les autres sont décalés vers x croissant quand on trace vers le haut
        var created = MultiWireService.Create(t.Doc, t.Folio, new[] { new Point2(90, 90), new Point2(90, 60) }, MultiWireService.Find("l123")!, 10, "0", 1).Created;
        created.Should().HaveCount(3);
        var tops = t.Doc.All<Wire>().Select(w => w.Points.OrderBy(p => p.Y).Last()).Select(p => p.X).Order().ToList();
        tops.Should().Equal(90, 100, 110);
        t.M.Potentials().OfPin(s.Id, "1").Should().NotBeNull();
        t.M.Potentials().OfPin(s.Id, "1")!.Members.Should().Contain(m => t.Doc.Get(m.Entity) is Wire);
    }

    // ---------- d. répétition ----------

    [Fact]
    public void Repeat_places_n_copies_at_a_constant_pitch_with_incremented_tags_in_one_undo_step()
    {
        var t = new Env();
        var k = t.AddSymbol("iec.coil.contactor", 50, 50);
        t.M.Tagging.AutoTag(false).Should().Be(1);
        int steps = t.Doc.UndoHistory.Count;
        var r = t.M.Clip.Repeat(t.Folio, new[] { k.Id }, 3, new Vector2(30, 0));
        r.Ok.Should().BeTrue(r.Message);
        t.Doc.UndoHistory.Count.Should().Be(steps + 1);
        var coils = t.Doc.All<SymbolInstance>().OrderBy(s => s.Position.X).ToList();
        coils.Select(s => s.Position.X).Should().Equal(50, 80, 110, 140);
        coils.Select(s => s.Tag).Should().Equal("K1", "K2", "K3", "K4");
        t.Doc.Undo();
        t.Doc.All<SymbolInstance>().Should().ContainSingle();
    }

    [Fact]
    public void Repeat_refuses_bad_counts_and_null_steps()
    {
        var t = new Env();
        var k = t.AddSymbol("iec.coil.contactor", 50, 50);
        t.M.Clip.Repeat(t.Folio, new[] { k.Id }, 0, new Vector2(10, 0)).Ok.Should().BeFalse();
        t.M.Clip.Repeat(t.Folio, new[] { k.Id }, 3, new Vector2(0, 0)).Ok.Should().BeFalse();
        t.M.Clip.Repeat(t.Folio, new[] { k.Id }, 3, new Vector2(double.NaN, 0)).Ok.Should().BeFalse();
        t.M.Clip.Repeat(t.Folio, new[] { k.Id }, LammeCAD.Application.Clipboard.ClipboardService.MaxRepeat + 1, new Vector2(10, 0)).Ok.Should().BeFalse();
        t.Doc.All<SymbolInstance>().Should().ContainSingle();
    }

    [Fact]
    public void Revue_m3_repeat_that_would_create_too_many_elements_is_refused_before_any_change()
    {
        var t = new Env();
        const int n = (LammeCAD.Application.Clipboard.ClipboardService.MaxRepeatItems / LammeCAD.Application.Clipboard.ClipboardService.MaxRepeat) + 1;
        var ids = new List<EntityId>();
        using (var tx = t.Doc.Begin("traits"))
        {
            for (int i = 0; i < n; i++)
            {
                var g = new GraphicShape { Id = EntityId.New(), FolioId = t.Folio, Kind = ShapeKind.Line, Points = ValueList.Of(new Point2(i, 0), new Point2(i, 5)) };
                tx.Add(g);
                ids.Add(g.Id);
            }
            tx.Commit();
        }
        int steps = t.Doc.UndoHistory.Count, count = t.Doc.Entities.Count();
        var r = t.M.Clip.Repeat(t.Folio, ids, LammeCAD.Application.Clipboard.ClipboardService.MaxRepeat, new Vector2(0, 10));
        r.Ok.Should().BeFalse();
        r.Message.Should().Contain(LammeCAD.Application.Clipboard.ClipboardService.MaxRepeatItems.ToString(System.Globalization.CultureInfo.CurrentCulture));
        t.Doc.UndoHistory.Count.Should().Be(steps);
        t.Doc.Entities.Count().Should().Be(count);
        t.M.Clip.Repeat(t.Folio, ids, 2, new Vector2(0, 10)).Ok.Should().BeTrue("sous le plafond, la répétition reste possible");
    }

    // ---------- e. contact depuis une bobine ----------

    [Fact]
    public void Contacts_of_a_coil_respect_the_declared_capacity_and_join_the_component()
    {
        var t = new Env();
        var coil = t.AddSymbol("iec.coil.contactor", 50, 50, attributes: new ValueMap(new[] { new KeyValuePair<string, string>("contacts", "1NO+1NC") }));
        t.M.Tagging.AutoTag(false);
        var svc = new ContactFromCoilService(t.Doc, t.M.Catalog);
        var tag = t.Doc.Get<SymbolInstance>(coil.Id)!.Tag;
        tag.Should().Be("K1");
        svc.Available(coil.Id).Select(c => c.Kind.ToString()).Should().Equal("NormallyOpen", "NormallyClosed");

        var tool = new InsertSymbolTool(t.Ctx, "iec.contact.no", tag);
        int steps = t.Doc.UndoHistory.Count;
        Env.Click(tool, 200, 100);
        t.Doc.UndoHistory.Count.Should().Be(steps + 1);
        var contact = t.Doc.All<SymbolInstance>().Single(s => s.SymbolKey == "iec.contact.no");
        contact.Tag.Should().Be("K1");
        contact.ComponentId.Should().NotBeNull("le contact rejoint un composant du repère de la bobine");
        svc.Available(coil.Id).Select(c => c.Kind.ToString()).Should().Equal("NormallyClosed");
        var cr = CrossReferenceEngine(t);
        cr.ForTag("K1")!.Contacts.Should().ContainSingle(c => c.Symbol == contact.Id);
        t.Doc.Undo();
        svc.Available(coil.Id).Should().HaveCount(2);
    }

    private static LammeCAD.Domain.CrossRef.CrossReferences CrossReferenceEngine(Env t) =>
        LammeCAD.Domain.CrossRef.CrossReferenceEngine.Build(t.Doc.Entities.ToList(), t.M.Catalog);

    [Fact]
    public void Coil_without_declared_capacity_offers_every_kind_and_a_non_coil_offers_none()
    {
        var t = new Env();
        var coil = t.AddSymbol("iec.coil.contactor", 50, 50);
        t.M.Tagging.AutoTag(false);
        var svc = new ContactFromCoilService(t.Doc, t.M.Catalog);
        svc.Available(coil.Id).Select(c => c.Kind).Should().HaveCount(4);
        svc.Available(coil.Id).Should().OnlyContain(c => c.Free == null);
        var lamp = t.AddSymbol("iec.signal.lamp", 300, 50);
        svc.Available(lamp.Id).Should().BeEmpty();
        svc.CoilOf(lamp.Id).Should().BeNull();
    }

    // ---------- g. alignement et répartition ----------

    [Fact]
    public void Align_left_moves_to_the_common_left_edge_in_one_step_and_wires_follow()
    {
        var t = new Env();
        var a = t.AddSymbol("iec.signal.lamp", 50, 50);
        var b = t.AddSymbol("iec.signal.lamp", 90, 80);
        var svc = new AlignService(t.Doc, t.Index);
        int steps = t.Doc.UndoHistory.Count;
        var r = svc.Align(t.Folio, new[] { a.Id, b.Id }, AlignMode.Left);
        r.Ok.Should().BeTrue(r.Message);
        t.Doc.UndoHistory.Count.Should().Be(steps + 1);
        t.Doc.Get<SymbolInstance>(b.Id)!.Position.X.Should().BeApproximately(50, 1e-9);
        t.Doc.Get<SymbolInstance>(a.Id)!.Position.Should().Be(a.Position);
        t.Doc.Undo();
        t.Doc.Get<SymbolInstance>(b.Id)!.Position.X.Should().Be(90);
        svc.Align(t.Folio, new[] { a.Id }, AlignMode.Left).Ok.Should().BeFalse();
    }

    [Fact]
    public void Align_top_and_center_use_the_selection_envelope_and_a_second_call_changes_nothing()
    {
        var t = new Env();
        var a = t.AddSymbol("iec.signal.lamp", 50, 50);
        var b = t.AddSymbol("iec.signal.lamp", 90, 80);
        var svc = new AlignService(t.Doc, t.Index);
        svc.Align(t.Folio, new[] { a.Id, b.Id }, AlignMode.Top).Ok.Should().BeTrue();
        t.Doc.Get<SymbolInstance>(b.Id)!.Position.Y.Should().BeApproximately(50, 1e-9);
        int steps = t.Doc.UndoHistory.Count;
        var again = svc.Align(t.Folio, new[] { a.Id, b.Id }, AlignMode.Top);
        again.Ok.Should().BeTrue();
        t.Doc.UndoHistory.Count.Should().Be(steps, "déjà aligné : aucune étape d'annulation");
        svc.Align(t.Folio, new[] { a.Id, b.Id }, AlignMode.CenterHorizontal).Ok.Should().BeTrue();
        t.Doc.Get<SymbolInstance>(a.Id)!.Position.X.Should().BeApproximately(t.Doc.Get<SymbolInstance>(b.Id)!.Position.X, 1e-9);
    }

    [Fact]
    public void Distribute_equalizes_the_gaps_between_three_items()
    {
        var t = new Env();
        var a = t.AddSymbol("iec.signal.lamp", 50, 50);
        var b = t.AddSymbol("iec.signal.lamp", 70, 50);
        var c = t.AddSymbol("iec.signal.lamp", 150, 50);
        var svc = new AlignService(t.Doc, t.Index);
        var r = svc.Distribute(t.Folio, new[] { a.Id, b.Id, c.Id }, DistributeAxis.Horizontal);
        r.Ok.Should().BeTrue(r.Message);
        double Left(EntityId id) => t.Index.BoundsOf(id).X;
        double Right(EntityId id) => t.Index.BoundsOf(id).Right;
        (Left(b.Id) - Right(a.Id)).Should().BeApproximately(Left(c.Id) - Right(b.Id), 1e-6);
        t.Doc.Get<SymbolInstance>(c.Id)!.Position.X.Should().Be(150);
        svc.Distribute(t.Folio, new[] { a.Id, b.Id }, DistributeAxis.Vertical).Ok.Should().BeFalse();
    }

    [Fact]
    public void Align_keeps_connected_wires_attached()
    {
        var t = new Env();
        var a = t.AddSymbol("iec.signal.lamp", 50, 50);
        var b = t.AddSymbol("iec.signal.lamp", 90, 50);
        var w = t.AddWire((90, 20), (90, t.Pin(b, "X1").Y));   // arrive sur la broche X1 de b
        var svc = new AlignService(t.Doc, t.Index);
        svc.Align(t.Folio, new[] { a.Id, b.Id }, AlignMode.CenterHorizontal).Ok.Should().BeTrue();
        var nb = t.Doc.Get<SymbolInstance>(b.Id)!;
        t.Doc.Get<Wire>(w.Id)!.Points[^1].Should().Be(t.Pin(nb, "X1"));
        Wire.IsOrthogonal(t.Doc.Get<Wire>(w.Id)!.Points).Should().BeTrue();
    }
}
