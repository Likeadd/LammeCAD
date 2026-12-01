using FluentAssertions;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Terminals;
using Xunit;
using static LammeCAD.Domain.Tests.Terminals.ElecKit;

namespace LammeCAD.Domain.Tests.Terminals;

public class ConnectionListTests
{
    private static (List<Entity> Es, ConnectionReport R, TerminalStrip X1, Terminal[] T) Golden()
    {
        var (es, x1, t, _) = GoldenX1();
        var numbered = TerminalNumbering.Plan(es).ApplyTo(es).ToList();
        return (numbered, ConnectionLists.Build(numbered, Catalog, Pots(numbered)), x1, t);
    }

    [Fact]
    public void Golden_X1_strip_list_has_sides_targets_and_wire_numbers()
    {
        var (_, r, x1, t) = Golden();
        var rows = r.ForStrip(x1.Id)!.Rows;
        rows.Where(x => x.Item == t[1].Id).Select(x => (x.Side, x.From, x.To, x.WireNumber))
            .Should().Equal(("A", "X1:1", "Q1:2", "12"), ("B", "X1:1", "M1:U", ""));
        rows.Where(x => x.Item == t[5].Id).Select(x => (x.Level, x.Side, x.From, x.To))
            .Should().Equal((1, "", "X1:5.1", ""), (2, "B", "X1:5.2", "M2:U"));
        rows.Single(x => x.Item == t[12].Id).Should().Match<ConnectionRow>(x => x.From == "X1:12" && x.To == "" && x.Side == "");
        rows.Select(x => x.Item).Distinct().Should().Equal(Enumerable.Range(1, 12).Select(i => t[i].Id), "ordre des bornes");
    }

    [Fact]
    public void Golden_X1_reports_bridge_joining_two_wired_potentials_only()
    {
        var (_, r, _, t) = Golden();
        r.Issues.Should().ContainSingle().Which.Should().Be(new TerminalIssue(TerminalIssueKind.BridgeJoinsPotentials,
            new[] { t[7].Id, t[8].Id }.MinBy(i => i.Value), "X1 « B2 »"));
    }

    [Fact]
    public void Component_list_shows_targets_through_the_terminal_side()
    {
        var (_, r, _, _) = Golden();
        var q1 = r.Components.Single(c => c.Title == "Q1");
        q1.Rows.Should().ContainSingle().Which.Should().Match<ConnectionRow>(x => x.From == "Q1:2" && x.To == "X1:1");
        r.Components.Single(c => c.Title == "M1").Rows.Single().To.Should().Be("X1:1");
    }

    [Fact]
    public void Link_anomalies_reserved_wired_wrong_role_missing_and_twice()
    {
        var f = F();
        var x = Strip("X1");
        var s = S(f, Term, 50, 100);
        var coil = S(f, Coil, 100, 100, "K1");
        var dev = S(f, Dev, 50, 70, "Q1");
        var reserved = T(x, L(s)) with { Number = "1", Reserved = true, Order = 1 };
        var twice = T(x, L(s, "2")) with { Number = "2", Order = 2 };
        var wrong = T(x, L(coil)) with { Number = "3" };
        var missing = T(x, L(S(f, Term, 0, 0))) with { Number = "4" };
        var badPin = T(x, L(s, "9")) with { Number = "5" };
        var es = new List<Entity> { f, x, s, coil, dev, reserved, twice, wrong, missing, badPin, W(f, 50, 80, 50, 95) };
        var issues = ConnectionLists.Build(es, Catalog, Pots(es)).Issues;
        issues.Select(i => (i.Kind, i.Subject)).Should().BeEquivalentTo(new[]
        {
            (TerminalIssueKind.MissingSymbol, missing.Id), (TerminalIssueKind.MissingSymbol, badPin.Id),
            (TerminalIssueKind.WrongSymbolRole, wrong.Id), (TerminalIssueKind.SymbolLinkedTwice, twice.Id),
            (TerminalIssueKind.ReservedTerminalWired, reserved.Id),
        });
    }

    [Fact]
    public void Build_is_invariant_under_permutation()
    {
        var (es, _, _, _) = Golden();
        string Canon(ConnectionReport r) => string.Join("\n", r.Strips.Concat(r.Cables).Concat(r.Components).SelectMany(l => l.Rows.Select(x => $"{l.Title}|{x}")))
            + string.Join(";", r.Issues);
        var reference = Canon(ConnectionLists.Build(es, Catalog, Pots(es)));
        var shuffled = es.OrderBy(_ => Guid.NewGuid()).ToList();
        Canon(ConnectionLists.Build(shuffled, Catalog, Pots(shuffled))).Should().Be(reference);
    }
}
