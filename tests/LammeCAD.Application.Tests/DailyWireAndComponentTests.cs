using FluentAssertions;
using FsCheck;
using FsCheck.Xunit;
using LammeCAD.Application.Cables;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Editing;
using LammeCAD.Application.Localization;
using LammeCAD.Application.Potentials;
using LammeCAD.Application.Scene;
using LammeCAD.Application.Tagging;
using LammeCAD.Application.Tools;
using LammeCAD.Domain;
using LammeCAD.Domain.CrossRef;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Symbols;
using LammeCAD.TestSupport;
using Xunit;

namespace LammeCAD.Application.Tests;

/// <summary>Document de fils : A (50 ; 50) et B (100 ; 105), broches 1/2 en ±5 ; w10 A:2→coude, w11 coude→B:1, w12 isolé, w13 relié à la terre.</summary>
internal sealed class WireEnv
{
    public const string Dev = "w.dev", Pe = "w.pe";
    public ProjectDocument Doc { get; } = ProjectDocument.CreateNew("W");
    public InMemorySymbolCatalog Catalog { get; } = new(new[]
    {
        new SymbolDefinition
        {
            Key = Dev, Role = SymbolRole.Generic, FunctionLetter = "Q",
            ConnectionPoints = ValueList.Of(new ConnectionPoint { Id = "1", Position = new Point2(0, -5) }, new ConnectionPoint { Id = "2", Position = new Point2(0, 5) }),
        },
        new SymbolDefinition { Key = Pe, Role = SymbolRole.Earth, ConnectionPoints = ValueList.Of(new ConnectionPoint { Id = "1", Position = new Point2(0, 0) }) },
    });
    public EntityId Folio { get; }
    public PotentialService Potentials { get; }
    public WireService Wires { get; }
    public Wire W10 { get; }
    public Wire W11 { get; }
    public Wire W12 { get; }
    public Wire W13 { get; }

    public WireEnv()
    {
        Folio = Doc.Folios.First().Id;
        Potentials = new PotentialService(Doc, Catalog);
        Wires = new WireService(Doc, Catalog, Potentials);
        W10 = W((50, 55), (50, 100));
        W11 = W((50, 100), (100, 100));
        W12 = W((50, 45), (50, 20));
        W13 = W((200, 50), (200, 80), (230, 80));
        using var tx = Doc.Begin("init");
        tx.Add(new SymbolInstance { Id = EntityId.New(), FolioId = Folio, SymbolKey = Dev, Position = new Point2(50, 50) });
        tx.Add(new SymbolInstance { Id = EntityId.New(), FolioId = Folio, SymbolKey = Dev, Position = new Point2(100, 105) });
        tx.Add(new SymbolInstance { Id = EntityId.New(), FolioId = Folio, SymbolKey = Pe, Position = new Point2(200, 50) });
        foreach (var w in new[] { W10, W11, W12, W13 }) tx.Add(w);
        tx.Commit();
    }

    private Wire W(params (double X, double Y)[] p) => new() { Id = EntityId.New(), FolioId = Folio, Points = p.Select(q => new Point2(q.X, q.Y)).ToValueList() };

    public List<Entity> Snapshot() => Doc.Entities.OrderBy(e => e.Id.Value).ToList();

    public HashSet<string> Partition() => ClipEnv.Partition(Potentials.Result);

    /// <summary>I2 : résultat du moteur sur le document ≡ résultat sur un document rechargé depuis le même ensemble d'entités.</summary>
    public void PotentialsMatchAReload()
    {
        var reloaded = new ProjectDocument();
        reloaded.Load(Doc.Entities.ToList());
        ClipEnv.Partition(new PotentialEngine(Catalog).Compute(reloaded.All<FolioEntity>())).Should().BeEquivalentTo(Partition());
    }
}

/// <summary>Spec P12 L2 (Application) : repère manuel, coupure (FsCheck coupure + annulation), couleur, tracé, propriétés et attributs, affectation de repère, câble.</summary>
public class DailyWireAndComponentTests
{
    // ---------- repère manuel ----------

    [Fact]
    public void Manual_number_is_one_step_on_the_whole_potential_with_exact_undo_redo()
    {
        var t = new WireEnv();
        var before = t.Snapshot();
        var r = t.Wires.SetManualNumber(t.W11.Id, "21");
        r.Ok.Should().BeTrue();
        r.Changed.Should().Be(2);
        t.Doc.UndoName.Should().Be(Text.Get("p12.tx.wire.number"));
        t.Doc.Get<Wire>(t.W10.Id)!.Should().Match<Wire>(w => w.Number == "21" && w.NumberLocked);
        t.Doc.Get<Wire>(t.W12.Id)!.Number.Should().BeNull();
        var after = t.Snapshot();
        t.Doc.Undo();
        t.Snapshot().Should().Equal(before);
        t.Doc.Redo();
        t.Snapshot().Should().Equal(after);
        t.PotentialsMatchAReload();
    }

    [Fact]
    public void Manual_number_locked_elsewhere_is_refused_without_changeset()
    {
        var t = new WireEnv();
        t.Wires.SetManualNumber(t.W12.Id, "21").Ok.Should().BeTrue();
        int steps = t.Doc.UndoHistory.Count, rev = t.Doc.Revision;
        var r = t.Wires.SetManualNumber(t.W10.Id, "21");
        r.Ok.Should().BeFalse();
        r.Message.Should().Contain("21");
        (t.Doc.UndoHistory.Count, t.Doc.Revision).Should().Be((steps, rev));
        t.Wires.SetManualNumber(t.W10.Id, "x\u0001").Ok.Should().BeFalse();
        t.Doc.UndoHistory.Should().HaveCount(steps);
    }

    [Fact]
    public void Blank_number_returns_the_potential_to_automatic_numbering_and_auto_never_touches_locked_numbers()
    {
        var t = new WireEnv();
        var tagging = new TaggingService(t.Doc, t.Catalog, t.Potentials);
        t.Wires.SetManualNumber(t.W10.Id, "A7");
        tagging.AutoNumberWires(renumberExisting: true);
        t.Doc.Get<Wire>(t.W10.Id)!.Number.Should().Be("A7");
        t.Doc.Get<Wire>(t.W11.Id)!.Number.Should().Be("A7");
        t.Wires.SetManualNumber(t.W10.Id, "").Ok.Should().BeTrue();
        t.Doc.Get<Wire>(t.W10.Id)!.Should().Match<Wire>(w => w.Number == null && !w.NumberLocked);
        t.Doc.Get<Wire>(t.W11.Id)!.Should().Match<Wire>(w => w.Number == null && !w.NumberLocked);
        t.Wires.SetManualNumber(t.W10.Id, "").Message.Should().Be(Text.Get("p12.l2.number.unchanged"));
    }

    // ---------- coupure ----------

    [Fact]
    public void Break_keeps_the_partition_and_refusals_leave_no_changeset()
    {
        var t = new WireEnv();
        t.Wires.SetManualNumber(t.W13.Id, "PE");
        var partition = t.Partition();
        var r = t.Wires.Break(t.W13.Id, new Point2(215, 80), withGap: false);
        r.Ok.Should().BeTrue();
        t.Doc.UndoName.Should().Be(Text.Get("p12.tx.wire.break"));
        var second = t.Doc.Get<Wire>(r.Created!.Value)!;
        (second.Number, second.NumberLocked).Should().Be(("PE", true));
        t.Partition().Select(p => p.Replace("," + second.Id, "", StringComparison.Ordinal).Replace(second.Id + ",", "", StringComparison.Ordinal))
            .Should().BeEquivalentTo(partition);
        t.PotentialsMatchAReload();
        int steps = t.Doc.UndoHistory.Count;
        t.Wires.Break(t.W13.Id, new Point2(200, 80), false).Ok.Should().BeFalse();      // coude
        t.Wires.Break(t.W13.Id, new Point2(200, 50), false).Ok.Should().BeFalse();      // extrémité
        t.Wires.Break(EntityId.New(), new Point2(0, 0), false).Ok.Should().BeFalse();
        t.Doc.UndoHistory.Should().HaveCount(steps);
    }

    [Fact]
    public void Shift_break_with_a_gap_gives_two_potentials_and_no_duplicated_number()
    {
        var t = new WireEnv();
        t.Wires.SetManualNumber(t.W10.Id, "5");
        var core = new CableCore { Id = EntityId.New(), CableId = EntityId.New(), Index = 1, Wire = t.W10.Id };
        using (var tx = t.Doc.Begin("câble"))
        {
            tx.Add(new Cable { Id = core.CableId, Tag = "W1" });
            tx.Add(core);
            tx.Commit();
        }
        var r = t.Wires.Break(t.W10.Id, new Point2(50, 70), withGap: true);
        r.Ok.Should().BeTrue();
        r.Warnings.Should().ContainSingle();
        var second = t.Doc.Get<Wire>(r.Created!.Value)!;
        (second.Number, second.NumberLocked).Should().Be((null, false));
        second.Points[0].Should().Be(new Point2(50, 75));
        t.Potentials.Result.OfWire(t.W10.Id)!.Id.Should().NotBe(t.Potentials.Result.OfWire(second.Id)!.Id);
        t.Doc.Get<CableCore>(core.Id)!.Wire.Should().Be(t.W10.Id);
    }

    [Property(MaxTest = 60)]
    public void Break_then_undo_restores_the_identical_state(PositiveInt along, bool gap, bool which)
    {
        var t = new WireEnv();
        var before = t.Snapshot();
        var partition = t.Partition();
        var wire = which ? t.W10 : t.W11;                   // w10 vertical 55→100, w11 horizontal 50→100
        double d = 1 + (along.Get % 40);                    // 1…40 mm du départ : jamais une extrémité
        var at = which ? new Point2(50, 55 + d) : new Point2(50 + d, 100);
        int steps = t.Doc.UndoHistory.Count;
        var r = t.Wires.Break(wire.Id, at, gap);
        r.Ok.Should().BeTrue();
        t.Doc.UndoHistory.Should().HaveCount(steps + 1);
        t.Doc.Undo();
        t.Snapshot().Should().Equal(before);
        t.Partition().Should().BeEquivalentTo(partition);
        t.Doc.Redo();
        t.Doc.Get<Wire>(r.Created!.Value).Should().NotBeNull();
        t.PotentialsMatchAReload();
    }

    [Fact]
    public void Break_tool_cuts_at_the_projected_click_and_shift_adds_a_gap()
    {
        var t = new WireEnv();
        var index = new SceneIndex(t.Doc, t.Catalog);
        var sel = new Selection();
        sel.Attach(t.Doc);
        var ctx = new ToolContext(t.Doc, sel, index, new Snapper(t.Doc, index), t.Folio) { Zoom = 3 };
        WireOpResult? last = null;
        var tool = new WireBreakTool(ctx, t.Wires, r => last = r);
        TestEnv.Click(tool, 70.4, 100.6);
        last!.Ok.Should().BeTrue();
        t.Doc.Get<Wire>(t.W11.Id)!.Points[^1].Should().Be(new Point2(70, 100));
        sel.Ids.Should().HaveCount(2);
        TestEnv.Click(tool, 300, 300);
        last!.Ok.Should().BeFalse();
        TestEnv.Click(tool, 50.2, 80.3, shift: true);
        last!.Ok.Should().BeTrue();
        t.Doc.All<Wire>().Should().HaveCount(6);
    }

    // ---------- coupure : revue L2 (I3, connexions créées) ----------

    private sealed class BreakEnv
    {
        public ProjectDocument Doc { get; } = ProjectDocument.CreateNew("B");
        public InMemorySymbolCatalog Catalog { get; } = new WireEnv().Catalog;
        public EntityId Folio { get; }
        public PotentialService Potentials { get; }
        public WireService Wires { get; }

        public BreakEnv()
        {
            Folio = Doc.Folios.First().Id;
            Potentials = new PotentialService(Doc, Catalog);
            Wires = new WireService(Doc, Catalog, Potentials);
        }

        public Wire W(params (double X, double Y)[] p) => new() { Id = EntityId.New(), FolioId = Folio, Points = p.Select(q => new Point2(q.X, q.Y)).ToValueList() };

        public SymbolInstance Dev(double x, double y) => new() { Id = EntityId.New(), FolioId = Folio, SymbolKey = WireEnv.Dev, Position = new Point2(x, y) };

        public void Add(params FolioEntity[] es)
        {
            using var tx = Doc.Begin("init");
            foreach (var e in es) tx.Add(e);
            tx.Commit();
        }

        /// <summary>Partition des potentiels, la 2e partie du fil coupé (<paramref name="second"/>) ramenée sur le fil d'origine.</summary>
        public List<HashSet<string>> Sets(EntityId? cut = null, EntityId? second = null) =>
            Potentials.Result.Potentials.Select(p => p.Members.Select(m => second is { } s && m == new NodeRef(s) ? new NodeRef(cut!.Value).ToString() : m.ToString()).ToHashSet()).ToList();
    }

    [Fact]
    public void Gap_break_clears_number_and_lock_on_every_wire_of_the_potential_that_no_longer_holds_the_first_part()
    {
        var t = new BreakEnv();
        var a = t.W((0, 0), (0, 50));
        var b = t.W((0, 50), (50, 50));
        t.Add(a, b);
        t.Wires.SetManualNumber(a.Id, "7").Ok.Should().BeTrue();
        int steps = t.Doc.UndoHistory.Count;
        var r = t.Wires.Break(a.Id, new Point2(0, 20), withGap: true);
        r.Ok.Should().BeTrue();
        t.Doc.UndoHistory.Should().HaveCount(steps + 1, "une seule étape d'annulation");
        t.Doc.Get<Wire>(a.Id)!.Should().Match<Wire>(w => w.Number == "7" && w.NumberLocked);
        t.Doc.Get<Wire>(b.Id)!.Should().Match<Wire>(w => w.Number == null && !w.NumberLocked);
        t.Doc.Get<Wire>(r.Created!.Value)!.Should().Match<Wire>(w => w.Number == null && !w.NumberLocked);
        LammeCAD.Domain.Tagging.WireNumbering.Plan(t.Doc.Entities, t.Potentials.Result).Issues.Should().BeEmpty();
        t.Doc.Undo();
        t.Doc.Get<Wire>(b.Id)!.Should().Match<Wire>(w => w.Number == "7" && w.NumberLocked);
    }

    [Theory]
    [InlineData(50, false)]     // point de coupure sur le croisement
    [InlineData(45, true)]      // extrémité créée par l'écart (45 + 5) sur le croisement
    public void Break_on_an_unconnected_crossing_is_refused_and_keeps_the_partition(double x, bool gap)
    {
        var t = new BreakEnv();
        var a = t.W((0, 0), (100, 0));
        var b = t.W((50, -50), (50, 50));
        t.Add(a, b);
        var partition = t.Sets();
        partition.Should().HaveCount(2);
        int steps = t.Doc.UndoHistory.Count, rev = t.Doc.Revision;
        var r = t.Wires.Break(a.Id, new Point2(x, 0), gap);
        r.Ok.Should().BeFalse();
        r.Message.Should().Be(Text.Get("p12.l2.break.contact"));
        (t.Doc.UndoHistory.Count, t.Doc.Revision).Should().Be((steps, rev));
        t.Sets().Should().BeEquivalentTo(partition);
    }

    [Fact]
    public void Break_on_a_pin_the_wire_passes_over_is_refused_and_keeps_the_partition()
    {
        var t = new BreakEnv();
        var s = t.Dev(50, 5);                          // broche 1 en (50 ; 0), sous le fil, non reliée
        var a = t.W((0, 0), (100, 0));
        t.Add(s, a);
        var partition = t.Sets();
        t.Potentials.Result.OfWire(a.Id)!.Members.Should().ContainSingle();
        int steps = t.Doc.UndoHistory.Count;
        var r = t.Wires.Break(a.Id, new Point2(50, 0), withGap: false);
        r.Ok.Should().BeFalse();
        r.Message.Should().Be(Text.Get("p12.l2.break.contact"));
        t.Doc.UndoHistory.Should().HaveCount(steps);
        t.Sets().Should().BeEquivalentTo(partition);
    }

    /// <summary>
    /// Coupure aléatoire d'un fil horizontal près d'un fil vertical (croisement, té ou disjoint) et d'une broche : soit refus sans
    /// <c>ChangeSet</c>, soit aucune fusion de potentiels (sans écart : partition identique, la 2e partie comptée comme le fil d'origine ;
    /// avec écart : chaque potentiel après est inclus dans un potentiel avant, ceux qui ne contenaient pas le fil sont inchangés).
    /// </summary>
    [Property(MaxTest = 200)]
    public void Break_never_merges_potentials(byte cross, byte mode, byte pin, byte cut, bool gap)
    {
        var t = new BreakEnv();
        var a = t.W((0, 0), (100, 0));
        double bx = 10 + (cross % 81), px = 10 + (pin % 81), cx = 5 + (cut % 91);
        var b = (mode % 3) switch
        {
            0 => t.W((bx, -50), (bx, 50)),          // croisement sans jonction
            1 => t.W((bx, 0), (bx, 50)),            // té : relié
            _ => t.W((bx, -50), (bx, -10)),         // disjoint
        };
        t.Add(a, b, t.Dev(px, 5));
        var before = t.Sets();
        int steps = t.Doc.UndoHistory.Count;
        var r = t.Wires.Break(a.Id, new Point2(cx, 0), gap);
        if (!r.Ok)
        {
            t.Doc.UndoHistory.Should().HaveCount(steps);
            t.Sets().Should().BeEquivalentTo(before);
            return;
        }
        var after = t.Sets(a.Id, r.Created);
        var cutKey = new NodeRef(a.Id).ToString();
        if (!gap) after.Should().BeEquivalentTo(before);
        else
        {
            after.Should().OnlyContain(p => before.Any(q => p.IsSubsetOf(q)));
            foreach (var q in before.Where(q => !q.Contains(cutKey))) after.Should().ContainEquivalentOf(q);
        }
    }

    // ---------- couleur ----------

    [Fact]
    public void Color_assign_on_wires_or_whole_potential_with_green_yellow_warning()
    {
        var t = new WireEnv();
        var r = t.Wires.AssignColor(new[] { t.W10.Id }, "bu", wholePotential: false);
        (r.Ok, r.Changed).Should().Be((true, 1));
        t.Doc.Get<Wire>(t.W10.Id)!.Color.Should().Be("BU");
        t.Doc.Get<Wire>(t.W11.Id)!.Color.Should().Be("");
        t.Doc.UndoName.Should().Be(Text.Get("p12.tx.wire.color"));
        t.Wires.AssignColor(new[] { t.W10.Id }, "gn/ye", wholePotential: true).Should().Match<WireOpResult>(x => x.Ok && x.Changed == 2 && x.Warnings.Count == 1);
        t.Wires.AssignColor(new[] { t.W13.Id }, "GNYE", false).Warnings.Should().BeEmpty();
        int steps = t.Doc.UndoHistory.Count;
        t.Wires.AssignColor(new[] { t.W10.Id }, "purple", false).Ok.Should().BeFalse();
        t.Wires.AssignColor(Array.Empty<EntityId>(), "BK", false).Ok.Should().BeFalse();
        t.Doc.UndoHistory.Should().HaveCount(steps);
    }

    [Fact]
    public void Invalid_wire_color_is_refused_by_the_document()
    {
        var t = new WireEnv();
        var act = () =>
        {
            using var tx = t.Doc.Begin("x");
            tx.Update(t.Doc.Get<Wire>(t.W10.Id)! with { Color = "purple" });
            tx.Commit();
        };
        act.Should().Throw<ArgumentException>();
        var bad = t.Doc.Entities.Select(e => e is Wire w && w.Id == t.W10.Id ? w with { Color = "zz" } : e).ToList();
        var load = () => ProjectDocument.ValidateWhole(bad);
        load.Should().Throw<InvalidDataException>();
    }

    // ---------- tracé ----------

    [Fact]
    public void Trace_lists_the_potential_members_without_transaction()
    {
        var t = new WireEnv();
        int rev = t.Doc.Revision;
        var trace = t.Wires.Trace(t.W11.Id)!;
        trace.Wires.Should().BeEquivalentTo(new[] { t.W10.Id, t.W11.Id });
        trace.Pins.Should().HaveCount(2);
        t.Doc.Revision.Should().Be(rev);
        t.Wires.Trace(EntityId.New()).Should().BeNull();
    }

    // ---------- longueur ----------

    [Fact]
    public void End_reserve_is_a_project_setting_in_one_step()
    {
        var t = new WireEnv();
        t.Wires.EndReserve.Should().Be(150);
        t.Wires.SetEndReserve(200).Should().BeTrue();
        t.Wires.EndReserve.Should().Be(200);
        t.Doc.UndoName.Should().Be(Text.Get("p12.tx.wire.reserve"));
        t.Wires.SetEndReserve(200).Should().BeFalse();
        var act = () => t.Wires.SetEndReserve(-1);
        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    // ---------- composants (ClipEnv : K1 = bobine + 2 contacts) ----------

    private static (ClipEnv T, ComponentPropertiesService Svc, SymbolInstance C3) Components()
    {
        var t = new ClipEnv();
        var k2 = new Component { Id = EntityId.New(), Tag = "K2" };
        var c3 = new SymbolInstance { Id = EntityId.New(), FolioId = t.Folio, SymbolKey = RealSymbols.ContactNo, Position = new Point2(200, 50), ComponentId = k2.Id, Tag = "K2" };
        using (var tx = t.Doc.Begin("k2"))
        {
            tx.Add(k2);
            tx.Add(c3);
            tx.Commit();
        }
        return (t, new ComponentPropertiesService(t.Doc, t.Catalog, t.Tagging), c3);
    }

    [Fact]
    public void Tag_assign_attaches_a_contact_to_K1_cross_references_include_it_and_undo_restores_the_old_component()
    {
        var (t, _, c3) = Components();
        var k2 = c3.ComponentId!.Value;
        var before = t.Snapshot();
        t.Tagging.AssignToComponent(new[] { c3.Id }, "K1").Id.Should().Be(t.K1.Id);
        t.Doc.Get<SymbolInstance>(c3.Id)!.ComponentId.Should().Be(t.K1.Id);
        t.Doc.Contains(k2).Should().BeFalse("composant orphelin supprimé dans la même transaction");
        CrossReferenceEngine.Build(t.Doc.Entities, t.Catalog).Coils.Single(c => c.Tag == "K1").Contacts.Select(c => c.Symbol).Should().Contain(c3.Id);
        t.Doc.Undo();
        t.Snapshot().Should().Equal(before);
        t.Doc.Get<Component>(k2).Should().NotBeNull();
    }

    [Fact]
    public void Tag_assign_keeps_an_emptied_component_that_a_layout_item_targets()
    {
        var (t, _, c3) = Components();
        var k2 = c3.ComponentId!.Value;
        var enc = new Enclosure { Id = EntityId.New(), Width = 600, Height = 800, Depth = 250, PlateWidth = 500, PlateHeight = 700 };
        var item = new LayoutItem { Id = EntityId.New(), EnclosureId = enc.Id, Kind = LayoutItemKind.Device, Target = k2 };
        using (var tx = t.Doc.Begin("implantation"))
        {
            tx.Add(enc);
            tx.Add(item);
            tx.Commit();
        }
        t.Tagging.AssignToComponent(new[] { c3.Id }, "K1");
        t.Doc.Contains(k2).Should().BeTrue("visé par un élément d'implantation : aucune cible pendante");
    }

    [Fact]
    public void Tag_assign_refuses_a_locked_device_and_an_invalid_tag_without_changeset()
    {
        var (t, _, c3) = Components();
        int steps = t.Doc.UndoHistory.Count;
        t.Tagging.Invoking(s => s.AssignToComponent(new[] { c3.Id }, new string('K', TaggingService.MaxTagLength + 1))).Should().Throw<ArgumentException>();
        t.Tagging.Invoking(s => s.AssignToComponent(new[] { c3.Id }, "K\u00011")).Should().Throw<ArgumentException>();
        t.Doc.UndoHistory.Should().HaveCount(steps);
        t.Tagging.SetLocked(new[] { c3.Id }, true);
        steps = t.Doc.UndoHistory.Count;
        t.Tagging.Invoking(s => s.AssignToComponent(new[] { c3.Id }, "K1")).Should().Throw<InvalidOperationException>().WithMessage("*K2*");
        t.Doc.UndoHistory.Should().HaveCount(steps);
        t.Doc.Get<SymbolInstance>(c3.Id)!.ComponentId.Should().Be(c3.ComponentId);
    }

    [Fact]
    public void Properties_read_mixed_values_and_write_only_changed_fields_in_one_step()
    {
        var (t, svc, c3) = Components();
        var mixed = svc.Read(new[] { t.Coil.Id, c3.Id });
        mixed.Tag.Should().BeNull();
        mixed.Function.Should().Be("");
        var before = t.Snapshot();
        svc.Apply(new[] { t.Coil.Id, c3.Id }, ComponentProperties.Unchanged with { Function = "P1", Location = "CAB1", FunctionCode = "FC" });
        t.Doc.UndoName.Should().Be(Text.Get("p12.tx.component.properties"));
        t.Doc.UndoHistory.Last().Name.Should().Be(Text.Get("p12.tx.component.properties"));
        var k1 = t.Doc.Get<Component>(t.K1.Id)!;
        (k1.Attributes["function"], k1.Attributes["location"], k1.FunctionCode, k1.Tag).Should().Be(("P1", "CAB1", "FC", "K1"));
        svc.Read(new[] { t.Coil.Id, c3.Id }).Function.Should().Be("P1");
        t.Doc.Undo();
        t.Snapshot().Should().Equal(before);
        svc.Apply(new[] { t.C1.Id }, ComponentProperties.Unchanged with { Tag = "K9" });
        t.Doc.Get<Component>(t.K1.Id)!.Tag.Should().Be("K9");
        t.Doc.All<SymbolInstance>().Where(s => s.ComponentId == t.K1.Id).Should().OnlyContain(s => s.Tag == "K9");
    }

    [Fact]
    public void Properties_refusals_leave_no_changeset()
    {
        var (t, svc, c3) = Components();
        int steps = t.Doc.UndoHistory.Count;
        var taken = () => svc.Apply(new[] { t.Coil.Id }, ComponentProperties.Unchanged with { Tag = "K2", Function = "P1" });
        taken.Should().Throw<InvalidOperationException>();
        var multi = () => svc.Apply(new[] { t.Coil.Id, c3.Id }, ComponentProperties.Unchanged with { Tag = "K7" });
        multi.Should().Throw<InvalidOperationException>();
        var control = () => svc.Apply(new[] { t.Coil.Id }, ComponentProperties.Unchanged with { Location = "a\u0002" });
        control.Should().Throw<ArgumentException>();
        var badArticle = () => svc.Apply(new[] { t.Coil.Id }, ComponentProperties.Unchanged with { Article = "A;;;;" + new string('x', 2000) });
        badArticle.Should().Throw<Exception>();
        t.Doc.UndoHistory.Should().HaveCount(steps);
        t.Doc.Get<Component>(t.K1.Id)!.Attributes.ContainsKey("function").Should().BeFalse();
        svc.Apply(new[] { t.Coil.Id }, ComponentProperties.Unchanged).Should().BeEmpty();
        t.Doc.UndoHistory.Should().HaveCount(steps);
    }

    private static KeyValuePair<string, string> Kv(string k, string v) => new(k, v);

    [Fact]
    public void Attributes_grid_writes_component_and_symbol_in_one_step_and_keeps_reserved_keys()
    {
        var (t, svc, _) = Components();
        t.Tagging.SetAspect(t.Coil.Id, "function", "P1");
        var sheet = svc.ReadAttributes(t.Coil.Id);
        sheet.Component.Should().Be(t.K1.Id);
        sheet.ComponentRows.Should().BeEmpty("la fonction est une clé réservée");
        int n = svc.ApplyAttributes(t.Coil.Id, new[] { Kv("maker", "ACME"), Kv("note", "") }, new[] { Kv("color", "red") });
        n.Should().Be(2);
        t.Doc.UndoName.Should().Be(Text.Get("p12.tx.component.attributes"));
        t.Doc.Get<Component>(t.K1.Id)!.Attributes.Should().BeEquivalentTo(ValueMap.Empty.With("function", "P1").With("maker", "ACME"));
        t.Doc.Get<SymbolInstance>(t.Coil.Id)!.Attributes["color"].Should().Be("red");
        int steps = t.Doc.UndoHistory.Count;
        var reserved = () => svc.ApplyAttributes(t.Coil.Id, null, new[] { Kv("Location", "+X") });
        reserved.Should().Throw<ArgumentException>();
        var dup = () => svc.ApplyAttributes(t.Coil.Id, new[] { Kv("a", "1"), Kv("a", "2") }, Array.Empty<KeyValuePair<string, string>>());
        dup.Should().Throw<ArgumentException>();
        t.Doc.UndoHistory.Should().HaveCount(steps);
        svc.ApplyAttributes(t.Coil.Id, null, new[] { Kv("color", "red") }).Should().Be(0);
    }

    // ---------- câble ----------

    [Fact]
    public void Cable_properties_are_validated_then_written_in_one_step()
    {
        var t = new WireEnv();
        var cables = new CableService(t.Doc, t.Catalog, t.Potentials);
        var w1 = cables.Create(new CableSpec("W1", 3, 1.5, true));
        var w2 = cables.Create(new CableSpec("W2", 2, 1.5, false));
        cables.AssignWires(w1.Id, new[] { t.W10.Id, t.W11.Id });
        var strip = new TerminalStrip { Id = EntityId.New(), Tag = "X1" };
        using (var tx = t.Doc.Begin("x1")) { tx.Add(strip); tx.Commit(); }
        var ok = CableProperties.Of(t.Doc.Get<Cable>(w1.Id)!) with { Reference = "REF", Type = "H07RN-F", CrossSection = 2.5, Length = 12.5, From = strip.Id };
        var issues = cables.UpdateProperties(w1.Id, ok);
        t.Doc.UndoName.Should().Be(Text.Get("p12.tx.cable.properties"));
        var c = t.Doc.Get<Cable>(w1.Id)!;
        (c.Reference, c.Type, c.CrossSection, c.Length, c.From).Should().Be(("REF", "H07RN-F", 2.5, 12.5, strip.Id));
        issues.Should().Contain(i => i.Subject == w1.Id);
        int steps = t.Doc.UndoHistory.Count;
        foreach (var bad in new[]
        {
            ok with { Tag = "W2" }, ok with { Tag = " " }, ok with { CoreCount = 1 }, ok with { CoreCount = 0 }, ok with { CrossSection = 0 },
            ok with { CrossSection = double.NaN }, ok with { Length = -1 }, ok with { Length = double.PositiveInfinity }, ok with { To = t.W12.Id },
            ok with { Type = "a\nb" },
        })
        {
            var act = () => cables.UpdateProperties(w1.Id, bad);
            act.Should().Throw<Exception>().Which.Should().Match<Exception>(e => e is ArgumentException || e is InvalidOperationException);
        }
        t.Doc.UndoHistory.Should().HaveCount(steps);
        cables.UpdateProperties(w1.Id, ok with { CoreCount = 2 }).Should().NotBeNull("2 âmes affectées : nombre d'âmes 2 admis");
        _ = w2;
    }
}
