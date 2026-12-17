using FluentAssertions;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Terminals;
using Xunit;
using static LammeCAD.Domain.Tests.Terminals.ElecKit;

namespace LammeCAD.Domain.Tests.Terminals;

/// <summary>ADR-0023 : emplacements de pont, cavaliers → ponts, étages, renumérotation partielle, méthodes par racine, configurations de folio.</summary>
public class TerminalV6Tests
{
    private static (List<Entity> Es, TerminalStrip X1, Terminal[] T) Plain(int n = 5, int levels = 1, int ranks = 1)
    {
        var x1 = Strip("X1");
        var es = new List<Entity> { x1 };
        var t = new Terminal[n + 1];
        for (int i = 1; i <= n; i++)
        {
            t[i] = T(x1, Enumerable.Range(0, levels).Select(_ => new TerminalLevel()).ToArray())
                with { Number = i.ToString(), Order = i, BridgeRanksLeft = ranks, BridgeRanksRight = ranks };
            es.Add(t[i]);
        }
        return (es, x1, t);
    }

    private static List<Entity> Apply(List<Entity> es, TerminalEditPlan plan)
    {
        plan.IsRefused.Should().BeFalse(string.Join(" ; ", plan.Refusals));
        var map = plan.Edits.ToDictionary(e => e.Terminal, e => e.After);
        return es.Select(e => e is Terminal t && map.TryGetValue(t.Id, out var a) ? a : e).ToList();
    }

    private static Terminal Get(List<Entity> es, Terminal t) => es.OfType<Terminal>().Single(x => x.Id == t.Id);

    [Fact]
    public void Slots_parse_describe_and_keep_l1_in_the_historic_field()
    {
        BridgeSlots.All.Should().Equal("L1", "R1", "L2", "R2", "L3", "R3", "L4", "R4");
        BridgeSlots.TryParse("R3", out var side, out var rank).Should().BeTrue();
        (side, rank).Should().Be((BridgeSide.Right, 3));
        BridgeSlots.TryParse("L5", out _, out _).Should().BeFalse();
        BridgeSlots.TryParse("X1", out _, out _).Should().BeFalse();
        BridgeSlots.Describe("L2").Should().Be("gauche 2");

        var l = new TerminalLevel().WithBridge("L1", "P1").WithBridge("R2", "P2");
        l.Bridge.Should().Be("P1");
        l.ExtraBridges.TryGetValue("R2", out var p2).Should().BeTrue();
        p2.Should().Be("P2");
        l.Bridges().Should().BeEquivalentTo(new[] { ("L1", "P1"), ("R2", "P2") });
        l.WithBridge("R2", "").ExtraBridges.Should().BeEmpty();

        var t = new Terminal { Id = EntityId.New(), StripId = EntityId.New(), BridgeRanksLeft = 2, BridgeRanksRight = 1 };
        t.HasSlot("L2").Should().BeTrue();
        t.HasSlot("R2").Should().BeFalse();
    }

    [Fact]
    public void Bridges_in_different_slots_may_overlap_but_not_in_the_same_slot()
    {
        var (es, _, t) = Plain(ranks: 2);
        var a = Apply(es, BridgePlan.Add(es, new[] { t[1].Id, t[3].Id }, 1));
        BridgePlan.Add(a, new[] { t[2].Id, t[4].Id }, 1).IsRefused.Should().BeTrue("même emplacement L1");
        var b = Apply(a, BridgePlan.Add(a, new[] { t[2].Id, t[4].Id }, 1, slot: "R1"));
        Get(b, t[2]).Levels[0].BridgeAt("R1").Should().Be("P2");
        Get(b, t[3]).Levels[0].Bridge.Should().Be("P1");
        TerminalNumbering.Check(b).Should().NotContain(i => i.Kind == TerminalIssueKind.InvalidBridge);
        TerminalNumbering.BridgeSpans(TerminalNumbering.Ordered(b, t[1].StripId)).Select(s => (s.Label, s.Slot)).Should().BeEquivalentTo(new[] { ("P1", "L1"), ("P2", "R1") });
    }

    [Fact]
    public void A_slot_beyond_a_terminal_capacity_is_refused()
    {
        var (es, _, t) = Plain(ranks: 1);
        var plan = BridgePlan.Add(es, new[] { t[1].Id, t[2].Id }, 1, slot: "L2");
        plan.IsRefused.Should().BeTrue();
        BridgePlan.Add(es, new[] { t[1].Id, t[2].Id }, 1, slot: "Z9").IsRefused.Should().BeTrue();
    }

    [Fact]
    public void Removing_a_bridge_clears_it_in_every_slot()
    {
        var (es, x1, t) = Plain(ranks: 2);
        var a = Apply(es, BridgePlan.Add(es, new[] { t[1].Id, t[2].Id }, 1, slot: "L2"));
        var b = Apply(a, BridgePlan.Remove(a, x1.Id, "P1"));
        Get(b, t[1]).Levels[0].ExtraBridges.Should().BeEmpty();
    }

    [Fact]
    public void Jumpers_become_bridges_in_the_first_free_slot_and_unconvertible_ones_are_explained()
    {
        var (es, x1, t) = Plain(n: 4, levels: 2, ranks: 1);
        var a = Apply(es, BridgePlan.Add(es, new[] { t[1].Id, t[2].Id }, 1));                           // P1 en L1, niveau 1
        a = Apply(a, JumperPlan.Add(a, new[] { (t[1].Id, 1), (t[2].Id, 1) }));                         // cavalier sur le même niveau
        a = Apply(a, JumperPlan.Add(a, new[] { (t[3].Id, 1), (t[4].Id, 2) }));                         // niveaux différents
        var plan = JumperPlan.ToBridges(a, x1.Id);
        var b = Apply(a, plan);
        Get(b, t[1]).Levels[0].BridgeAt("R1").Should().NotBeEmpty("L1 déjà pris : R1");
        Get(b, t[1]).Levels[0].Jumper.Should().BeEmpty();
        Get(b, t[3]).Levels[0].Jumper.Should().NotBeEmpty("laissé");
        plan.Notes.Should().Contain(n => n.Contains("niveaux différents"));

        var none = JumperPlan.ToBridges(es, x1.Id);
        none.IsRefused.Should().BeTrue();
    }

    [Fact]
    public void Jumper_conversion_is_refused_when_no_slot_is_free()
    {
        var (es, x1, t) = Plain(n: 2, ranks: 1);
        var a = Apply(es, BridgePlan.Add(es, new[] { t[1].Id, t[2].Id }, 1));
        a = Apply(a, BridgePlan.Add(a, new[] { t[1].Id, t[2].Id }, 1, slot: "R1"));
        a = Apply(a, JumperPlan.Add(a, new[] { (t[1].Id, 1), (t[2].Id, 1) }));
        var plan = JumperPlan.ToBridges(a, x1.Id);
        plan.IsRefused.Should().BeTrue();
        plan.Refusals.Should().Contain(r => r.Contains("aucun emplacement"));
    }

    [Theory]
    [InlineData(LevelOrder.PerTerminal, "1,2|1,2")]
    [InlineData(LevelOrder.AcrossTerminals, "1,2|3,4")]
    [InlineData(LevelOrder.ByLevel, "1,3|2,4")]
    public void Level_names_follow_the_strip_order(LevelOrder order, string expected)
    {
        var (es, x1, _) = Plain(n: 2, levels: 2);
        var ordered = TerminalNumbering.Ordered(es, x1.Id);
        var names = TerminalLevelNaming.Names(ordered, order, "1");
        string.Join("|", ordered.Select(t => string.Join(",", names[t.Id]))).Should().Be(expected);
        TerminalLevelNaming.Names(ordered, LevelOrder.PerTerminal, "A")[ordered[0].Id].Should().Equal("A", "B");
    }

    [Fact]
    public void Plan_levels_writes_names_and_skips_single_level_terminals()
    {
        var (es, x1, t) = Plain(n: 2, levels: 2);
        var single = T(x1) with { Number = "9", Order = 9 };
        es.Add(single);
        es[0] = x1 with { FirstLevel = "a", LevelOrder = LevelOrder.AcrossTerminals };
        var b = Apply(es, TerminalLevelNaming.PlanLevels(es, x1.Id));
        Get(b, t[2]).Levels.Select(l => l.Name).Should().Equal("c", "d");
        Get(b, single).Levels[0].Name.Should().BeEmpty();
        TerminalLevelNaming.PlanLevels(es, EntityId.New()).IsRefused.Should().BeTrue();
    }

    [Fact]
    public void Renumber_from_here_locks_the_tail_and_refuses_duplicates()
    {
        var (es, x1, t) = Plain(n: 4, levels: 2);
        var b = Apply(es, TerminalLevelNaming.RenumberFrom(es, t[3].Id, "10", "A"));
        TerminalNumbering.Ordered(b, x1.Id).Select(x => x.Number).Should().Equal("1", "2", "10", "11");
        Get(b, t[3]).NumberLocked.Should().BeTrue();
        Get(b, t[1]).NumberLocked.Should().BeFalse();
        Get(b, t[4]).Levels.Select(l => l.Name).Should().Equal("A", "B");
        Get(b, t[2]).Levels[0].Name.Should().BeEmpty("avant la borne de départ : inchangée");

        var dup = TerminalLevelNaming.RenumberFrom(es, t[3].Id, "1");
        dup.IsRefused.Should().BeTrue();
        dup.Refusals.Should().Contain(r => r.Contains("double"));
        TerminalLevelNaming.RenumberFrom(es, t[3].Id, "  ").IsRefused.Should().BeTrue();
    }

    [Fact]
    public void Root_defaults_round_trip_match_the_root_and_reject_bad_values()
    {
        var d = new StripRootDefaults { Root = "XP", FirstNumber = "101", Levels = 2, FirstLevel = "A", LevelOrder = LevelOrder.ByLevel, BridgeRanksLeft = 2, BridgeRanksRight = 3, MaxWiresPerSide = 2, Article = "REF-1" };
        d.Error().Should().BeNull();
        StripRootDefaults.Parse("XP", d.Format()).Should().Be(d);

        var settings = ValueMap.Empty.With(StripRootDefaults.Prefix + "XP", d.Format()).With(StripRootDefaults.Prefix + "X", "levels=99").With(StripRootDefaults.Prefix + "bad", "levels=1");
        StripRootDefaults.All(settings).Select(x => x.Root).Should().Equal("XP");
        StripRootDefaults.RootOf("-XP12").Should().Be("XP");
        StripRootDefaults.For(settings, "-XP12")!.FirstNumber.Should().Be("101");
        StripRootDefaults.For(settings, "X1").Should().BeNull("réglage X illisible");
        StripRootDefaults.For(settings, "XPA1").Should().BeNull("racine différente");

        FluentActions.Invoking(() => StripRootDefaults.Parse("XP", "foo=1")).Should().Throw<FormatException>();
        FluentActions.Invoking(() => StripRootDefaults.Parse("XP", "left=9")).Should().Throw<FormatException>();
        FluentActions.Invoking(() => StripRootDefaults.Parse("XP", "maxWires=51")).Should().Throw<FormatException>();
        (d with { Root = "xp" }).Error().Should().NotBeNull();
        (d with { Article = "a;b" }).Error().Should().NotBeNull();
    }

    [Fact]
    public void Root_defaults_never_lower_capacity_under_a_placed_bridge()
    {
        var d = new StripRootDefaults { Root = "X", BridgeRanksLeft = 1, BridgeRanksRight = 1, MaxWiresPerSide = 3, Article = "REF" };
        var t = new Terminal
        {
            Id = EntityId.New(), StripId = EntityId.New(), BridgeRanksLeft = 3,
            Levels = ValueList.Of(new TerminalLevel().WithBridge("L3", "P1")),
        };
        var after = d.ApplyTo(t);
        after.BridgeRanksLeft.Should().Be(3);
        after.MaxWiresPerSide.Should().Be(3);
        after.ArticleRef.Should().Be("REF");
        d.ApplyTo(t with { ArticleRef = "MINE" }).ArticleRef.Should().Be("MINE");
    }

    [Fact]
    public void Folio_configs_round_trip_ignore_bad_entries_and_pick_the_default()
    {
        var a4 = new StripFolioConfig("A4", "portrait", new GeneratedFolioOptions(210, 297, 5));
        StripFolioConfigs.Parse("A4", StripFolioConfigs.Format(a4)).Should().Be(a4);
        var settings = ValueMap.Empty
            .With(StripFolioConfigs.Prefix + "A4", StripFolioConfigs.Format(a4))
            .With(StripFolioConfigs.Prefix + "bad", "w=-1")
            .With(StripFolioConfigs.DefaultKey, "A4");
        StripFolioConfigs.All(settings).Select(c => c.Name).Should().Equal("A4");
        StripFolioConfigs.Default(settings).Should().Be(a4);
        StripFolioConfigs.Default(settings.With(StripFolioConfigs.DefaultKey, "bad")).Should().BeNull();
        StripFolioConfigs.NameError("a;b").Should().NotBeNull();
        FluentActions.Invoking(() => StripFolioConfigs.Parse("x", "q=1")).Should().Throw<FormatException>();
    }

    [Fact]
    public void Jumpers_on_reserved_or_mixed_pe_terminals_are_left_with_a_note()
    {
        var (es, x1, t) = Plain(n: 2);
        var a = Apply(es, JumperPlan.Add(es, new[] { (t[1].Id, 1), (t[2].Id, 1) }));
        var reserved = a.Select(e => e is Terminal x && x.Id == t[2].Id ? x with { Reserved = true } : e).ToList();
        var plan = JumperPlan.ToBridges(reserved, x1.Id);
        plan.IsRefused.Should().BeTrue();
        plan.Refusals.Should().Contain(r => r.Contains("réserve"));
        var pe = a.Select(e => e is Terminal x && x.Id == t[2].Id ? x with { Kind = TerminalKind.Protective } : e).ToList();
        JumperPlan.ToBridges(pe, x1.Id).Refusals.Should().Contain(r => r.Contains("PE"));
    }

    [Fact]
    public void Every_bridge_slot_is_drawn_at_its_own_abscissa_on_the_strip_folio()
    {
        var (es, x1, t) = Plain(n: 2, ranks: 4);
        foreach (var slot in BridgeSlots.All) es = Apply(es, BridgePlan.Add(es, new[] { t[1].Id, t[2].Id }, 1, slot: slot));
        var plan = TerminalStripFolioGenerator.Plan(es, x1.Id, ConnectionLists.Build(es, Catalog, Pots(es)));
        var dots = plan.Added.OfType<GraphicShape>().Where(g => g.Kind == ShapeKind.Circle && g.Filled && g.Radius == 0.8)
            .Select(g => Math.Round(g.Points[0].X, 3)).Distinct().ToList();
        dots.Should().HaveCount(BridgeSlots.All.Count, "un emplacement = une abscisse");
        var box = plan.Added.OfType<GraphicShape>().First(g => g.Kind == ShapeKind.Rect);
        double boxLeft = Math.Min(box.Points[0].X, box.Points[1].X), boxRight = Math.Max(box.Points[0].X, box.Points[1].X);
        dots.Count(x => x < boxLeft).Should().Be(BridgeSlots.MaxRank, "L1 à L4 à gauche de la case (bêta-test : « gauche 1 » était dessiné à droite)");
        dots.Count(x => x > boxRight).Should().Be(BridgeSlots.MaxRank);
    }
}
