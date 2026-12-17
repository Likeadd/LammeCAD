using FluentAssertions;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Terminals;
using Xunit;
using static LammeCAD.Domain.Tests.Terminals.ElecKit;

namespace LammeCAD.Domain.Tests.Terminals;

/// <summary>Spec 14 A7 : cohérence fil↔borne, un cas positif et un négatif pour T1, T2 et T3 (+ T5).</summary>
public class TerminalCoherenceTests
{
    private static IReadOnlyList<TerminalIssue> Run(List<Entity> es) => TerminalCoherence.Run(es, Catalog, Pots(es));

    [Fact]
    public void T1_terminal_symbol_designated_by_no_level()
    {
        var f = F();
        var x1 = Strip("X1");
        var free = S(f, Term, 50, 100);
        var used = S(f, Term, 80, 100);
        var es = new List<Entity> { f, x1, free, used, T(x1, L(used)) with { Number = "1" } };
        var issues = Run(es);
        issues.Should().ContainSingle(i => i.Kind == TerminalIssueKind.UnmanagedTerminalSymbol).Which.Subject.Should().Be(free.Id);

        // négatif : tous les symboles sont désignés
        es.Add(T(x1, L(free)) with { Number = "2" });
        Run(es).Should().NotContain(i => i.Kind == TerminalIssueKind.UnmanagedTerminalSymbol);
    }

    [Fact]
    public void T1_ignores_generated_symbols()
    {
        var f = F();
        var gen = S(f, Term, 50, 100) with { Layer = "gen.terminals" };
        Run(new List<Entity> { f, gen }).Should().NotContain(i => i.Kind == TerminalIssueKind.UnmanagedTerminalSymbol);
    }

    private static (List<Entity> Es, Terminal T) OnEarth(TerminalKind kind, bool earth)
    {
        var f = F();
        var x1 = Strip("X1");
        var s = S(f, Term, 50, 100);
        var t = T(x1, L(s)) with { Number = "1", Kind = kind };
        var es = new List<Entity> { f, x1, s, t };
        if (earth) es.AddRange(new Entity[] { S(f, Pe, 50, 85), W(f, 50, 85, 50, 95) });
        else es.AddRange(new Entity[] { S(f, Dev, 50, 70, "Q1"), W(f, 50, 80, 50, 95) });
        return (es, t);
    }

    [Theory]
    [InlineData(TerminalKind.Protective, false, true)]    // borne PE sur un potentiel non PE
    [InlineData(TerminalKind.Feedthrough, true, true)]    // potentiel PE traversant une borne non protectrice
    [InlineData(TerminalKind.Protective, true, false)]
    [InlineData(TerminalKind.Feedthrough, false, false)]
    public void T2_protective_terminal_and_earth_potential(TerminalKind kind, bool earth, bool flagged)
    {
        var (es, t) = OnEarth(kind, earth);
        var issues = Run(es).Where(i => i.Kind == TerminalIssueKind.ProtectiveTerminalMismatch).ToList();
        if (flagged) issues.Should().ContainSingle().Which.Subject.Should().Be(t.Id);
        else issues.Should().BeEmpty();
    }

    [Fact]
    public void T2_an_unwired_protective_terminal_is_not_a_mismatch()
    {
        var f = F();
        var x1 = Strip("X1");
        var s = S(f, Term, 50, 100);
        var es = new List<Entity> { f, x1, s, T(x1, L(s)) with { Number = "1", Kind = TerminalKind.Protective } };
        Run(es).Should().NotContain(i => i.Kind == TerminalIssueKind.ProtectiveTerminalMismatch);
    }

    [Fact]
    public void T3_displayed_tag_different_from_the_strip_tag()
    {
        var f = F();
        var x1 = Strip("X1");
        var stale = S(f, Term, 50, 100, "X9");
        var ok = S(f, Term, 70, 100, "X1");
        var blank = S(f, Term, 90, 100);
        var t = T(x1, L(stale)) with { Number = "1" };
        var es = new List<Entity> { f, x1, stale, ok, blank, t, T(x1, L(ok)) with { Number = "2" }, T(x1, L(blank)) with { Number = "3" } };
        Run(es).Where(i => i.Kind == TerminalIssueKind.SymbolTagMismatch).Should().ContainSingle().Which.Subject.Should().Be(t.Id);
    }

    [Fact]
    public void T5_single_level_jumper_is_reported_and_T4_reuses_the_connection_report()
    {
        var (es, _, t, _) = GoldenX1();
        var broken = es.Select(e => e.Id == t[4].Id ? t[4] with { Levels = ValueList.Of(new TerminalLevel { Jumper = "C1" }) } : e).ToList();
        Run(broken).Should().Contain(i => i.Kind == TerminalIssueKind.InvalidJumper && i.Subject == t[4].Id);
        // X1:12 est réservée et non raccordée dans le jeu doré ; X1:1 raccordée : rien de relayé de plus
        Run(es).Should().NotContain(i => i.Kind == TerminalIssueKind.InvalidJumper);
    }

    [Fact]
    public void Run_does_not_modify_its_input_and_is_deterministic()
    {
        var (es, _, _, _) = GoldenX1();
        var copy = es.ToList();
        var a = Run(es);
        es.Should().Equal(copy);
        Run(es.OrderBy(_ => Guid.NewGuid()).ToList()).Should().Equal(a);
    }

    [Fact]
    public void T6_a_side_with_more_wires_than_allowed_is_reported()
    {
        var (es, _, t, f) = GoldenX1();
        es[es.IndexOf(t[1])] = t[1] with { MaxWiresPerSide = 1 };
        Run(es).Should().NotContain(i => i.Kind == TerminalIssueKind.TooManyWires, "un seul fil par côté");
        // deuxième raccordement sur le côté A de la borne 1 : Q9 (x = 30) relié à la broche haute (50, 95)
        es.AddRange(new Entity[] { S(f, Dev, 30, 70, "Q9"), W(f, 30, 80, 30, 95), W(f, 30, 95, 50, 95) });
        Run(es).Should().ContainSingle(i => i.Kind == TerminalIssueKind.TooManyWires && i.Subject == t[1].Id)
            .Which.Detail.Should().Contain("2 fils pour 1");
    }
}
