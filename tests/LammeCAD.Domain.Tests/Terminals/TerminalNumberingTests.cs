using FluentAssertions;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Terminals;
using Xunit;
using static LammeCAD.Domain.Tests.Terminals.ElecKit;

namespace LammeCAD.Domain.Tests.Terminals;

public class TerminalNumberingTests
{
    private static Dictionary<EntityId, string> NumbersAfter(TerminalNumberPlan plan, IEnumerable<Entity> es) =>
        plan.ApplyTo(es).OfType<Terminal>().ToDictionary(t => t.Id, t => t.Number);

    [Fact]
    public void Golden_X1_twelve_terminals_numbered_in_schematic_order_with_levels_and_bridges()
    {
        var (es, x1, t, _) = GoldenX1();
        var plan = TerminalNumbering.Plan(es);
        var n = NumbersAfter(plan, es);
        for (int i = 1; i <= 12; i++) n[t[i].Id].Should().Be(i.ToString(), $"borne {i}");
        plan.Changes.Should().HaveCount(12);
        plan.Issues.Should().BeEmpty();

        var after = plan.ApplyTo(es).ToList();
        var t5 = after.OfType<Terminal>().Single(x => x.Id == t[5].Id);
        TerminalNumbering.Designation(x1, t5, 1).Should().Be("X1:5.1");
        TerminalNumbering.Designation(x1, t5, 2).Should().Be("X1:5.2");
        TerminalNumbering.Designation(x1, after.OfType<Terminal>().Single(x => x.Id == t[3].Id)).Should().Be("X1:3");
        TerminalNumbering.Ordered(after, x1.Id).Select(x => x.Number).Should().Equal(Enumerable.Range(1, 12).Select(i => i.ToString()));
        TerminalNumbering.Plan(after).IsEmpty.Should().BeTrue("idempotence");
    }

    [Theory]
    [InlineData("1", 0, "1")]
    [InlineData("1", 9, "10")]
    [InlineData("09", 1, "10")]
    [InlineData("007", 1, "008")]
    [InlineData("X9", 1, "X10")]
    [InlineData("A", 1, "B")]
    [InlineData("Z", 1, "AA")]
    [InlineData("AZ", 1, "BA")]
    [InlineData("pe", 1, "pf")]
    [InlineData("", 2, "3")]
    [InlineData("  ", 0, "1")]
    [InlineData("X-", 1, "X-2")]
    [InlineData("99999999999999999999", 1, "100000000000000000000")]
    public void Increment_follows_the_spec(string name, int by, string expected) =>
        TerminalNumbering.Increment(name, by).Should().Be(expected);

    [Fact]
    public void Increment_rejects_negative_steps() =>
        FluentActions.Invoking(() => TerminalNumbering.Increment("1", -1)).Should().Throw<ArgumentOutOfRangeException>();

    [Fact]
    public void Level_names_increment_from_the_previous_level()
    {
        var x = Strip("X1");
        var t = T(x, L(name: "A"), L(), L()) with { Number = "4" };
        Enumerable.Range(1, 3).Select(i => TerminalNumbering.LevelName(t, i)).Should().Equal("A", "B", "C");
        T(x, L(), L(), L(name: "9"), L()).Levels.Count.Should().Be(4);
        var u = T(x, L(), L(), L(name: "9"), L());
        Enumerable.Range(1, 4).Select(i => TerminalNumbering.LevelName(u, i)).Should().Equal("1", "2", "9", "10");
        TerminalNumbering.Designation(x, t, 3).Should().Be("X1:4.C");
        TerminalNumbering.Designation(null, T(x)).Should().Be("?:?");
        FluentActions.Invoking(() => TerminalNumbering.LevelName(t, 4)).Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void Locked_numbers_are_kept_and_skipped_and_blank_locks_lock_nothing()
    {
        var x = Strip("X1");
        var a = T(x) with { Order = 1 };
        var b = T(x) with { Order = 2, Number = "2", NumberLocked = true };
        var c = T(x) with { Order = 3, Number = "1", NumberLocked = true };
        var d = T(x) with { Order = 4, Number = " ", NumberLocked = true };
        var es = new List<Entity> { x, a, b, c, d };
        var n = NumbersAfter(TerminalNumbering.Plan(es), es);
        n[a.Id].Should().Be("3");
        n[b.Id].Should().Be("2");
        n[c.Id].Should().Be("1");
        n[d.Id].Should().Be("4");
    }

    [Fact]
    public void Keep_mode_keeps_free_existing_numbers_first_wins()
    {
        var x = Strip("X1", "10");
        var a = T(x) with { Order = 1, Number = "12" };
        var b = T(x) with { Order = 2, Number = "12" };
        var c = T(x) with { Order = 3 };
        var es = new List<Entity> { x, a, b, c };
        var n = NumbersAfter(TerminalNumbering.Plan(es, renumberExisting: false), es);
        n[a.Id].Should().Be("12");
        n[b.Id].Should().Be("10");
        n[c.Id].Should().Be("11");
        NumbersAfter(TerminalNumbering.Plan(es), es).Values.Order().Should().Equal("10", "11", "12");
    }

    [Fact]
    public void Undrawn_terminals_follow_drawn_ones_and_Order_wins_over_schematic()
    {
        var f = F();
        var x = Strip("X1");
        var s1 = S(f, Term, 300, 100);
        var s2 = S(f, Term, 50, 100);
        var right = T(x, L(s1));
        var left = T(x, L(s2));
        var undrawn = T(x);
        var forced = T(x) with { Order = -1 };
        var es = new List<Entity> { f, x, s1, s2, right, left, undrawn, forced };
        TerminalNumbering.Ordered(es, x.Id).Select(t => t.Id).Should().Equal(forced.Id, left.Id, right.Id, undrawn.Id);
    }

    [Fact]
    public void Duplicate_locked_numbers_and_duplicate_strip_tags_are_reported()
    {
        var x = Strip("X1");
        var y = Strip("X1");
        var a = T(x) with { Number = "1", NumberLocked = true };
        var b = T(x) with { Number = "1", NumberLocked = true };
        var orphan = T(Strip("X9"));
        var issues = TerminalNumbering.Plan(new Entity[] { x, y, a, b, orphan }).Issues;
        issues.Where(i => i.Kind == TerminalIssueKind.DuplicateNumber).Select(i => i.Subject).Should().BeEquivalentTo(new[] { a.Id, b.Id });
        issues.Where(i => i.Kind == TerminalIssueKind.DuplicateStripTag).Should().HaveCount(2);
        issues.Should().Contain(i => i.Kind == TerminalIssueKind.MissingStrip && i.Subject == orphan.Id);
    }

    [Fact]
    public void Invalid_bridges_are_detected()
    {
        var x = Strip("X1");
        var single = T(x, L(bridge: "S")) with { Order = 1, Number = "1" };
        var lv1 = T(x, L(bridge: "LV"), L()) with { Order = 2, Number = "2" };
        var lv2 = T(x, L(), L(bridge: "LV")) with { Order = 3, Number = "3" };
        var pe = T(x, L(bridge: "PE")) with { Order = 4, Number = "4", Kind = TerminalKind.Protective };
        var nope = T(x, L(bridge: "PE")) with { Order = 5, Number = "5" };
        // P1 = 6..8, P2 = 7..9 : chevauchement ; P3 = 10, 12 saute 11 (admis)
        var t6 = T(x, L(bridge: "P1")) with { Order = 6, Number = "6" };
        var t7 = T(x, L(bridge: "P2")) with { Order = 7, Number = "7" };
        var t8 = T(x, L(bridge: "P1")) with { Order = 8, Number = "8" };
        var t9 = T(x, L(bridge: "P2")) with { Order = 9, Number = "9" };
        var t10 = T(x, L(bridge: "P3")) with { Order = 10, Number = "10" };
        var t11 = T(x) with { Order = 11, Number = "11" };
        var t12 = T(x, L(bridge: "P3")) with { Order = 12, Number = "12" };
        var issues = TerminalNumbering.Check(new Entity[] { x, single, lv1, lv2, pe, nope, t6, t7, t8, t9, t10, t11, t12 })
            .Where(i => i.Kind == TerminalIssueKind.InvalidBridge).Select(i => i.Detail).ToList();
        issues.Should().Contain("X1 « S » : une seule borne");
        issues.Should().Contain("X1 « LV » : niveaux différents");
        issues.Should().Contain("X1 « PE » : PE et non PE");
        issues.Should().Contain("X1 « P1 » : chevauche « P2 »");
        issues.Should().Contain("X1 « P2 » : chevauche « P1 »");
        issues.Should().NotContain(d => d.Contains("P3"));
    }

    [Fact]
    public void Duplicate_ids_violate_the_contract()
    {
        var x = Strip("X1");
        FluentActions.Invoking(() => TerminalNumbering.Plan(new Entity[] { x, x })).Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Duplicate_level_names_are_reported()
    {
        var x = Strip("X1");
        var t = T(x, L(name: "1"), L(name: "1"), L(name: "9"), L()) with { Number = "1" };
        var ok = T(x, L(name: "A"), L()) with { Number = "2" };
        TerminalNumbering.Check(new Entity[] { x, t, ok }).Should().ContainSingle()
            .Which.Should().Be(new TerminalIssue(TerminalIssueKind.DuplicateLevelName, t.Id, "X1:1.1"));
    }
}
