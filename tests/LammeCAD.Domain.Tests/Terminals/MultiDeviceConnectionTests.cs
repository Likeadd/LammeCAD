using FluentAssertions;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Terminals;
using Xunit;
using Xunit.Abstractions;
using static LammeCAD.Domain.Tests.Terminals.ElecKit;

namespace LammeCAD.Domain.Tests.Terminals;

/// <summary>Potentiels à plus de deux broches (revue P5, B1 / M1 / M4) : cibles et âmes suivent les fils réels.</summary>
[Collection(P5PerformanceCollection.Name)]
public class MultiDeviceConnectionTests(ITestOutputHelper output)
{
    /// <summary>
    /// Doré « étoile » : X1:1 côté B (broche 2, y = 105) distribue vers Q1:1 (fil w1, âme W1.1 BN) et Q2:1 (fil w2, âme W2.2 BU).
    /// </summary>
    internal static (List<Entity> Es, TerminalStrip X1, Cable W1, Cable W2, Wire[] Wires, SymbolInstance Term) Star()
    {
        var f = F();
        var x1 = Strip("X1");
        var s = S(f, Term, 50, 100);
        var q1 = S(f, Dev, 50, 130, "Q1");
        var q2 = S(f, Dev, 80, 115, "Q2");
        var w1 = W(f, 50, 105, 50, 120);
        var w2 = W(f, 50, 105, 80, 105);
        var t = T(x1, L(s)) with { Number = "1" };
        var cA = new Cable { Id = EntityId.New(), Tag = "W1", CoreCount = 1, From = x1.Id, To = x1.Id };
        var cB = new Cable { Id = EntityId.New(), Tag = "W2", CoreCount = 2, From = x1.Id, To = x1.Id };
        var k1 = new CableCore { Id = EntityId.New(), CableId = cA.Id, Index = 1, Wire = w1.Id, Color = "BN" };
        var k2 = new CableCore { Id = EntityId.New(), CableId = cB.Id, Index = 2, Wire = w2.Id, Color = "BU" };
        return (new List<Entity> { f, x1, s, q1, q2, w1, w2, t, cA, cB, k1, k2 }, x1, cA, cB, new[] { w1, w2 }, s);
    }

    [Fact]
    public void Star_distribution_gives_each_target_the_core_of_its_own_wire()
    {
        var (es, x1, cA, cB, _, _) = Star();
        var r = ConnectionLists.Build(es, Catalog, Pots(es));
        r.ForStrip(x1.Id)!.Rows.Select(x => (x.Side, x.From, x.To, x.Cable, x.Core, x.Color)).Should().Equal(
            ("B", "X1:1", "Q1:1", "W1", "1", "BN"),
            ("B", "X1:1", "Q2:1", "W2", "2", "BU"));
        r.ForCable(cA.Id)!.Rows.Select(x => (x.From, x.To)).Should().Equal(("Q1:1", "X1:1"));
        r.ForCable(cB.Id)!.Rows.Select(x => (x.From, x.To)).Should().Equal(new[] { ("Q2:1", "X1:1") }, "W2 va de X1:1 à Q2:1, pas à Q1:1");
        r.Components.Single(c => c.Title == "Q2").Rows.Select(x => (x.From, x.To, x.Cable)).Should().Equal(("Q2:1", "X1:1", "W2"));
        r.Issues.Should().BeEmpty();
    }

    [Fact]
    public void Daisy_chained_terminals_list_only_their_wired_neighbours()
    {
        var f = F();
        var x1 = Strip("X1");
        var es = new List<Entity> { f, x1 };
        var t = new Terminal[4];
        for (int i = 0; i < 4; i++)
        {
            var s = S(f, Term, 10 * i, 100);
            t[i] = T(x1, L(s)) with { Number = (i + 1).ToString(), Order = i };
            es.AddRange(new Entity[] { s, t[i] });
            if (i > 0) es.Add(W(f, 10 * (i - 1), 95, 10 * i, 95));
        }
        var rows = ConnectionLists.Build(es, Catalog, Pots(es)).ForStrip(x1.Id)!.Rows;
        rows.Where(x => x.Item == t[1].Id).Select(x => (x.Side, x.To)).Should().Equal(("A", "X1:1"), ("A", "X1:3"));
        rows.Where(x => x.Item == t[0].Id).Select(x => x.To).Should().Equal("X1:2");
    }

    [Fact]
    public void Core_end_with_empty_pin_designates_the_terminal_and_reaches_its_row()
    {
        var f = F();
        var x1 = Strip("X1");
        var s = S(f, Term, 50, 100);
        var q1 = S(f, Dev, 50, 130, "Q1");
        var c = new Cable { Id = EntityId.New(), Tag = "W1", CoreCount = 1 };
        var k = new CableCore { Id = EntityId.New(), CableId = c.Id, Index = 1, From = new SymbolLink(s.Id), To = new SymbolLink(q1.Id, "1") };
        var es = new List<Entity> { f, x1, s, q1, W(f, 50, 105, 50, 120), T(x1, L(s)) with { Number = "1" }, c, k };
        var r = ConnectionLists.Build(es, Catalog, Pots(es));
        r.ForCable(c.Id)!.Rows.Single().Should().Match<ConnectionRow>(x => x.From == "X1:1" && x.To == "Q1:1");
        r.ForStrip(x1.Id)!.Rows.Single().Should().Match<ConnectionRow>(x => x.To == "Q1:1" && x.Cable == "W1");
    }

    [Fact]
    public void Core_on_a_dangling_wire_end_is_reported()
    {
        var (es, _, cA, _, wires, _) = Star();
        es.Remove(wires[0]);
        var dangling = wires[0] with { Points = ValueList.Of(new Geometry.Point2(50, 105), new Geometry.Point2(50, 112)) };
        es.Add(dangling);
        var r = ConnectionLists.Build(es, Catalog, Pots(es));
        r.ForCable(cA.Id)!.Rows.Single().Should().Match<ConnectionRow>(x => x.From == "X1:1" && x.To == "");
        r.Issues.Should().ContainSingle(i => i.Kind == TerminalIssueKind.CoreEndOpen);
    }

    [Fact]
    public void Shared_potential_of_1000_terminals_is_linear_and_under_300_ms()
    {
        const int n = 1000;
        var f = F();
        var x1 = Strip("X1");
        var es = new List<Entity> { f, x1 };
        for (int i = 0; i < n; i++)
        {
            var s = S(f, Term, 10 * i, 100);
            es.Add(s);
            es.Add(T(x1, L(s)) with { Number = (i + 1).ToString(), Order = i });
            if (i > 0) es.Add(W(f, 10 * (i - 1), 95, 10 * i, 95));
        }
        var pots = Pots(es);
        ConnectionReport report = null!;
        TerminalPerformanceTests.Median(output, "ConnectionLists.Build (barrette partagée)", () => report = ConnectionLists.Build(es, Catalog, pots))
            .Should().BeLessThan(300);
        report.ForStrip(x1.Id)!.Rows.Should().HaveCount(2 * (n - 1), "une ligne par fil et par extrémité, pas n²");
        TerminalPerformanceTests.Median(output, "TerminalStripFolioGenerator.Plan (barrette partagée)", () => TerminalStripFolioGenerator.Plan(es, x1.Id, report))
            .Should().BeLessThan(300);
    }
}
