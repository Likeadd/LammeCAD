using System.Text;
using FluentAssertions;
using FsCheck;
using FsCheck.Xunit;
using LammeCAD.Application.Clipboard;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Scene;
using LammeCAD.Application.Tagging;
using LammeCAD.Application.Tools;
using LammeCAD.Domain;
using LammeCAD.Domain.Clipboard;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Symbols;
using LammeCAD.TestSupport;
using Xunit;

namespace LammeCAD.Application.Tests;

/// <summary>Presse-papiers en mémoire ; <see cref="Fails"/> simule un presse-papiers Windows occupé.</summary>
internal sealed class MemClipboard : IClipboardPort
{
    public byte[]? Data { get; set; }
    public string? Text { get; private set; }
    public bool Fails { get; set; }
    public bool Write(byte[] fragment, string text)
    {
        if (Fails) return false;
        Data = fragment; Text = text;
        return true;
    }
    public byte[]? Read() => Data;
}

/// <summary>Projet de test : K1 = bobine + 2 contacts NO (composant), un fil sur A2 de la bobine, un texte.</summary>
internal sealed class ClipEnv
{
    public ProjectDocument Doc { get; } = ProjectDocument.CreateNew("P");
    public InMemorySymbolCatalog Catalog { get; }
    public EntityId Folio { get; }
    public TaggingService Tagging { get; }
    public MemClipboard Port { get; } = new();
    public ClipboardService Clip { get; }
    public SceneIndex Index { get; }
    public Component K1 { get; }
    public SymbolInstance Coil { get; }
    public SymbolInstance C1 { get; }
    public SymbolInstance C2 { get; }
    public Wire W { get; }
    public TextItem Note { get; }

    public ClipEnv(InMemorySymbolCatalog? catalog = null)
    {
        Catalog = catalog ?? RealSymbols.Catalog();
        Folio = Doc.Folios.First().Id;
        Index = new SceneIndex(Doc, Catalog);
        Tagging = new TaggingService(Doc, Catalog);
        Clip = new ClipboardService(Doc, Catalog, Tagging, Port);
        K1 = new Component { Id = EntityId.New(), Tag = "K1" };
        Coil = Sym(RealSymbols.Coil, 50, 50);
        C1 = Sym(RealSymbols.ContactNo, 100, 50);
        C2 = Sym(RealSymbols.ContactNo, 150, 50);
        W = new Wire { Id = EntityId.New(), FolioId = Folio, Points = ValueList.Of(new Point2(50, 60), new Point2(50, 90)), Number = "3", NumberLocked = true };
        Note = new TextItem { Id = EntityId.New(), FolioId = Folio, Position = new Point2(20, 20), Text = "note" };
        using var tx = Doc.Begin("init");
        tx.Add(K1);
        foreach (var e in new Entity[] { Coil, C1, C2, W, Note }) tx.Add(e);
        tx.Commit();
    }

    private SymbolInstance Sym(string key, double x, double y) =>
        new() { Id = EntityId.New(), FolioId = Folio, SymbolKey = key, Position = new Point2(x, y), ComponentId = K1.Id, Tag = "K1" };

    public List<Entity> Snapshot() => Doc.Entities.OrderBy(e => e.Id.Value).ToList();

    public static HashSet<string> Partition(PotentialResult r) =>
        r.Potentials.Select(p => string.Join(",", p.Members.Select(m => m.ToString()).Order(StringComparer.Ordinal))).ToHashSet();
}

/// <summary>Spec P12 § 3.5 (A4-A6) et § 4 (couper, copier, coller, coller en place, dupliquer), invariants I1-I3.</summary>
public class ClipboardServiceTests
{
    [Fact]
    public void Copy_does_not_change_the_document_and_writes_fragment_and_text()
    {
        var t = new ClipEnv();
        int rev = t.Doc.Revision, undo = t.Doc.UndoHistory.Count;
        t.Clip.Copy(t.Folio, new[] { t.Coil.Id, t.Note.Id }).Should().BeNull();
        t.Doc.Revision.Should().Be(rev);
        t.Doc.UndoHistory.Should().HaveCount(undo);
        t.Port.Text.Should().Contain("K1").And.Contain("note");
        ClipboardCodec.TryDecode(t.Port.Data).IsOk.Should().BeTrue();
    }

    [Fact]
    public void A4_copy_coil_and_two_contacts_pastes_a_new_device_with_a_new_tag_and_undo_restores_exactly()
    {
        var t = new ClipEnv();
        var before = t.Snapshot();
        t.Clip.Copy(t.Folio, new[] { t.Coil.Id, t.C1.Id, t.C2.Id }).Should().BeNull();
        var f = t.Clip.Read().Value!;
        f.Should().BeSameAs(t.Clip.Internal);
        var r = t.Clip.Paste(f, t.Folio, new Vector2(0, 100), 0, false);
        r.Ok.Should().BeTrue(r.Message);
        t.Doc.UndoHistory.Should().HaveCount(2);
        t.Doc.UndoName.Should().Be("Coller");
        var comps = t.Doc.All<Component>().ToList();
        comps.Should().HaveCount(2);
        var fresh = comps.Single(c => c.Id != t.K1.Id);
        fresh.Tag.Should().NotBe("K1").And.NotBeEmpty();
        t.Doc.SymbolsOf(fresh.Id).Should().HaveCount(3).And.OnlyContain(s => s.Tag == fresh.Tag);
        t.Doc.Get<Component>(t.K1.Id).Should().Be(t.K1);
        t.Doc.SymbolsOf(t.K1.Id).Should().HaveCount(3);
        r.Renamed.Should().Equal(("K1", fresh.Tag));
        var after = t.Snapshot();
        t.Doc.Undo();
        t.Snapshot().Should().Equal(before);
        t.Doc.Redo();
        t.Snapshot().Should().Equal(after);
    }

    private static ClipboardFragment TwoDevices(EntityId folio, string tagA, string tagB)
    {
        var a = new Component { Id = EntityId.New(), Tag = tagA };
        var b = new Component { Id = EntityId.New(), Tag = tagB };
        var sa = new SymbolInstance { Id = EntityId.New(), FolioId = folio, SymbolKey = RealSymbols.Coil, Position = new Point2(200, 150), ComponentId = a.Id, Tag = tagA ?? "" };
        var sb = new SymbolInstance { Id = EntityId.New(), FolioId = folio, SymbolKey = RealSymbols.Coil, Position = new Point2(250, 150), ComponentId = b.Id, Tag = tagB ?? "" };
        return new ClipboardFragment(1, ValueList.Of<FolioEntity>(sa, sb), ValueList.Of(a, b), new Point2(200, 150), 5, "");
    }

    [Fact]
    public void Paste_of_a_component_with_a_null_tag_is_refused_without_exception()
    {
        var t = new ClipEnv();
        var before = t.Snapshot();
        var r = t.Clip.Paste(TwoDevices(t.Folio, null!, "Z1"), t.Folio, default, 0, false);
        r.Ok.Should().BeFalse();
        r.Message.Should().Contain("nul");
        t.Snapshot().Should().Equal(before);
    }

    [Fact]
    public void Two_pasted_devices_with_the_same_free_tag_do_not_merge_into_one_tag()
    {
        var t = new ClipEnv();
        var r = t.Clip.Paste(TwoDevices(t.Folio, "Z9", "Z9"), t.Folio, default, 0, false);
        r.Ok.Should().BeTrue(r.Message);
        var tags = t.Doc.All<Component>().Where(c => c.Id != t.K1.Id).Select(c => c.Tag).ToList();
        tags.Should().HaveCount(2).And.Contain("Z9").And.NotContain("").And.OnlyHaveUniqueItems();
        tags.Should().OnlyContain(s => !s.Contains('⁠'));
    }

    [Fact]
    public void A4_a_contact_copied_alone_becomes_a_distinct_device()
    {
        var t = new ClipEnv();
        t.Clip.Copy(t.Folio, new[] { t.C1.Id });
        var r = t.Clip.Paste(t.Clip.Read().Value!, t.Folio, new Vector2(0, 100), 0, false);
        r.Ok.Should().BeTrue(r.Message);
        var pasted = t.Doc.Get<SymbolInstance>(r.Pasted.Single())!;
        pasted.ComponentId.Should().NotBe(t.K1.Id).And.NotBeNull();
        pasted.Tag.Should().NotBe("K1");
        t.Doc.SymbolsOf(t.K1.Id).Should().HaveCount(3);
    }

    [Fact]
    public void A5_cut_then_paste_keeps_the_free_tag_and_two_undos_restore_the_original()
    {
        var t = new ClipEnv();
        var before = t.Snapshot();
        t.Clip.Cut(t.Folio, new[] { t.Coil.Id, t.C1.Id, t.C2.Id }).Should().BeNull();
        t.Doc.All<Component>().Should().BeEmpty("le composant laissé sans représentation part avec la coupe");
        t.Doc.UndoName.Should().Be("Couper");
        var r = t.Clip.Paste(t.Clip.Read().Value!, t.Folio, new Vector2(0, 100), 0, false);
        r.Ok.Should().BeTrue(r.Message);
        r.Renamed.Should().BeEmpty();
        t.Doc.All<Component>().Single().Tag.Should().Be("K1");
        t.Doc.All<SymbolInstance>().Should().HaveCount(3).And.OnlyContain(s => s.Tag == "K1");
        t.Doc.Undo(); t.Doc.Undo();
        t.Snapshot().Should().Equal(before);
    }

    [Fact]
    public void Cut_with_a_failing_clipboard_changes_nothing()
    {
        var t = new ClipEnv();
        var before = t.Snapshot();
        t.Port.Fails = true;
        t.Clip.Cut(t.Folio, new[] { t.Coil.Id }).Should().NotBeNull();
        t.Snapshot().Should().Equal(before);
        t.Doc.UndoHistory.Should().HaveCount(1);
        t.Clip.Internal.Should().BeNull();
    }

    [Fact]
    public void A6_pasted_wire_on_an_existing_wire_merges_potentials_and_nothing_is_stored()
    {
        var t = new ClipEnv();
        var engine = new PotentialEngine(t.Catalog);
        var w2 = new Wire { Id = EntityId.New(), FolioId = t.Folio, Points = ValueList.Of(new Point2(200, 200), new Point2(220, 200)) };
        using (var tx = t.Doc.Begin("w")) { tx.Add(w2); tx.Commit(); }
        engine.Compute(t.Doc.All<FolioEntity>()).OfWire(w2.Id)!.Members.Should().HaveCount(1);
        t.Clip.Copy(t.Folio, new[] { w2.Id });
        var r = t.Clip.Paste(t.Clip.Read().Value!, t.Folio, new Vector2(20, 0), 0, false);
        var pasted = t.Doc.Get<Wire>(r.Pasted.Single())!;
        pasted.Number.Should().BeNull();
        var res = engine.Compute(t.Doc.All<FolioEntity>());
        res.OfWire(w2.Id).Should().BeSameAs(res.OfWire(pasted.Id));
        var reloaded = new ProjectDocument();
        reloaded.Load(t.Doc.Entities.ToList());
        ClipEnv.Partition(engine.Compute(reloaded.All<FolioEntity>())).Should().BeEquivalentTo(ClipEnv.Partition(res));
    }

    [Fact]
    public void Pasted_wires_lose_number_and_lock_and_lost_links_are_counted()
    {
        var t = new ClipEnv();
        var strip = new TerminalStrip { Id = EntityId.New(), Tag = "X1" };
        var term = new Terminal { Id = EntityId.New(), StripId = strip.Id, Number = "1", Levels = ValueList.Of(new TerminalLevel { Symbol = new SymbolLink(t.Coil.Id, "A1") }) };
        using (var tx = t.Doc.Begin("x")) { tx.Add(strip); tx.Add(term); tx.Commit(); }
        t.Clip.Copy(t.Folio, new[] { t.Coil.Id, t.W.Id });
        var r = t.Clip.Paste(t.Clip.Read().Value!, t.Folio, new Vector2(0, 100), 0, false);
        r.LostLinks.Should().Be(1);
        r.Warnings.Should().Contain(w => w.Contains('1'));
        t.Doc.All<Wire>().Where(w => w.Id != t.W.Id).Should().OnlyContain(w => w.Number == null && !w.NumberLocked);
    }

    [Fact]
    public void Refused_clipboard_content_leaves_no_change_set()
    {
        var t = new ClipEnv();
        var before = t.Snapshot();
        t.Clip.Read().IsOk.Should().BeFalse();
        t.Port.Data = Encoding.UTF8.GetBytes("{\"format\":\"lammecad.fragment\",\"version\":9}");
        t.Clip.Read().Error.Should().Contain("version plus récente");
        t.Port.Data.Should().NotBeNull();
        var bad = ClipboardCodecFor(t, new Wire { Id = EntityId.New(), FolioId = t.Folio, Points = ValueList.Of(new Point2(0, 0), new Point2(5, 5)) });
        var r = t.Clip.Paste(bad, t.Folio, default, 0, false);
        r.Ok.Should().BeFalse();
        t.Snapshot().Should().Equal(before);
        t.Doc.UndoHistory.Should().HaveCount(1);
    }

    private static ClipboardFragment ClipboardCodecFor(ClipEnv t, FolioEntity e) =>
        new(1, ValueList.Of(e), ValueList<Component>.Empty, default, 5, "") { Token = Guid.NewGuid() };

    [Fact]
    public void Generated_content_is_never_copied()
    {
        var t = new ClipEnv();
        var gen = new TextItem { Id = EntityId.New(), FolioId = t.Folio, Text = "g", Layer = "gen.sld.x" };
        using (var tx = t.Doc.Begin("g")) { tx.Add(gen); tx.Commit(); }
        t.Clip.Copy(t.Folio, new[] { gen.Id, t.Note.Id }).Should().NotBeNull();
        t.Port.Data.Should().BeNull();
    }

    [Fact]
    public void Duplicate_is_one_transaction_offset_by_two_grid_steps_and_leaves_the_clipboard_alone()
    {
        var t = new ClipEnv();
        var r = t.Clip.Duplicate(t.Folio, new[] { t.Note.Id });
        r.Ok.Should().BeTrue(r.Message);
        t.Doc.UndoName.Should().Be("Dupliquer");
        t.Doc.Get<TextItem>(r.Pasted.Single())!.Position.Should().Be(new Point2(30, 30));
        t.Port.Data.Should().BeNull();
        t.Clip.Internal.Should().BeNull();
    }

    [Fact]
    public void Paste_in_place_warns_about_exact_overlap_and_off_sheet()
    {
        var t = new ClipEnv();
        t.Clip.Copy(t.Folio, new[] { t.Note.Id });
        var r = t.Clip.PasteInPlace(t.Clip.Read().Value!, t.Folio);
        r.Ok.Should().BeTrue();
        r.Warnings.Should().Contain(w => w.Contains("superposé"));
        var far = new TextItem { Id = EntityId.New(), FolioId = t.Folio, Position = new Point2(1000, 1000), Text = "loin" };
        using (var tx = t.Doc.Begin("far")) { tx.Add(far); tx.Commit(); }
        t.Clip.Copy(t.Folio, new[] { far.Id });
        t.Clip.PasteInPlace(t.Clip.Read().Value!, t.Folio).Warnings.Should().Contain(w => w.Contains("hors de la feuille"));
    }

    [Fact]
    public void Paste_into_another_project_keeps_free_tags_and_warns()
    {
        var a = new ClipEnv();
        a.Clip.Copy(a.Folio, new[] { a.Coil.Id });
        var b = ProjectDocument.CreateNew("B");
        var cat = a.Catalog;
        var clip = new ClipboardService(b, cat, new TaggingService(b, cat), a.Port);
        var r = clip.Paste(clip.Read().Value!, b.Folios.First().Id, default, 0, false);
        r.Ok.Should().BeTrue(r.Message);
        b.All<Component>().Single().Tag.Should().Be("K1");
        r.Warnings.Should().Contain(w => w.Contains("autre projet"));
    }

    [Fact]
    public void Paste_tool_rotates_mirrors_and_commits_on_click_or_does_nothing_on_escape()
    {
        var t = new ClipEnv();
        var sel = new Selection();
        var ctx = new ToolContext(t.Doc, sel, t.Index, new Snapper(t.Doc, t.Index), t.Folio);
        t.Clip.Copy(t.Folio, new[] { t.Note.Id });
        var f = t.Clip.Read().Value!;

        var esc = new PasteTool(ctx, t.Clip, f);
        esc.PointerMove(new PointerInfo(new Point2(100, 100)));
        esc.Preview.Should().NotBeEmpty();
        esc.KeyDown(ToolKey.Escape);
        esc.Completed.Should().BeTrue();
        t.Doc.UndoHistory.Should().HaveCount(1);

        PasteResult? done = null;
        var tool = new PasteTool(ctx, t.Clip, f, r => done = r);
        tool.KeyDown(ToolKey.Rotate); tool.KeyDown(ToolKey.Rotate); tool.KeyDown(ToolKey.RotateBack); tool.KeyDown(ToolKey.Mirror);
        (tool.QuarterTurns, tool.Mirrored).Should().Be((1, true));
        tool.PointerMove(new PointerInfo(new Point2(101, 99)));
        tool.PointerDown(new PointerInfo(new Point2(101, 99)));
        done!.Ok.Should().BeTrue();
        tool.Completed.Should().BeTrue();
        sel.Ids.Should().BeEquivalentTo(done.Pasted);
        t.Doc.UndoHistory.Should().HaveCount(2);
        var pasted = t.Doc.Get<TextItem>(done.Pasted.Single())!;
        pasted.Angle.Should().Be(90);
        Snapper.ToGrid(pasted.Position, 5).Should().Be(pasted.Position);
    }

    public enum Pick { Coil, C1, C2, W, Note }

    /// <summary>Copier-coller (décalage, rotation, miroir quelconques) puis annuler = état identique ; rétablir = état collé.</summary>
    [Property(MaxTest = 40)]
    public void Copy_paste_undo_restores_the_exact_state(NonEmptyArray<Pick> picks, sbyte dx, sbyte dy, byte turns, bool mirror, bool cut)
    {
        var t = new ClipEnv();
        var map = new Dictionary<Pick, EntityId> { [Pick.Coil] = t.Coil.Id, [Pick.C1] = t.C1.Id, [Pick.C2] = t.C2.Id, [Pick.W] = t.W.Id, [Pick.Note] = t.Note.Id };
        var ids = picks.Get.Select(p => map[p]).Distinct().ToList();
        var before = t.Snapshot();
        (cut ? t.Clip.Cut(t.Folio, ids) : t.Clip.Copy(t.Folio, ids)).Should().BeNull();
        var mid = t.Snapshot();
        var r = t.Clip.Paste(t.Clip.Read().Value!, t.Folio, new Vector2(dx * 5, dy * 5), turns % 4, mirror);
        r.Ok.Should().BeTrue(r.Message);
        var after = t.Snapshot();
        t.Doc.Undo();
        t.Snapshot().Should().Equal(mid);
        t.Doc.Redo();
        t.Snapshot().Should().Equal(after);
        t.Doc.Undo();
        if (cut) t.Doc.Undo();
        t.Snapshot().Should().Equal(before);
    }

    [Property(MaxTest = 25)]
    public void Pasting_never_introduces_a_duplicate_device_tag(NonEmptyArray<Pick> picks, byte times)
    {
        var t = new ClipEnv();
        var map = new Dictionary<Pick, EntityId> { [Pick.Coil] = t.Coil.Id, [Pick.C1] = t.C1.Id, [Pick.C2] = t.C2.Id, [Pick.W] = t.W.Id, [Pick.Note] = t.Note.Id };
        t.Clip.Copy(t.Folio, picks.Get.Select(p => map[p]).Distinct().ToList()).Should().BeNull();
        for (int i = 0; i <= times % 3; i++) t.Clip.Paste(t.Clip.Read().Value!, t.Folio, new Vector2(0, 30 * (i + 1)), 0, false).Ok.Should().BeTrue();
        var tags = LammeCAD.Domain.Tagging.DeviceModel.Build(t.Doc.Entities, t.Catalog).Devices.Where(d => d.Tag.Length > 0).Select(d => d.Tag).ToList();
        tags.Should().OnlyHaveUniqueItems();
    }
}
