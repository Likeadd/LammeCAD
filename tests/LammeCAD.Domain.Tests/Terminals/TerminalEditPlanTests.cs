using FluentAssertions;
using FsCheck;
using FsCheck.Xunit;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Terminals;
using Xunit;
using static LammeCAD.Domain.Tests.Terminals.ElecKit;
using Random = System.Random;

namespace LammeCAD.Domain.Tests.Terminals;

/// <summary>Spec 14 L3-a : ponts, cavaliers, réordonnancement, numérotation par bornier (A1-A5, A9).</summary>
public class TerminalEditPlanTests
{
    /// <summary>Bornier X1 de 5 bornes sans symbole : numéros 1-5, ordre imposé 1-5.</summary>
    private static (List<Entity> Es, TerminalStrip X1, Terminal[] T) Plain()
    {
        var x1 = Strip("X1");
        var es = new List<Entity> { x1 };
        var t = new Terminal[6];
        for (int i = 1; i <= 5; i++)
        {
            t[i] = T(x1) with { Number = i.ToString(), Order = i };
            es.Add(t[i]);
        }
        return (es, x1, t);
    }

    private static List<Entity> Apply(List<Entity> es, TerminalEditPlan plan)
    {
        var map = plan.Edits.ToDictionary(e => e.Terminal, e => e.After);
        return es.Select(e => e is Terminal t && map.TryGetValue(t.Id, out var a) ? a : e).ToList();
    }

    private static string[] Numbers(List<Entity> es, TerminalStrip s) => TerminalNumbering.Ordered(es, s.Id).Select(t => t.Number).ToArray();

    [Fact]
    public void A1_bridge_on_three_terminals_changes_three_and_takes_the_first_free_label()
    {
        var (es, _, t) = Plain();
        var plan = BridgePlan.Add(es, new[] { t[1].Id, t[2].Id, t[3].Id }, 1);
        plan.IsRefused.Should().BeFalse();
        plan.Edits.Should().HaveCount(3);
        plan.Edits.Select(e => e.After.Levels[0].Bridge).Should().OnlyContain(l => l == "P1");
        plan.Issues.Should().BeEmpty();
        plan.Edits.Select(e => e.Terminal.Value).Should().BeInAscendingOrder();

        var next = BridgePlan.Add(Apply(es, plan), new[] { t[4].Id, t[5].Id }, 1);
        next.Edits.Should().OnlyContain(e => e.After.Levels[0].Bridge == "P2");
    }

    [Fact]
    public void A2_overlapping_bridge_is_refused_and_so_are_invalid_requests()
    {
        var (es, x1, t) = Plain();
        var withP1 = Apply(es, BridgePlan.Add(es, new[] { t[1].Id, t[3].Id }, 1));   // étendue 1-3
        var overlap = BridgePlan.Add(withP1, new[] { t[2].Id, t[4].Id }, 1);      // étendue 2-4 : chevauchement
        overlap.IsRefused.Should().BeTrue();
        overlap.Edits.Should().BeEmpty();
        overlap.Refusals.Should().Contain(r => r.Contains("chevauche"));
        BridgePlan.Add(withP1, new[] { t[3].Id, t[4].Id }, 1).Refusals.Should().ContainSingle().Which.Should().Contain("déjà dans le pont");

        BridgePlan.Add(withP1, new[] { t[4].Id }, 1).IsRefused.Should().BeTrue("un seul membre");
        BridgePlan.Add(withP1, new[] { t[4].Id, t[5].Id }, 2).IsRefused.Should().BeTrue("niveau absent");
        BridgePlan.Add(withP1, new[] { t[4].Id, t[5].Id }, 1, "P1").IsRefused.Should().BeTrue("label déjà utilisé");
        BridgePlan.Add(withP1, new[] { t[4].Id, t[5].Id }, 1, new string('x', 65)).IsRefused.Should().BeTrue("label trop long");
        BridgePlan.Add(withP1, new[] { t[4].Id, t[5].Id }, 1, "a\tb").IsRefused.Should().BeTrue("caractère de contrôle");

        var reserved = es.Select(e => e.Id == t[5].Id ? t[5] with { Reserved = true } : e).ToList();
        BridgePlan.Add(reserved, new[] { t[4].Id, t[5].Id }, 1).Refusals.Should().ContainSingle().Which.Should().Contain("réserve");

        var pe = es.Select(e => e.Id == t[5].Id ? t[5] with { Kind = TerminalKind.Protective } : e).ToList();
        BridgePlan.Add(pe, new[] { t[4].Id, t[5].Id }, 1).Refusals.Should().ContainSingle().Which.Should().Contain("PE");

        var x2 = Strip("X2");
        var other = T(x2) with { Number = "1" };
        BridgePlan.Add(es.Concat(new Entity[] { x2, other }).ToList(), new[] { t[4].Id, other.Id }, 1).IsRefused.Should().BeTrue("deux borniers");
        _ = x1;
    }

    [Fact]
    public void Bridge_remove_clears_every_level_with_the_label_and_refuses_an_unknown_one()
    {
        var (es, x1, t) = Plain();
        var withP1 = Apply(es, BridgePlan.Add(es, new[] { t[1].Id, t[2].Id }, 1));
        var rm = BridgePlan.Remove(withP1, x1.Id, "P1");
        rm.Edits.Should().HaveCount(2);
        Apply(withP1, rm).OfType<Terminal>().Should().OnlyContain(x => x.Levels[0].Bridge == "");
        BridgePlan.Remove(withP1, x1.Id, "Z9").IsRefused.Should().BeTrue();
    }

    [Fact]
    public void A3_jumper_between_two_potentials_is_applied_and_reports_it_while_a_dry_one_does_not()
    {
        var (es, x1, t, _) = GoldenX1();
        // X1:1 (→ Q1) et X1:7 (→ Q2) : deux potentiels raccordés ; X1:4 et X1:6 ne sont pas raccordées
        var pots = Pots(es);
        var joined = JumperPlan.Add(es, new[] { (t[1].Id, 1), (t[7].Id, 1) }, null, Catalog, pots);
        joined.IsRefused.Should().BeFalse();
        joined.Edits.Should().HaveCount(2);
        joined.Edits.Should().OnlyContain(e => e.After.Levels[0].Jumper == "C1");
        joined.Issues.Should().Contain(i => i.Kind == TerminalIssueKind.JumperJoinsPotentials);

        var dry = JumperPlan.Add(es, new[] { (t[4].Id, 1), (t[6].Id, 1) }, "J", Catalog, pots);
        dry.Issues.Should().NotContain(i => i.Kind == TerminalIssueKind.JumperJoinsPotentials);

        // un cavalier ne modifie ni fil ni potentiel : mêmes potentiels après application
        var after = Apply(es, joined);
        Pots(after).Potentials.Select(p => p.Members.Count).Should().Equal(pots.Potentials.Select(p => p.Members.Count));
        _ = x1;
    }

    [Fact]
    public void Jumper_rules_one_member_pe_mix_level_already_taken_and_overlap_allowed()
    {
        var (es, x1, t) = Plain();
        JumperPlan.Add(es, new[] { (t[1].Id, 1) }, null).IsRefused.Should().BeTrue("un seul membre");
        JumperPlan.Add(es, new[] { (t[1].Id, 1), (t[1].Id, 1) }, null).IsRefused.Should().BeTrue("doublon = un seul membre");
        JumperPlan.Add(es, new[] { (t[1].Id, 1), (t[2].Id, 3) }, null).IsRefused.Should().BeTrue("niveau absent");
        var pe = es.Select(e => e.Id == t[2].Id ? t[2] with { Kind = TerminalKind.Protective } : e).ToList();
        JumperPlan.Add(pe, new[] { (t[1].Id, 1), (t[2].Id, 1) }, null).IsRefused.Should().BeTrue("PE et non PE");

        var withC1 = Apply(es, JumperPlan.Add(es, new[] { (t[1].Id, 1), (t[3].Id, 1) }, null));
        JumperPlan.Add(withC1, new[] { (t[3].Id, 1), (t[4].Id, 1) }, null).IsRefused.Should().BeTrue("niveau déjà dans un cavalier");
        // chevauchement autorisé : t2-t5 englobe t1-t3 sur d'autres niveaux ; label suivant libre
        var two = es.Select(e => e is Terminal x ? x with { Levels = ValueList.Of(new TerminalLevel(), new TerminalLevel()) } : e).ToList();
        var first = JumperPlan.Add(two, new[] { (t[1].Id, 1), (t[4].Id, 1) }, null);
        var second = JumperPlan.Add(Apply(two, first), new[] { (t[2].Id, 1), (t[5].Id, 2) }, null);
        second.IsRefused.Should().BeFalse();
        second.Edits.SelectMany(e => e.After.Levels.Select(l => l.Jumper)).Should().Contain("C2");

        var rm = JumperPlan.Remove(withC1, x1.Id, "C1");
        Apply(withC1, rm).OfType<Terminal>().SelectMany(x => x.Levels).Should().OnlyContain(l => l.Jumper == "");
        JumperPlan.Remove(withC1, x1.Id, "C9").IsRefused.Should().BeTrue();
    }

    [Fact]
    public void A4_move_puts_the_terminal_first_with_orders_10_20_and_keeps_numbers()
    {
        var (es, x1, t) = Plain();
        var plan = TerminalOrderPlan.Move(es, x1.Id, new[] { t[5].Id }, 0, false);
        plan.IsRefused.Should().BeFalse();
        var after = Apply(es, plan);
        Numbers(after, x1).Should().Equal("5", "1", "2", "3", "4");
        TerminalNumbering.Ordered(after, x1.Id).Select(x => x.Order).Should().Equal(10, 20, 30, 40, 50);
        plan.Edits.Should().HaveCount(5, "tous les Order changent (1..5 devient 10..50)");

        // rejouer sur l'état obtenu : rien à faire (seules les bornes dont Order change sont listées)
        TerminalOrderPlan.Move(after, x1.Id, new[] { t[5].Id }, 0, false).IsEmpty.Should().BeTrue();
        // plusieurs bornes : ordre relatif conservé
        Numbers(Apply(es, TerminalOrderPlan.Move(es, x1.Id, new[] { t[4].Id, t[2].Id }, 2, false)), x1).Should().Equal("1", "3", "2", "4", "5");
    }

    [Fact]
    public void A4_move_that_breaks_a_bridge_is_refused_unless_it_is_dropped_and_listed()
    {
        var (es, x1, t) = Plain();
        es = Apply(es, BridgePlan.Add(es, new[] { t[1].Id, t[2].Id }, 1));
        es = Apply(es, BridgePlan.Add(es, new[] { t[3].Id, t[4].Id }, 1));
        // 1 3 2 4 : P1 (rangs 0-2) chevauche P2 (rangs 1-3)
        var refused = TerminalOrderPlan.Move(es, x1.Id, new[] { t[3].Id }, 1, false);
        refused.IsRefused.Should().BeTrue();
        refused.Refusals.Should().Contain(r => r.Contains("P1")).And.Contain(r => r.Contains("P2"));
        refused.Edits.Should().BeEmpty();

        var dropped = TerminalOrderPlan.Move(es, x1.Id, new[] { t[3].Id }, 1, true);
        dropped.IsRefused.Should().BeFalse();
        dropped.Notes.Should().Equal("pont « P1 » retiré", "pont « P2 » retiré");
        var after = Apply(es, dropped);
        after.OfType<Terminal>().SelectMany(x => x.Levels).Should().OnlyContain(l => l.Bridge == "");
        dropped.Issues.Should().BeEmpty();

        // un pont qui reste sans chevauchement n'est pas rompu
        TerminalOrderPlan.Move(es, x1.Id, new[] { t[5].Id }, 0, false).IsRefused.Should().BeFalse();
    }

    [Fact]
    public void Move_refuses_unknown_terminals_bad_ranks_and_unknown_strip()
    {
        var (es, x1, t) = Plain();
        TerminalOrderPlan.Move(es, x1.Id, Array.Empty<EntityId>(), 0, false).IsRefused.Should().BeTrue();
        TerminalOrderPlan.Move(es, x1.Id, new[] { EntityId.New() }, 0, false).IsRefused.Should().BeTrue();
        TerminalOrderPlan.Move(es, x1.Id, new[] { t[1].Id }, 5, false).IsRefused.Should().BeTrue("4 bornes restantes : rang max 4");
        TerminalOrderPlan.Move(es, x1.Id, new[] { t[1].Id }, -1, false).IsRefused.Should().BeTrue();
        TerminalOrderPlan.Move(es, EntityId.New(), new[] { t[1].Id }, 0, false).IsRefused.Should().BeTrue();
        TerminalOrderPlan.Move(es, x1.Id, new[] { t[1].Id }, 4, false).IsRefused.Should().BeFalse();
    }

    [Property(MaxTest = 100)]
    public Property A5_numbering_restricted_to_strips_equals_the_full_plan_filtered(DoNotSize<int> seed)
    {
        var r = new Random(seed.Item);
        var es = TerminalPropertyTests.Scenario(r);
        var chosen = es.OfType<TerminalStrip>().Where(_ => r.Next(2) == 0).Select(s => s.Id).ToHashSet();
        bool renumber = r.Next(2) == 0;
        var stripOf = es.OfType<Terminal>().ToDictionary(t => t.Id, t => t.StripId);
        var full = TerminalNumbering.Plan(es, renumber).Changes.Where(c => chosen.Contains(stripOf[c.Terminal])).ToList();
        var restricted = TerminalNumbering.Plan(es, renumber, chosen).Changes.ToList();
        return (restricted.SequenceEqual(full)).ToProperty().Label($"graine {seed.Item}");
    }

    [Fact]
    public void A9_plans_are_invariant_under_permutation_of_the_entities()
    {
        var (es, x1, t) = Plain();
        string Canon(TerminalEditPlan p) => string.Join(";", p.Edits.Select(e => $"{e.Terminal.Value}:{e.After.Order}:{e.After.Levels[0].Bridge}")) + "|" + string.Join(";", p.Issues) + "|" + string.Join(";", p.Refusals);
        var shuffled = es.OrderBy(_ => Guid.NewGuid()).ToList();
        var ids = new[] { t[1].Id, t[2].Id, t[3].Id };
        Canon(BridgePlan.Add(shuffled, ids.Reverse().ToList(), 1)).Should().Be(Canon(BridgePlan.Add(es, ids, 1)));
        Canon(TerminalOrderPlan.Move(shuffled, x1.Id, new[] { t[5].Id }, 0, false)).Should().Be(Canon(TerminalOrderPlan.Move(es, x1.Id, new[] { t[5].Id }, 0, false)));
        Canon(JumperPlan.Add(shuffled, new[] { (t[1].Id, 1), (t[3].Id, 1) }, null)).Should().Be(Canon(JumperPlan.Add(es, new[] { (t[3].Id, 1), (t[1].Id, 1) }, null)));
    }

    [Fact]
    public void Review_M1_orphan_bridge_of_another_strip_does_not_block_a_bridge_here()
    {
        var (es, _, t) = Plain();
        var x2 = Strip("X2");
        es.Add(x2);
        es.Add(T(x2, L(bridge: "P1")) with { Number = "1", Order = 1 });          // pont P1 orphelin (une seule borne)
        var def = BridgePlan.Add(es, new[] { t[1].Id, t[2].Id }, 1);
        def.IsRefused.Should().BeFalse(def.Refusals.FirstOrDefault());
        def.Edits.Should().OnlyContain(e => e.After.Levels[0].Bridge == "P1");
        BridgePlan.Add(es, new[] { t[3].Id, t[4].Id }, 1, "P1").IsRefused.Should().BeFalse("label explicite : l'autre bornier ne compte pas");
    }

    [Fact]
    public void Plans_never_touch_anything_but_terminals_and_leave_the_input_untouched()
    {
        var (es, _, t) = Plain();
        var copy = es.ToList();
        var plan = BridgePlan.Add(es, new[] { t[1].Id, t[2].Id }, 1);
        es.Should().Equal(copy);
        plan.Edits.Should().OnlyContain(e => e.Before.StripId == e.After.StripId && e.Before.Number == e.After.Number && e.Before.Order == e.After.Order);
    }
}
