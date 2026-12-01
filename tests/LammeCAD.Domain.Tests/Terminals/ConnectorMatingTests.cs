using FluentAssertions;
using FsCheck;
using FsCheck.Xunit;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Terminals;
using LammeCAD.Domain.Tests.Verification;
using Xunit;
using static LammeCAD.Domain.Tests.Terminals.ElecKit;
using Random = System.Random;

namespace LammeCAD.Domain.Tests.Terminals;

/// <summary>Spec 14 L3-b [CRITIQUE] : appariement de connecteurs (symétrie de MateId), contrôle et liste de connexions (B1-B7).</summary>
public class ConnectorMatingTests
{
    private static TerminalStrip Conn(string tag, ConnectorGender g = ConnectorGender.None, EntityId? mate = null) =>
        Strip(tag) with { Kind = TerminalStripKind.Connector, Gender = g, MateId = mate };

    private static Terminal Pin(TerminalStrip c, string name, int order, params TerminalLevel[] levels) =>
        T(c, levels) with { Number = name, NumberLocked = true, Order = order };

    private static List<Entity> Apply(List<Entity> es, StripEditPlan plan)
    {
        var map = plan.Edits.ToDictionary(e => e.Strip, e => e.After);
        return es.Select(e => e is TerminalStrip s && map.TryGetValue(s.Id, out var a) ? a : e).ToList();
    }

    private static TerminalStrip Get(List<Entity> es, TerminalStrip s) => es.OfType<TerminalStrip>().Single(x => x.Id == s.Id);

    /// <summary>
    /// Symétrie : toute cible présente et connecteur reconnaît l'appariement ; cible absente = MateMissing signalé.
    /// <paramref name="strict"/> faux (état initial importé incohérent) : une asymétrie héritée doit au moins être signalée MateAsymmetric.
    /// </summary>
    private static List<string> SymmetryErrors(List<Entity> es, bool strict = true)
    {
        var errs = new List<string>();
        var strips = es.OfType<TerminalStrip>().ToDictionary(s => s.Id);
        var issues = ConnectorMating.Check(es);
        foreach (var a in strips.Values.Where(s => s.MateId != null))
        {
            if (strips.TryGetValue(a.MateId!.Value, out var b))
            {
                if (b.Kind == TerminalStripKind.Connector && b.MateId != a.Id && (strict || !issues.Any(i => i.Kind == ConnectorIssueKind.MateAsymmetric && i.Subject == a.Id)))
                    errs.Add($"{a.Tag} → {b.Tag} asymétrique");
            }
            else if (!issues.Any(i => i.Kind == ConnectorIssueKind.MateMissing && i.Subject == a.Id)) errs.Add($"{a.Tag} : MateMissing non signalé");
        }
        return errs;
    }

    [Fact]
    public void B1_mate_male_female_updates_both_connectors_symmetrically()
    {
        var x10 = Conn("X10", ConnectorGender.Male);
        var x11 = Conn("X11", ConnectorGender.Female);
        var es = new List<Entity> { x10, x11 };
        var plan = ConnectorMating.Mate(es, x10.Id, x11.Id);
        plan.IsRefused.Should().BeFalse();
        plan.Edits.Should().HaveCount(2);
        plan.Edits.Select(e => e.Before).Should().BeEquivalentTo(new[] { x10, x11 });
        var after = Apply(es, plan);
        Get(after, x10).MateId.Should().Be(x11.Id);
        Get(after, x11).MateId.Should().Be(x10.Id);
        plan.Issues.Should().BeEmpty();
        SymmetryErrors(after).Should().BeEmpty();
    }

    [Theory]
    [InlineData(ConnectorGender.None, ConnectorGender.Male)]
    [InlineData(ConnectorGender.Female, ConnectorGender.None)]
    [InlineData(ConnectorGender.None, ConnectorGender.None)]
    public void None_gender_can_be_mated_with_any_gender_decision(ConnectorGender ga, ConnectorGender gb)
    {
        var a = Conn("X1", ga);
        var b = Conn("X2", gb);
        var plan = ConnectorMating.Mate(new List<Entity> { a, b }, a.Id, b.Id);
        plan.IsRefused.Should().BeFalse();
        plan.Edits.Should().HaveCount(2);
    }

    [Theory]
    [InlineData(ConnectorGender.Male)]
    [InlineData(ConnectorGender.Female)]
    public void B4_same_non_none_gender_is_refused_without_edits(ConnectorGender g)
    {
        var a = Conn("X10", g);
        var b = Conn("X11", g);
        var plan = ConnectorMating.Mate(new List<Entity> { a, b }, a.Id, b.Id);
        plan.IsRefused.Should().BeTrue();
        plan.Edits.Should().BeEmpty();
        plan.Refusals.Should().ContainSingle().Which.Should().Contain("genre");
    }

    [Fact]
    public void Self_non_connector_and_missing_targets_are_refused()
    {
        var a = Conn("X10");
        var block = Strip("X1");
        var es = new List<Entity> { a, block };
        ConnectorMating.Mate(es, a.Id, a.Id).IsRefused.Should().BeTrue();
        ConnectorMating.Mate(es, a.Id, block.Id).IsRefused.Should().BeTrue();
        ConnectorMating.Mate(es, block.Id, a.Id).IsRefused.Should().BeTrue();
        ConnectorMating.Mate(es, a.Id, EntityId.New()).IsRefused.Should().BeTrue();
        ConnectorMating.Mate(es, EntityId.New(), a.Id).IsRefused.Should().BeTrue();
        ConnectorMating.Mate(es, a.Id, a.Id).Edits.Should().BeEmpty();
    }

    [Fact]
    public void B2_mating_elsewhere_releases_the_former_partner_in_the_same_plan_and_lists_it()
    {
        var x10 = Conn("X10", ConnectorGender.Male);
        var x11 = Conn("X11", ConnectorGender.Female);
        var x12 = Conn("X12", ConnectorGender.Female);
        var es = Apply(new List<Entity> { x10, x11, x12 }, ConnectorMating.Mate(new List<Entity> { x10, x11, x12 }, x10.Id, x11.Id));
        var plan = ConnectorMating.Mate(es, x10.Id, x12.Id);
        plan.Edits.Should().HaveCount(3);
        var after = Apply(es, plan);
        Get(after, x10).MateId.Should().Be(x12.Id);
        Get(after, x12).MateId.Should().Be(x10.Id);
        Get(after, x11).MateId.Should().BeNull();
        plan.Notes.Should().ContainSingle().Which.Should().Contain("X11");
        SymmetryErrors(after).Should().BeEmpty();
    }

    [Fact]
    public void Mating_two_connectors_already_paired_with_other_partners_releases_both_old_partners()
    {
        var a = Conn("A"); var b = Conn("B"); var c = Conn("C"); var d = Conn("D");
        var es = new List<Entity> { a, b, c, d };
        es = Apply(es, ConnectorMating.Mate(es, a.Id, b.Id));
        es = Apply(es, ConnectorMating.Mate(es, c.Id, d.Id));
        var plan = ConnectorMating.Mate(es, a.Id, c.Id);
        plan.Edits.Should().HaveCount(4);
        var after = Apply(es, plan);
        Get(after, b).MateId.Should().BeNull();
        Get(after, d).MateId.Should().BeNull();
        SymmetryErrors(after).Should().BeEmpty();
        plan.Notes.Should().HaveCount(2);
    }

    [Fact]
    public void Mating_an_already_mated_pair_is_an_empty_plan()
    {
        var a = Conn("A"); var b = Conn("B");
        var es = Apply(new List<Entity> { a, b }, ConnectorMating.Mate(new List<Entity> { a, b }, a.Id, b.Id));
        var plan = ConnectorMating.Mate(es, a.Id, b.Id);
        plan.IsRefused.Should().BeFalse();
        plan.Edits.Should().BeEmpty();
        ConnectorMating.Mate(es, b.Id, a.Id).Edits.Should().BeEmpty();
    }

    [Fact]
    public void Mate_repairs_dangling_pointers_that_target_either_connector()
    {
        // X pointe vers A (asymétrique, fichier importé) : l'appariement de A avec B libère X
        var a = Conn("A"); var b = Conn("B");
        var x = Conn("X", mate: a.Id);
        var es = new List<Entity> { a, b, x };
        var after = Apply(es, ConnectorMating.Mate(es, a.Id, b.Id));
        Get(after, x).MateId.Should().BeNull();
        SymmetryErrors(after).Should().BeEmpty();
    }

    [Fact]
    public void Former_partner_that_points_elsewhere_is_left_alone()
    {
        var a = Conn("A"); var b = Conn("B"); var c = Conn("C");
        var d = Conn("D", mate: EntityId.New());
        var es = new List<Entity> { a with { MateId = d.Id }, b, c, d with { MateId = c.Id } };
        var plan = ConnectorMating.Mate(es, a.Id, b.Id);
        plan.Edits.Select(e => e.Strip).Should().BeEquivalentTo(new[] { a.Id, b.Id });
    }

    [Fact]
    public void Unmate_clears_both_sides_and_is_empty_when_unmated_and_refused_when_unknown()
    {
        var a = Conn("A"); var b = Conn("B");
        var es = Apply(new List<Entity> { a, b }, ConnectorMating.Mate(new List<Entity> { a, b }, a.Id, b.Id));
        var plan = ConnectorMating.Unmate(es, b.Id);
        plan.Edits.Should().HaveCount(2);
        var after = Apply(es, plan);
        after.OfType<TerminalStrip>().Should().OnlyContain(s => s.MateId == null);
        ConnectorMating.Unmate(after, a.Id).Edits.Should().BeEmpty();
        ConnectorMating.Unmate(after, EntityId.New()).IsRefused.Should().BeTrue();
        ConnectorMating.Unmate(new List<Entity> { Strip("X1") }, es[0].Id).IsRefused.Should().BeTrue();
    }

    [Fact]
    public void Unmate_with_a_missing_partner_clears_only_the_connector()
    {
        var gone = EntityId.New();
        var a = Conn("A", mate: gone);
        var plan = ConnectorMating.Unmate(new List<Entity> { a }, a.Id);
        plan.Edits.Should().ContainSingle().Which.After.MateId.Should().BeNull();
    }

    [Fact]
    public void B7_deleting_a_mated_connector_leaves_the_other_with_a_dangling_mate_reported_as_MateMissing()
    {
        var a = Conn("X10", ConnectorGender.Male); var b = Conn("X11", ConnectorGender.Female);
        var es = Apply(new List<Entity> { a, b }, ConnectorMating.Mate(new List<Entity> { a, b }, a.Id, b.Id));
        es.RemoveAll(e => e.Id == b.Id);
        Get(es, a).MateId.Should().Be(b.Id);
        ConnectorMating.Check(es).Should().ContainSingle(i => i.Kind == ConnectorIssueKind.MateMissing && i.Subject == a.Id);
        SymmetryErrors(es).Should().BeEmpty();
    }

    [Fact]
    public void Check_reports_not_connector_asymmetric_and_same_gender_pairs()
    {
        var block = Strip("X1");
        var a = Conn("A", mate: block.Id);
        var b = Conn("B", ConnectorGender.Male); var c = Conn("C", ConnectorGender.Male);
        b = b with { MateId = c.Id };
        c = c with { MateId = b.Id };
        var d = Conn("D"); var e = Conn("E", mate: d.Id);
        var issues = ConnectorMating.Check(new List<Entity> { block, a, b, c, d, e });
        issues.Should().Contain(i => i.Kind == ConnectorIssueKind.MateNotConnector && i.Subject == a.Id);
        issues.Where(i => i.Kind == ConnectorIssueKind.SameGender).Should().ContainSingle("une seule anomalie par paire");
        issues.Should().Contain(i => i.Kind == ConnectorIssueKind.MateAsymmetric && i.Subject == e.Id);
        issues.Should().NotContain(i => i.Kind == ConnectorIssueKind.MateAsymmetric && i.Subject == d.Id);
    }

    [Fact]
    public void Review_m1_every_occurrence_of_a_duplicate_pin_is_reported()
    {
        var a = Conn("X10");
        var es = new List<Entity> { a, Pin(a, "1", 1), Pin(a, "1", 2), Pin(a, "2", 3) };
        ConnectorMating.Check(es).Count(i => i.Kind == ConnectorIssueKind.DuplicatePin).Should().Be(2);
    }

    [Fact]
    public void Review_m2_mate_id_on_a_non_connector_strip_is_reported_and_unmate_clears_it()
    {
        var x = Strip("X1") with { MateId = EntityId.New() };
        var es = new List<Entity> { x, T(x) };
        ConnectorMating.Check(es).Should().Contain(i => i.Kind == ConnectorIssueKind.MateNotConnector && i.Subject == x.Id);
        var plan = ConnectorMating.Unmate(es, x.Id);
        plan.IsRefused.Should().BeFalse();
        plan.Edits.Should().ContainSingle().Which.After.MateId.Should().BeNull();
        ConnectorMating.Check(Apply(es, plan)).Should().BeEmpty();
        var plain = Strip("X2");
        ConnectorMating.Unmate(new List<Entity> { plain }, plain.Id).IsRefused.Should().BeTrue("non connecteur sans MateId : rien à effacer");
    }

    [Fact]
    public void Check_reports_unnamed_and_duplicate_pins_and_pin_pairing()
    {
        var a = Conn("X10"); var b = Conn("X11");
        a = a with { MateId = b.Id }; b = b with { MateId = a.Id };
        var es = new List<Entity>
        {
            a, b, Pin(a, "1", 1), Pin(a, " 1 ", 2), Pin(a, "", 3), Pin(a, "2", 4), Pin(b, "1", 1), Pin(b, "2", 2), Pin(b, "3", 3),
        };
        var issues = ConnectorMating.Check(es);
        issues.Should().Contain(i => i.Kind == ConnectorIssueKind.UnnamedPin);
        issues.Should().Contain(i => i.Kind == ConnectorIssueKind.DuplicatePin);
        issues.Should().Contain(i => i.Kind == ConnectorIssueKind.PinCountMismatch);
        // duplicata « 1 » de A et broche « 3 » de B n'ont pas d'homologue
        issues.Count(i => i.Kind == ConnectorIssueKind.PinWithoutCounterpart).Should().Be(2);
    }

    // ---------- liste de connexions ----------

    [Fact]
    public void B5_golden_connection_list_x10_123_with_x11_124_gives_two_matched_pins_and_two_unmatched()
    {
        var x10 = Conn("X10", ConnectorGender.Male); var x11 = Conn("X11", ConnectorGender.Female);
        x10 = x10 with { MateId = x11.Id }; x11 = x11 with { MateId = x10.Id };
        var es = new List<Entity>
        {
            x10, x11,
            Pin(x10, "1", 1), Pin(x10, "2", 2), Pin(x10, "3", 3), Pin(x11, "1", 1), Pin(x11, "2", 2), Pin(x11, "4", 3),
        };
        var list = ConnectorConnectionList.Build(es, ConnectionLists.Build(es, Catalog, Pots(es)));
        list.Pairs.Should().ContainSingle();
        var pair = list.Pairs[0];
        (pair.ConnectorA, pair.ConnectorB).Should().Be((x10.Id, x11.Id));
        pair.Pins.Select(p => (p.Pin, p.PinA != null, p.PinB != null)).Should().Equal(("1", true, true), ("2", true, true), ("3", true, false), ("4", false, true));
        list.Issues.Where(i => i.Kind == ConnectorIssueKind.PinWithoutCounterpart).Should().HaveCount(2);
        list.Rows.Select(r => string.Join("|", r.Cells())).Should().Equal("X10|1|||X11||", "X10|2|||X11||", "X10|3|||X11||", "X10|4|||X11||");
    }

    [Fact]
    public void Pair_orientation_puts_the_male_first_else_the_smallest_id()
    {
        var m = Conn("M", ConnectorGender.Male); var f = Conn("F", ConnectorGender.Female);
        var es = new List<Entity> { f with { MateId = m.Id }, m with { MateId = f.Id } };
        var p = ConnectorConnectionList.Build(es, ConnectionLists.Build(es, Catalog, Pots(es))).Pairs.Single();
        p.ConnectorA.Should().Be(m.Id);
        var n1 = Conn("N1"); var n2 = Conn("N2");
        var small = new[] { n1.Id, n2.Id }.MinBy(i => i.Value);
        var es2 = new List<Entity> { n1 with { MateId = n2.Id }, n2 with { MateId = n1.Id } };
        ConnectorConnectionList.Build(es2, ConnectionLists.Build(es2, Catalog, Pots(es2))).Pairs.Single().ConnectorA.Should().Be(small);
    }

    [Fact]
    public void Unmated_and_asymmetric_connectors_are_listed_alone_at_the_end()
    {
        var a = Conn("A", ConnectorGender.Male); var b = Conn("B", ConnectorGender.Female); var c = Conn("C"); var lone = Conn("Z");
        var es = new List<Entity> { a with { MateId = b.Id }, b with { MateId = a.Id }, c with { MateId = lone.Id }, lone, Pin(a, "1", 1), Pin(c, "1", 1), Pin(lone, "1", 1) };
        var list = ConnectorConnectionList.Build(es, ConnectionLists.Build(es, Catalog, Pots(es)));
        list.Pairs.Should().ContainSingle();
        list.Unmated.Select(u => u.Connector).Should().Equal(c.Id, lone.Id);
        list.Rows.Select(r => string.Join("|", r.Cells())).Should().Equal("A|1|||B||", "C|1|||||", "Z|1|||||");
        list.Issues.Should().Contain(i => i.Kind == ConnectorIssueKind.MateAsymmetric && i.Subject == c.Id);
    }

    /// <summary>Deux connecteurs appariés, broche « 1 » de chacun raccordée par un fil numéroté (nulles = pas de fil).</summary>
    private static List<Entity> Wired(string? wireA, string? wireB, bool wireBConnected = true)
    {
        var f = F();
        var x10 = Conn("X10", ConnectorGender.Male); var x11 = Conn("X11", ConnectorGender.Female);
        x10 = x10 with { MateId = x11.Id }; x11 = x11 with { MateId = x10.Id };
        var s10 = S(f, Term, 50, 100); var s11 = S(f, Term, 150, 100);
        var es = new List<Entity>
        {
            f, x10, x11, s10, s11, Pin(x10, "1", 1, L(s10)), Pin(x11, "1", 1, L(s11)),
            S(f, Dev, 50, 70, "Q1"), W(f, 50, 80, 50, 95, wireA),
            S(f, Dev, 150, 70, "Q2"),
        };
        if (wireBConnected) es.Add(W(f, 150, 80, 150, 95, wireB));
        return es;
    }

    private static ConnectorConnectionList Build(List<Entity> es) => ConnectorConnectionList.Build(es, ConnectionLists.Build(es, Catalog, Pots(es)));

    [Fact]
    public void B6_positive_wire_numbers_differ_on_the_two_sides()
    {
        var list = Build(Wired("12", "13"));
        var pin = list.Pairs.Single().Pins.Single();
        (pin.TargetA, pin.WireA, pin.TargetB, pin.WireB).Should().Be(("Q1:2", "12", "Q2:2", "13"));
        list.Issues.Should().ContainSingle(i => i.Kind == ConnectorIssueKind.MatedPinPotentialMismatch).Which.Subject.Should().Be(pin.PinA!.Value);
    }

    [Fact]
    public void B6_negative_same_numbers_unnumbered_or_only_one_side_wired_give_no_mismatch()
    {
        Build(Wired("12", "12")).Issues.Should().NotContain(i => i.Kind == ConnectorIssueKind.MatedPinPotentialMismatch);
        Build(Wired("12", null)).Issues.Should().NotContain(i => i.Kind == ConnectorIssueKind.MatedPinPotentialMismatch);
        Build(Wired("12", null, wireBConnected: false)).Issues.Should().NotContain(i => i.Kind == ConnectorIssueKind.MatedPinPotentialMismatch);
    }

    [Fact]
    public void A_mated_pair_never_joins_potentials()
    {
        var es = Wired("12", "13");
        var before = Pots(es);
        var matedless = es.Select(e => e is TerminalStrip s ? s with { MateId = null } : e).ToList();
        Pots(matedless).Potentials.Count.Should().Be(before.Potentials.Count);
    }

    [Fact]
    public void Connection_list_is_invariant_under_permutation()
    {
        var es = Wired("12", "13");
        string Canon(ConnectorConnectionList l) => string.Join("\n", l.Rows.Select(r => string.Join("|", r.Cells()))) + string.Join(";", l.Issues);
        var reference = Canon(Build(es));
        Canon(Build(es.OrderBy(_ => Guid.NewGuid()).ToList())).Should().Be(reference);
    }

    // ---------- vérification globale (adaptateur connector.*) ----------

    private static IEnumerable<string> Rules(List<Entity> es, bool potentials = true) =>
        LammeCAD.Domain.Verification.ProjectVerifier.Run(Vk.Ctx(es, Catalog, potentials), id => id.StartsWith("connector.", StringComparison.Ordinal)).Findings.Select(f => f.RuleId);

    [Fact]
    public void Verification_relays_structural_connector_issues_with_default_severities()
    {
        var a = Conn("X10", ConnectorGender.Male, EntityId.New());
        var report = LammeCAD.Domain.Verification.ProjectVerifier.Run(Vk.Ctx(new List<Entity> { a, Pin(a, "", 1) }, Catalog), id => id.StartsWith("connector.", StringComparison.Ordinal));
        report.Findings.Should().Contain(f => f.RuleId == "connector.mate-missing" && f.Severity == LammeCAD.Domain.Verification.Severity.Error);
        report.Findings.Should().Contain(f => f.RuleId == "connector.unnamed-pin" && f.Severity == LammeCAD.Domain.Verification.Severity.Warning);
    }

    [Fact]
    public void Verification_relays_the_wire_number_mismatch_only_with_potentials()
    {
        Rules(Wired("12", "13")).Should().Contain("connector.mated-pin-potential-mismatch");
        Rules(Wired("12", "12")).Should().NotContain("connector.mated-pin-potential-mismatch");
        Rules(Wired("12", "13"), potentials: false).Should().NotContain("connector.mated-pin-potential-mismatch");
    }

    // ---------- B3 : symétrie sous toute séquence ----------

    [Property(MaxTest = 200)]
    public Property B3_symmetry_holds_or_MateMissing_is_reported_under_any_sequence_of_mate_unmate_delete(DoNotSize<int> graine)
    {
        var r = new Random(graine.Item);
        var genders = new[] { ConnectorGender.None, ConnectorGender.Male, ConnectorGender.Female };
        var es = Enumerable.Range(0, r.Next(2, 7)).Select(i => (Entity)Conn("X" + i, genders[r.Next(3)])).ToList();
        // état initial éventuellement incohérent (fichier importé) : pointeurs asymétriques ou pendants (signalés, jamais d'exception)
        bool dirty = r.Next(4) == 0;
        if (dirty)
        {
            var ids = es.Select(e => e.Id).ToList();
            es = es.Select(e => r.Next(3) == 0 ? ((TerminalStrip)e) with { MateId = r.Next(4) == 0 ? EntityId.New() : ids[r.Next(ids.Count)] } : e)
                .Select(e => ((TerminalStrip)e).MateId == e.Id ? ((TerminalStrip)e) with { MateId = null } : e).ToList();
        }
        var errs = new List<string>();
        for (int step = 0; step < 30; step++)
        {
            var strips = es.OfType<TerminalStrip>().ToList();
            if (strips.Count == 0) break;
            var a = strips[r.Next(strips.Count)];
            var b = strips[r.Next(strips.Count)];
            switch (r.Next(4))
            {
                case 0 or 1:
                    var mate = ConnectorMating.Mate(es, a.Id, b.Id);
                    if (mate.IsRefused && mate.Edits.Count != 0) errs.Add("refus avec modifications");
                    if (!mate.IsRefused && mate.Edits.Any(e => e.Before == e.After)) errs.Add("modification nulle");
                    es = Apply(es, mate);
                    if (!mate.IsRefused && (Get(es, a).MateId != b.Id || Get(es, b).MateId != a.Id)) errs.Add("paire non symétrique après Mate");
                    if (!mate.IsRefused && es.OfType<TerminalStrip>().Any(x => x.Id != a.Id && x.Id != b.Id && (x.MateId == a.Id || x.MateId == b.Id))) errs.Add("pointeur vers une paire dont il ne fait pas partie");
                    if (!mate.IsRefused && !mate.Edits.Any() && Get(es, a).MateId != b.Id) errs.Add("plan vide incohérent");
                    break;
                case 2:
                    es = Apply(es, ConnectorMating.Unmate(es, a.Id));
                    if (Get(es, a).MateId != null || es.OfType<TerminalStrip>().Any(x => x.MateId == a.Id)) errs.Add("Unmate sans effet");
                    break;
                default:
                    es.RemoveAll(e => e.Id == a.Id);
                    break;
            }
            errs.AddRange(SymmetryErrors(es, strict: !dirty));
            if (errs.Count > 0) break;
        }
        return (errs.Count == 0).Label($"graine {graine.Item} : {string.Join(" ; ", errs.Take(3))}");
    }

    [Property(MaxTest = 100)]
    public Property B3_mate_only_changes_connectors_and_a_successful_mate_leaves_no_pointer_to_released_partners(DoNotSize<int> graine)
    {
        var r = new Random(graine.Item);
        var es = Enumerable.Range(0, 5).Select(i => (Entity)Conn("X" + i)).ToList();
        for (int i = 0; i < 6; i++)
        {
            var strips = es.OfType<TerminalStrip>().ToList();
            var a = strips[r.Next(strips.Count)]; var b = strips[r.Next(strips.Count)];
            var plan = ConnectorMating.Mate(es, a.Id, b.Id);
            es = Apply(es, plan);
            if (!plan.IsRefused && !plan.Edits.Any(e => e.Strip == a.Id) && Get(es, a).MateId != b.Id) return false.Label($"graine {graine.Item}");
            if (!plan.IsRefused && a.Id != b.Id && Get(es, b).MateId != a.Id) return false.Label($"graine {graine.Item}");
        }
        return (SymmetryErrors(es).Count == 0).Label($"graine {graine.Item}");
    }
}
