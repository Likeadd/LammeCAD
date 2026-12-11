using FluentAssertions;
using LammeCAD.Application.Cables;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Potentials;
using LammeCAD.Application.Terminals;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Terminals;
using LammeCAD.TestSupport;
using Xunit;

namespace LammeCAD.Application.Tests;

/// <summary>Lien schéma ↔ bornier ↔ câble : « XALIM:1 » sur une borne du schéma, renommage du bornier, câble sur une plage de bornes.</summary>
public class TerminalLinkTests
{
    private sealed class Rig
    {
        public ProjectDocument Doc { get; } = ProjectDocument.CreateNew("T");
        public TerminalService Terminals { get; }
        public CableService Cables { get; }
        public EntityId Folio => Doc.Folios.First().Id;

        public Rig()
        {
            var catalog = ElectricalScene.Catalog();
            var potentials = new PotentialService(Doc, catalog);
            Terminals = new TerminalService(Doc, catalog, potentials);
            Cables = new CableService(Doc, catalog, potentials);
        }

        public SymbolInstance Draw(string key = ElectricalScene.Term, double x = 50)
        {
            var s = new SymbolInstance { Id = EntityId.New(), FolioId = Folio, SymbolKey = key, Position = new Point2(x, 100) };
            using var tx = Doc.Begin("test");
            tx.Add(s);
            tx.Commit();
            return s;
        }

        public TerminalStrip Strip(string tag) => Doc.All<TerminalStrip>().Single(s => s.Tag == tag);
        public Terminal TerminalOf(SymbolInstance s) => Doc.All<Terminal>().Single(t => t.Levels.Any(l => l.Symbol?.Symbol == s.Id));
        public Dictionary<EntityId, string> Snap() => Doc.Entities.ToDictionary(e => e.Id, e => DomainJson.Serialize(e));
    }

    [Fact]
    public void Designating_creates_the_strip_and_terminal_links_the_symbol_and_is_one_undo_step()
    {
        var r = new Rig();
        var s = r.Draw();
        var before = r.Snap();
        int steps = r.Doc.UndoHistory.Count;

        r.Terminals.Designate(s.Id, "XALIM:1").ToString().Should().Be("XALIM:1");

        r.Doc.UndoHistory.Count.Should().Be(steps + 1);
        var t = r.TerminalOf(s);
        t.Number.Should().Be("1");
        t.NumberLocked.Should().BeTrue("un numéro saisi n'est pas réécrit par la numérotation automatique");
        r.Strip("XALIM").Id.Should().Be(t.StripId);
        r.Doc.Get<SymbolInstance>(s.Id)!.Tag.Should().Be("XALIM", "le repère affiché suit le bornier");
        r.Terminals.DesignationOf(s.Id).Should().Be("XALIM:1");
        r.Doc.Undo();
        r.Snap().Should().BeEquivalentTo(before);
    }

    [Fact]
    public void Designating_reuses_the_existing_strip_and_terminal_and_moves_the_old_link()
    {
        var r = new Rig();
        var s = r.Draw();
        r.Terminals.Designate(s.Id, "X1:1");
        r.Terminals.Designate(s.Id, "-x1:3");

        r.Doc.All<TerminalStrip>().Should().ContainSingle("« -x1 » désigne le même bornier que « X1 »");
        r.TerminalOf(s).Number.Should().Be("3");
        r.Doc.All<Terminal>().Single(t => t.Number == "1").Levels[0].Symbol.Should().BeNull("un symbole ne désigne qu'une borne");
    }

    [Fact]
    public void New_terminals_follow_the_natural_number_order()
    {
        var r = new Rig();
        foreach (var n in new[] { "1", "5", "3" }) r.Terminals.Designate(r.Draw(x: 50 + (20 * int.Parse(n))).Id, $"X1:{n}");
        TerminalNumbering.Ordered(r.Doc.Entities, r.Strip("X1").Id).Select(t => t.Number).Should().Equal("1", "3", "5");
    }

    [Fact]
    public void A_terminal_already_wired_to_another_symbol_is_refused_and_nothing_is_written()
    {
        var r = new Rig();
        r.Terminals.Designate(r.Draw().Id, "X1:1");
        var other = r.Draw(x: 90);
        var before = r.Snap();

        var act = () => r.Terminals.Designate(other.Id, "X1:1");

        act.Should().Throw<InvalidOperationException>().WithMessage("*X1:1*");
        r.Snap().Should().BeEquivalentTo(before);
    }

    [Fact]
    public void Non_terminal_symbols_and_bad_syntax_are_refused()
    {
        var r = new Rig();
        var plc = r.Draw(ElectricalScene.PlcIn);
        ((Action)(() => r.Terminals.Designate(plc.Id, "X1:1"))).Should().Throw<InvalidOperationException>();
        ((Action)(() => r.Terminals.Designate(r.Draw().Id, "X1 1"))).Should().Throw<ArgumentException>();
        r.Doc.All<TerminalStrip>().Should().BeEmpty();
    }

    [Fact]
    public void Renaming_a_strip_updates_every_linked_schematic_symbol_in_one_step()
    {
        var r = new Rig();
        var a = r.Draw();
        var b = r.Draw(x: 90);
        r.Terminals.Designate(a.Id, "X1:1");
        r.Terminals.Designate(b.Id, "X1:2");
        int steps = r.Doc.UndoHistory.Count;

        r.Terminals.RenameStrip(r.Strip("X1").Id, "XALIM").Should().Be(2);

        r.Doc.UndoHistory.Count.Should().Be(steps + 1);
        r.Doc.Get<SymbolInstance>(a.Id)!.Tag.Should().Be("XALIM");
        r.Terminals.DesignationOf(b.Id).Should().Be("XALIM:2");
        r.Terminals.CreateStrip("X2");
        ((Action)(() => r.Terminals.RenameStrip(r.Strip("XALIM").Id, "x2"))).Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void A_cable_lands_on_a_terminal_range_one_core_per_terminal_with_the_pe_core_on_the_pe_terminal()
    {
        var r = new Rig();
        var symbols = Enumerable.Range(13, 4).Select(n => (N: n, S: r.Draw(x: 20 * n))).ToList();
        foreach (var (n, s) in symbols) r.Terminals.Designate(s.Id, $"X1:{n}");
        var pe = r.Doc.All<Terminal>().Single(t => t.Number == "16");
        using (var tx = r.Doc.Begin("PE")) { tx.Update(pe with { Kind = TerminalKind.Protective }); tx.Commit(); }
        var w2 = r.Cables.Create(new CableSpec("W2", 5, 1.5, Protective: true));
        int steps = r.Doc.UndoHistory.Count;

        var res = r.Cables.AssignTerminalRange(w2.Id, r.Strip("X1").Id, "13", "16", atOrigin: false);

        r.Doc.UndoHistory.Count.Should().Be(steps + 1);
        res.Spare.Should().Be(1);
        var cores = r.Cables.CoresOf(w2.Id).OrderBy(k => k.Index).ToList();
        var byTerminal = symbols.ToDictionary(x => x.S.Id, x => x.N);
        cores.Where(k => k.To != null).Select(k => (k.Color, byTerminal[k.To!.Symbol])).Should().Contain(("GNYE", 16), "l'âme vert-jaune va sur la borne PE");
        cores.Count(k => k.To != null).Should().Be(4);
        r.Doc.Get<Cable>(w2.Id)!.To.Should().Be(r.Strip("X1").Id);
    }

    [Fact]
    public void A_range_wider_than_the_cable_or_with_an_undrawn_terminal_is_refused_without_writing()
    {
        var r = new Rig();
        foreach (var n in new[] { 1, 2, 3 }) r.Terminals.Designate(r.Draw(x: 20 * n).Id, $"X1:{n}");
        var strip = r.Strip("X1");
        r.Terminals.AddTerminals(strip.Id, 1);   // borne 4 : non dessinée
        var w1 = r.Cables.Create(new CableSpec("W1", 2, 1.5, Protective: false));
        var w3 = r.Cables.Create(new CableSpec("W3", 7, 1.5, Protective: false));
        var before = r.Snap();

        ((Action)(() => r.Cables.AssignTerminalRange(w1.Id, strip.Id, "1", "3", true))).Should().Throw<InvalidOperationException>().WithMessage("*W1*");
        ((Action)(() => r.Cables.AssignTerminalRange(w3.Id, strip.Id, "1", "4", true))).Should().Throw<InvalidOperationException>().WithMessage("*X1:4*");
        ((Action)(() => r.Cables.AssignTerminalRange(w3.Id, strip.Id, "1", "9", true))).Should().Throw<ArgumentException>();
        r.Snap().Should().BeEquivalentTo(before);
    }
}
