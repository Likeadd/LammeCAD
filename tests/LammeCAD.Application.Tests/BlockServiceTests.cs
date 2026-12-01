using FluentAssertions;
using LammeCAD.Application.Blocks;
using LammeCAD.Application.Tools;
using LammeCAD.Domain;
using LammeCAD.Domain.Blocks;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Terminals;
using Xunit;

namespace LammeCAD.Application.Tests;

/// <summary>Spec P14 § 5 (L4-c) : création depuis la sélection, insertion avec repérage I3, refus sans <c>ChangeSet</c>.</summary>
public class BlockServiceTests
{
    private static BlockHeader Header(string name = "Bobine K1") => new(name, "bobine et contacts", "Commande", new DateTimeOffset(2026, 11, 21, 0, 0, 0, TimeSpan.Zero));

    private static (ClipEnv T, BlockService Svc, Block B) Env()
    {
        var t = new ClipEnv();
        var svc = new BlockService(t.Doc, t.Clip);
        var r = svc.Create(t.Folio, new[] { t.Coil.Id, t.C1.Id, t.C2.Id, t.W.Id }, Header());
        r.IsOk.Should().BeTrue(r.Error);
        return (t, svc, r.Value!);
    }

    private static List<string> Tags(ClipEnv t) => t.Doc.All<Component>().Select(c => c.Tag).Order(StringComparer.Ordinal).ToList();

    [Fact]
    public void Create_builds_a_block_without_changing_the_document_and_it_survives_the_codec()
    {
        var t = new ClipEnv();
        var svc = new BlockService(t.Doc, t.Clip);
        int rev = t.Doc.Revision, undo = t.Doc.UndoHistory.Count;
        var r = svc.Create(t.Folio, new[] { t.Coil.Id, t.C1.Id, t.C2.Id, t.W.Id }, Header());
        r.IsOk.Should().BeTrue(r.Error);
        t.Doc.Revision.Should().Be(rev);
        t.Doc.UndoHistory.Count.Should().Be(undo);
        var b = r.Value!;
        b.Header.Should().Be(Header());
        b.Fragment.Items.Should().HaveCount(4);
        b.Fragment.Components.Should().ContainSingle(c => c.Tag == "K1");
        b.Fragment.SourceProject.Should().BeEmpty("un bloc n'est pas une copie liée à un projet");
        b.Fragment.Token.Should().Be(Guid.Empty);
        BlockCodec.TryDecode(BlockCodec.Encode(b)).Value.Should().Be(b);
    }

    [Fact]
    public void M1_create_refuses_content_the_clipboard_codec_would_reject()
    {
        var t = new ClipEnv();
        var svc = new BlockService(t.Doc, t.Clip);
        var big = new TextItem { Id = EntityId.New(), FolioId = t.Folio, Text = new string('x', 5000) };
        using (var tx = t.Doc.Begin("long")) { tx.Add(big); tx.Commit(); }
        var r = svc.Create(t.Folio, new[] { t.Coil.Id, big.Id }, Header());
        r.IsOk.Should().BeFalse("le bloc serait illisible à la relecture");
        r.Error.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public void Create_refusals_leave_no_change_set()
    {
        var t = new ClipEnv();
        var svc = new BlockService(t.Doc, t.Clip);
        int rev = t.Doc.Revision, undo = t.Doc.UndoHistory.Count;
        svc.Create(t.Folio, Array.Empty<EntityId>(), Header()).IsOk.Should().BeFalse();
        svc.Create(t.Folio, new[] { t.Coil.Id }, Header("")).Error.Should().NotBeNullOrWhiteSpace();
        svc.Create(t.Folio, new[] { t.Coil.Id }, Header(new string('x', 65))).IsOk.Should().BeFalse();
        var gen = new TextItem { Id = EntityId.New(), FolioId = t.Folio, Text = "g", Layer = "gen.sld" };
        using (var tx = t.Doc.Begin("gen")) { tx.Add(gen); tx.Commit(); }
        rev = t.Doc.Revision; undo = t.Doc.UndoHistory.Count;
        svc.Create(t.Folio, new[] { t.Coil.Id, gen.Id }, Header()).Error.Should().Contain("généré");
        t.Doc.Revision.Should().Be(rev);
        t.Doc.UndoHistory.Count.Should().Be(undo);
    }

    [Fact]
    public void C2_insert_in_a_project_where_K1_exists_makes_a_new_device_K2_in_one_undo_step_and_undo_restores_the_state()
    {
        var (t, svc, b) = Env();
        var before = t.Snapshot();
        int undo = t.Doc.UndoHistory.Count;

        var r = svc.Insert(b, t.Folio, new Vector2(0, 100), 0, false);

        r.Ok.Should().BeTrue(r.Message);
        t.Doc.UndoHistory.Count.Should().Be(undo + 1);
        t.Doc.UndoHistory.Last().Name.Should().Be("Insérer le bloc « Bobine K1 »");
        Tags(t).Should().Equal("K1", "K2");
        r.Renamed.Should().Contain(("K1", "K2"));
        r.Pasted.Should().HaveCount(4);
        t.Doc.All<Wire>().Where(w => r.Pasted.Contains(w.Id)).Should().OnlyContain(w => w.Number == null && !w.NumberLocked);
        t.Doc.All<SymbolInstance>().Where(s => r.Pasted.Contains(s.Id)).Should().OnlyContain(s => s.Tag == "K2");

        t.Doc.Undo();
        t.Snapshot().Should().Equal(before);
    }

    [Fact]
    public void C3_inserting_twice_gives_K2_then_K3_with_no_duplicated_tag()
    {
        var (t, svc, b) = Env();
        svc.Insert(b, t.Folio, new Vector2(0, 100), 0, false).Ok.Should().BeTrue();
        svc.Insert(b, t.Folio, new Vector2(0, 200), 1, true).Ok.Should().BeTrue();
        Tags(t).Should().Equal("K1", "K2", "K3");
        var symbolTags = t.Doc.All<SymbolInstance>().Select(s => s.Tag).Distinct().Order(StringComparer.Ordinal).ToList();
        symbolTags.Should().Equal("K1", "K2", "K3");
    }

    [Fact]
    public void Insert_in_another_project_keeps_the_free_tag_without_warning_about_the_source_project()
    {
        var (_, svc0, b) = Env();
        var t2 = new ClipEnv();
        // supprimer K1 du second projet : le repère est libre
        using (var tx = t2.Doc.Begin("clear"))
        {
            foreach (var e in t2.Snapshot().Where(e => e is SymbolInstance or Wire or TextItem)) tx.Remove(e.Id);
            tx.Remove(t2.K1.Id);
            tx.Commit();
        }
        var svc = new BlockService(t2.Doc, t2.Clip);
        var r = svc.Insert(b, t2.Folio, new Vector2(10, 10), 0, false);
        r.Ok.Should().BeTrue(r.Message);
        Tags(t2).Should().Equal("K1");
        r.Renamed.Should().BeEmpty();
        r.Warnings.Should().NotContain(w => w.Contains("autre projet"));
        svc0.Should().NotBeNull();
    }

    [Fact]
    public void C4_block_with_a_terminal_linked_symbol_is_created_with_counted_lost_links_and_insertion_adds_no_terminal_level()
    {
        var t = new ClipEnv();
        var strip = new TerminalStrip { Id = EntityId.New(), Tag = "X1" };
        var term = new Terminal { Id = EntityId.New(), StripId = strip.Id, Number = "1", Levels = ValueList.Of(new TerminalLevel { Symbol = new SymbolLink(t.Coil.Id, "A1") }) };
        using (var tx = t.Doc.Begin("x")) { tx.Add(strip); tx.Add(term); tx.Commit(); }
        var svc = new BlockService(t.Doc, t.Clip);

        var b = svc.Create(t.Folio, new[] { t.Coil.Id, t.W.Id }, Header()).Value!;
        svc.LostLinks(b).Should().Be(1);

        var r = svc.Insert(b, t.Folio, new Vector2(0, 100), 0, false);
        r.Ok.Should().BeTrue(r.Message);
        var levels = t.Doc.Get<Terminal>(term.Id)!.Levels;
        levels.Should().HaveCount(1);
        levels.Single().Symbol!.Symbol.Should().Be(t.Coil.Id);
        t.Doc.All<Terminal>().Should().ContainSingle();
    }

    [Fact]
    public void Refused_insertions_leave_no_change_set()
    {
        var (t, svc, b) = Env();
        int rev = t.Doc.Revision, undo = t.Doc.UndoHistory.Count;
        svc.Insert(b, EntityId.New(), default, 0, false).Ok.Should().BeFalse();
        svc.Insert(b with { Fragment = b.Fragment with { Items = ValueList<FolioEntity>.Empty } }, t.Folio, default, 0, false).Ok.Should().BeFalse();
        t.Doc.Revision.Should().Be(rev);
        t.Doc.UndoHistory.Count.Should().Be(undo);
    }

    [Fact]
    public void Insertion_goes_through_the_existing_paste_tool_with_the_block_transaction_name()
    {
        var (t, _, b) = Env();
        var ctx = new ToolContext(t.Doc, new Selection(), t.Index, new Snapper(t.Doc, t.Index), t.Folio);
        var tool = new PasteTool(ctx, t.Clip, b.Fragment, null, "Insérer le bloc « Bobine K1 »");
        tool.PointerDown(new PointerInfo(new Point2(200, 200)));
        tool.Result!.Ok.Should().BeTrue(tool.Result.Message);
        t.Doc.UndoHistory.Last().Name.Should().Be("Insérer le bloc « Bobine K1 »");
        Tags(t).Should().Equal("K1", "K2");
    }
}
