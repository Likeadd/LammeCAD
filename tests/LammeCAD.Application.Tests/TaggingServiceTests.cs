using FluentAssertions;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Potentials;
using LammeCAD.Application.Scene;
using LammeCAD.Application.Tagging;
using LammeCAD.Application.Tools;
using LammeCAD.Domain;
using LammeCAD.Domain.CrossRef;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Symbols;
using LammeCAD.Domain.Tagging;
using LammeCAD.TestSupport;
using Xunit;

namespace LammeCAD.Application.Tests;

/// <summary>Document + vrais symboles IEC + services de repérage.</summary>
internal sealed class TagEnv : IDisposable
{
    public ProjectDocument Doc = ProjectDocument.CreateNew("P4");
    public InMemorySymbolCatalog Catalog = RealSymbols.Catalog();
    public PotentialService Potentials;
    public TaggingService Tagging;
    public EntityId Folio1;

    public TagEnv()
    {
        Folio1 = Doc.Folios.First().Id;
        Potentials = new PotentialService(Doc, Catalog);
        Tagging = new TaggingService(Doc, Catalog, Potentials);
    }

    public void Dispose() => Potentials.Dispose();

    public EntityId AddFolio(int number)
    {
        var f = new Folio { Id = EntityId.New(), Name = $"Folio {number}", Number = number };
        using var tx = Doc.Begin("folio");
        tx.Add(f);
        tx.Commit();
        return f.Id;
    }

    public SymbolInstance Sym(string key, double x, double y, EntityId? folio = null, string tag = "")
    {
        var s = new SymbolInstance { Id = EntityId.New(), FolioId = folio ?? Folio1, SymbolKey = key, Position = new Point2(x, y), Tag = tag };
        using var tx = Doc.Begin("sym");
        tx.Add(s);
        tx.Commit();
        return s;
    }

    public Wire Wire(params (double X, double Y)[] pts)
    {
        var w = new Wire { Id = EntityId.New(), FolioId = Folio1, Points = new ValueList<Point2>(pts.Select(p => new Point2(p.X, p.Y))) };
        using var tx = Doc.Begin("wire");
        tx.Add(w);
        tx.Commit();
        return w;
    }

    public string Tag(EntityId id) => Doc.Get<SymbolInstance>(id)!.Tag;
    public Dictionary<EntityId, Entity> Snapshot() => Doc.Entities.ToDictionary(e => e.Id);
}

public class TaggingServiceTests
{
    [Fact]
    public void AutoTag_applies_the_plan_in_one_transaction_and_undo_redo_restore_everything()
    {
        using var t = new TagEnv();
        var a = t.Sym(RealSymbols.Coil, 50, 100);
        var b = t.Sym(RealSymbols.Coil, 150, 100);
        var c = t.Sym(RealSymbols.Coil, 250, 100);
        int steps = t.Doc.UndoHistory.Count;
        var before = t.Snapshot();

        t.Tagging.AutoTag(renumberExisting: true).Should().Be(3);

        t.Doc.UndoHistory.Count.Should().Be(steps + 1, "un plan = une étape d'annulation");
        new[] { a, b, c }.Select(s => t.Tag(s.Id)).Should().Equal("K1", "K2", "K3");
        var after = t.Snapshot();
        t.Doc.Undo();
        t.Snapshot().Should().BeEquivalentTo(before);
        t.Doc.Redo();
        t.Snapshot().Should().BeEquivalentTo(after);
        t.Tagging.AutoTag(true).Should().Be(0, "idempotent : replanifier ne change rien");
    }

    [Fact]
    public void Non_destructive_mode_keeps_existing_tags_and_numbers_the_others_around_them()
    {
        using var t = new TagEnv();
        var a = t.Sym(RealSymbols.Coil, 50, 100, tag: "KM1");
        var b = t.Sym(RealSymbols.Coil, 150, 100);
        t.Tagging.AutoTag(false);
        t.Tag(a.Id).Should().Be("KM1");
        t.Tag(b.Id).Should().Be("K1");
    }

    [Fact]
    public void Selection_tagging_leaves_other_equipment_frozen_even_when_renumbering()
    {
        using var t = new TagEnv();
        var a = t.Sym(RealSymbols.Coil, 50, 100, tag: "K7");
        var b = t.Sym(RealSymbols.Coil, 150, 100);
        var c = t.Sym(RealSymbols.Coil, 250, 100);
        t.Tagging.AutoTag(true, new[] { b.Id }).Should().Be(1);
        t.Tag(a.Id).Should().Be("K7");
        t.Tag(b.Id).Should().Be("K1");
        t.Tag(c.Id).Should().BeEmpty();
        t.Tagging.AutoTag(true, new[] { c.Id });
        t.Tag(c.Id).Should().Be("K2");
    }

    [Fact]
    public void Insertion_tool_tags_the_new_symbol_in_the_same_undo_step_without_renumbering_others()
    {
        var t = new TagEnv();
        using var _ = t;
        t.Sym(RealSymbols.Coil, 300, 200);                       // symbole libre déjà présent : ne doit pas être repéré
        var index = new SceneIndex(t.Doc, t.Catalog);
        var ctx = new ToolContext(t.Doc, new Selection(), index, new Snapper(t.Doc, index), t.Folio1) { Tagging = t.Tagging };
        var tool = new InsertSymbolTool(ctx, RealSymbols.Coil);
        int steps = t.Doc.UndoHistory.Count;

        NoCtx.Click(tool, 50, 100);
        NoCtx.Click(tool, 150, 100);

        t.Doc.UndoHistory.Count.Should().Be(steps + 2, "insertion + repérage = une seule étape par symbole");
        var placed = t.Doc.All<SymbolInstance>().Where(s => s.Position.X is 50 or 150).OrderBy(s => s.Position.X).ToList();
        placed.Select(s => s.Tag).Should().Equal("K1", "K2");
        t.Doc.All<SymbolInstance>().Single(s => s.Position.X == 300).Tag.Should().BeEmpty();
        t.Doc.Undo();
        t.Doc.All<SymbolInstance>().Count(s => s.Position.X == 150).Should().Be(0);
        t.Doc.All<SymbolInstance>().Single(s => s.Position.X == 50).Tag.Should().Be("K1");
    }

    [Fact]
    public void AssignToComponent_creates_the_component_moves_symbols_and_drops_emptied_ones()
    {
        using var t = new TagEnv();
        var coil = t.Sym(RealSymbols.Coil, 50, 100);
        var no = t.Sym(RealSymbols.ContactNo, 150, 100, t.AddFolio(2));
        var comp = t.Tagging.AssignToComponent(new[] { coil.Id, no.Id }, " KM1 ");
        comp.Tag.Should().Be("KM1");
        t.Doc.SymbolsOf(comp.Id).Select(s => s.Id).Should().BeEquivalentTo(new[] { coil.Id, no.Id });
        t.Tag(no.Id).Should().Be("KM1");
        t.Doc.UndoName.Should().Be("Rattacher au composant");

        var other = t.Tagging.AssignToComponent(new[] { no.Id }, "KM2");
        t.Doc.Get<Component>(comp.Id).Should().NotBeNull("la bobine y est encore");
        t.Tagging.AssignToComponent(new[] { coil.Id }, "KM2").Id.Should().Be(other.Id, "même repère : même composant");
        t.Doc.Contains(comp.Id).Should().BeFalse("composant vidé supprimé");
        t.Tagging.Invoking(s => s.AssignToComponent(new[] { coil.Id }, "  ")).Should().Throw<ArgumentException>();
        t.Tagging.Invoking(s => s.AssignToComponent(new[] { EntityId.New() }, "X")).Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void Rename_propagates_to_every_representation_and_refuses_a_taken_tag()
    {
        using var t = new TagEnv();
        var coil = t.Sym(RealSymbols.Coil, 50, 100);
        var no = t.Sym(RealSymbols.ContactNo, 150, 100, t.AddFolio(2));
        var comp = t.Tagging.AssignToComponent(new[] { coil.Id, no.Id }, "KM1");
        t.Sym(RealSymbols.Coil, 250, 100, tag: "KM9");
        int steps = t.Doc.UndoHistory.Count;

        t.Tagging.RenameComponent(no.Id, "KM5");

        t.Doc.UndoHistory.Count.Should().Be(steps + 1);
        t.Doc.Get<Component>(comp.Id)!.Tag.Should().Be("KM5");
        t.Tag(coil.Id).Should().Be("KM5");
        t.Tag(no.Id).Should().Be("KM5");
        t.Tagging.Invoking(s => s.RenameComponent(coil.Id, "KM9")).Should().Throw<InvalidOperationException>().WithMessage("*KM9*");
        t.Tagging.Invoking(s => s.RenameComponent(coil.Id, "")).Should().Throw<ArgumentException>();
        t.Doc.Undo();
        t.Tag(coil.Id).Should().Be("KM1");
    }

    [Fact]
    public void Lock_protects_from_auto_tag_and_clear_and_unlock_releases()
    {
        using var t = new TagEnv();
        var a = t.Sym(RealSymbols.Coil, 50, 100, tag: "K5");
        var b = t.Sym(RealSymbols.Coil, 150, 100, tag: "K5x");
        t.Tagging.SetLocked(new[] { a.Id }, true).Should().Be(1);
        t.Tagging.AutoTag(true);
        t.Tag(a.Id).Should().Be("K5");
        t.Tag(b.Id).Should().Be("K1");
        t.Tagging.ClearTags(new[] { a.Id, b.Id }).Should().Be(1, "le verrouillé n'est pas effacé");
        t.Tag(a.Id).Should().Be("K5");
        t.Tag(b.Id).Should().BeEmpty();
        t.Tagging.SetLocked(new[] { a.Id }, false);
        t.Tagging.ClearTags(new[] { a.Id }).Should().Be(1);
        t.Tag(a.Id).Should().BeEmpty();
    }

    [Fact]
    public void Settings_are_validated_before_writing_and_drive_the_scheme_and_aspects()
    {
        using var t = new TagEnv();
        var coil = t.Sym(RealSymbols.Coil, 50, 100);
        int steps = t.Doc.UndoHistory.Count;
        t.Tagging.Invoking(s => s.UpdateSettings(new[] { KeyValuePair.Create<string, string?>("tag.scheme", "bogus") })).Should().Throw<FormatException>().WithMessage("*tag.scheme*");
        t.Doc.UndoHistory.Count.Should().Be(steps, "rien n'est écrit");

        t.Tagging.UpdateSettings(new[] { KeyValuePair.Create<string, string?>("tag.scheme", "iec81346"), KeyValuePair.Create<string, string?>("tag.function", "A1") });
        t.Tagging.AutoTag(true);
        t.Tag(coil.Id).Should().Be("=A1-K1");
        t.Tagging.SetAspect(coil.Id, TagEngine.LocationAttribute, "L2");
        t.Tagging.AutoTag(true);
        t.Tag(coil.Id).Should().Be("=A1+L2-K1");
        t.Tagging.UpdateSettings(new[] { KeyValuePair.Create<string, string?>("tag.scheme", null) });
        t.Doc.Info!.Settings.ContainsKey("tag.scheme").Should().BeFalse();
    }

    [Fact]
    public void Wire_numbering_gives_one_number_per_potential_and_is_idempotent()
    {
        using var t = new TagEnv();
        var w1 = t.Wire((50, 90), (50, 60), (200, 60));
        var w2 = t.Wire((200, 60), (250, 60));          // même potentiel que w1 (extrémités confondues)
        var w3 = t.Wire((50, 140), (200, 140));
        int steps = t.Doc.UndoHistory.Count;

        t.Tagging.AutoNumberWires(true).Should().Be(3);

        t.Doc.UndoHistory.Count.Should().Be(steps + 1);
        string N(Wire w) => t.Doc.Get<Wire>(w.Id)!.Number!;
        N(w1).Should().Be(N(w2));
        N(w1).Should().NotBe(N(w3));
        t.Potentials.Result.OfWire(w1.Id).Should().BeSameAs(t.Potentials.Result.OfWire(w2.Id));
        t.Tagging.AutoNumberWires(true).Should().Be(0);
        t.Doc.Undo();
        t.Doc.Get<Wire>(w1.Id)!.Number.Should().BeNullOrEmpty();
    }
}

public class CrossReferenceServiceTests
{
    private sealed class ManualContext : SynchronizationContext
    {
        private readonly Queue<(SendOrPostCallback Cb, object? State)> _q = new();
        public override void Post(SendOrPostCallback d, object? state) { lock (_q) _q.Enqueue((d, state)); }
        public int Pump()
        {
            int n = 0;
            while (true)
            {
                (SendOrPostCallback Cb, object? State) item;
                lock (_q) { if (_q.Count == 0) return n; item = _q.Dequeue(); }
                item.Cb(item.State); n++;
            }
        }
    }

    [Fact]
    public void Current_follows_modifications_undo_and_redo()
    {
        using var t = new TagEnv();
        using var svc = new CrossReferenceService(t.Doc, t.Catalog, t.Potentials, TimeSpan.Zero);
        var coil = t.Sym(RealSymbols.Coil, 50, 100, tag: "KM1");
        svc.Current.ForTag("KM1")!.Contacts.Should().BeEmpty();

        var no = t.Sym(RealSymbols.ContactNo, 150, 100, t.AddFolio(2), "KM1");
        var entry = svc.Current.ForTag("KM1")!;
        entry.Contacts.Select(c => CrossRefText.Contact(c)).Should().Equal("13-14 /2.7");
        CrossRefText.Location(svc.Current.ForSymbol(no.Id)!.Location).Should().Be("/1.2");

        using (var tx = t.Doc.Begin("move")) { tx.Update(t.Doc.Get<SymbolInstance>(no.Id)! with { Position = new Point2(300, 100) }); tx.Commit(); }
        CrossRefText.Contact(svc.Current.ForTag("KM1")!.Contacts.Single()).Should().Be("13-14 /2.15");
        t.Doc.Undo();
        CrossRefText.Contact(svc.Current.ForTag("KM1")!.Contacts.Single()).Should().Be("13-14 /2.7");
        t.Doc.Undo();
        svc.Current.ForTag("KM1")!.Contacts.Should().BeEmpty();
        t.Doc.Redo();
        svc.Devices.DeviceOf(no.Id)!.Tag.Should().Be("KM1");
        coil.Should().NotBeNull();
    }

    [Fact]
    public void Debounce_coalesces_a_burst_into_one_recompute_on_the_captured_context()
    {
        using var t = new TagEnv();
        var ctx = new ManualContext();
        using var svc = new CrossReferenceService(t.Doc, t.Catalog, t.Potentials, TimeSpan.FromMilliseconds(40), ctx);
        int updates = 0;
        svc.Updated += (_, _) => updates++;
        for (int i = 0; i < 6; i++) t.Sym(RealSymbols.Coil, 20 + (i * 30), 100, tag: $"K{i + 1}");

        svc.IsStale.Should().BeTrue();
        svc.Current.Coils.Should().BeEmpty("rien n'est recalculé avant la fin du délai");
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (ctx.Pump() == 0 && sw.Elapsed < TimeSpan.FromSeconds(30)) Thread.Sleep(10);

        updates.Should().Be(1);
        svc.IsStale.Should().BeFalse();
        svc.Current.Coils.Should().HaveCount(6);
        svc.Flush();
        updates.Should().Be(1, "Flush sans changement ne recalcule pas");
    }

    [Fact]
    public void Load_and_catalog_change_recompute_immediately_and_dispose_detaches()
    {
        using var t = new TagEnv();
        var svc = new CrossReferenceService(t.Doc, t.Catalog, t.Potentials, TimeSpan.FromHours(1), new ManualContext());
        var f = new Folio { Id = EntityId.New(), Name = "L", Number = 4 };
        var s = new SymbolInstance { Id = EntityId.New(), FolioId = f.Id, SymbolKey = RealSymbols.Coil, Tag = "KL" };
        t.Doc.Load(new Entity[] { new ProjectInfo { Id = EntityId.New() }, f, s });
        svc.Current.ForTag("KL").Should().NotBeNull("un chargement est traité sans attendre");
        svc.Dispose();
        var before = svc.Current;
        using (var tx = t.Doc.Begin("x")) { tx.Add(new SymbolInstance { Id = EntityId.New(), FolioId = f.Id, SymbolKey = RealSymbols.Coil, Tag = "KZ" }); tx.Commit(); }
        svc.Current.Should().BeSameAs(before);
    }

    [Fact]
    public void Off_page_references_expose_the_opposite_ends()
    {
        using var t = new TagEnv();
        var f2 = t.AddFolio(2);
        var attrs = ValueMap.Empty.With("label", "L1A");
        var outSym = new SymbolInstance { Id = EntityId.New(), FolioId = t.Folio1, SymbolKey = RealSymbols.OffPageOut, Position = new Point2(60, 60), Attributes = attrs };
        using (var tx = t.Doc.Begin("o")) { tx.Add(outSym); tx.Commit(); }
        using var svc = new CrossReferenceService(t.Doc, t.Catalog, t.Potentials, TimeSpan.Zero);
        svc.Current.OppositeEnds(outSym.Id).Should().BeEmpty("renvoi sans correspondant");
        var inSym = new SymbolInstance { Id = EntityId.New(), FolioId = f2, SymbolKey = RealSymbols.OffPageIn, Position = new Point2(130, 90), Attributes = attrs };
        using (var tx = t.Doc.Begin("i")) { tx.Add(inSym); tx.Commit(); }
        CrossRefText.Ends(svc.Current.OppositeEnds(outSym.Id)).Should().Be("/2.6");
        CrossRefText.Ends(svc.Current.OppositeEnds(inSym.Id)).Should().Be("/1.3");
        svc.Current.ForLabel("L1A")!.Sources.Should().ContainSingle();
    }
}

/// <summary>Clic complet (déplacement, appui, relâchement) sur un outil.</summary>
internal static class NoCtx
{
    public static void Click(Tool tool, double x, double y)
    {
        var p = new PointerInfo(new Point2(x, y));
        tool.PointerMove(p); tool.PointerDown(p); tool.PointerUp(p);
    }
}
