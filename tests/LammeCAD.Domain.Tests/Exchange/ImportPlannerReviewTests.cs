using System.Diagnostics;
using FluentAssertions;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Exchange;
using Xunit;
using static LammeCAD.Domain.Tests.Exchange.ExchangeKit;

namespace LammeCAD.Domain.Tests.Exchange;

/// <summary>Non-régressions de la revue P10 (B1, M1, M3, M4).</summary>
[Collection("perf")]
public class ImportPlannerReviewTests
{
    [Fact]
    public void B1_chain_of_twelve_renumberings_never_leaves_duplicate_terminal_numbers()
    {
        var strip = new TerminalStrip { Id = EntityId.New(), Tag = "X1" };
        var es = new List<Entity> { strip };
        var ts = new List<Terminal>();
        for (int i = 1; i <= 12; i++) ts.Add(new Terminal { Id = EntityId.New(), StripId = strip.Id, Number = i.ToString(), Order = i });
        es.AddRange(ts);
        es.Add(new Terminal { Id = EntityId.New(), StripId = strip.Id, Number = "99", Order = 99 });
        var rows = new List<string[]> { new[] { ts[0].Id.ToString(), "X1", "99" } };
        for (int i = 1; i < 12; i++) rows.Add(new[] { ts[i].Id.ToString(), "X1", i.ToString() });
        var t = Tab(new[] { "Identifiant", "Bornier", "Numéro" }, rows.ToArray());

        var p = ImportPlanner.Plan(t, Opt(ExchangeKind.Terminals, p: ImportPolicy.SkipInvalidRows), es, null, null);

        var after = Apply(es, p).OfType<Terminal>().Select(x => x.Number).ToList();
        after.Should().OnlyHaveUniqueItems();
        p.Rows.Should().OnlyContain(r => r.Action == RowAction.Rejected);
        p.Updated.Should().BeEmpty();
    }

    [Fact]
    public void B1_valid_shift_is_kept_on_the_resulting_state()
    {
        var strip = new TerminalStrip { Id = EntityId.New(), Tag = "X1" };
        var a = new Terminal { Id = EntityId.New(), StripId = strip.Id, Number = "1" };
        var b = new Terminal { Id = EntityId.New(), StripId = strip.Id, Number = "2" };
        var es = new List<Entity> { strip, a, b };
        var t = Tab(new[] { "Identifiant", "Bornier", "Numéro" }, new[] { a.Id.ToString(), "X1", "2" }, new[] { b.Id.ToString(), "X1", "3" });
        var p = ImportPlanner.Plan(t, Opt(ExchangeKind.Terminals, p: ImportPolicy.SkipInvalidRows), es, null, null);
        Apply(es, p).OfType<Terminal>().Select(x => x.Number).Should().BeEquivalentTo(new[] { "2", "3" });
    }

    [Fact]
    public void M1_strip_tags_differing_only_by_case_are_a_conflict_and_never_an_applicable_plan()
    {
        var es = new List<Entity>();
        var t = Tab(new[] { "Bornier", "Numéro" }, new[] { "x1", "1" }, new[] { "X1", "2" });
        var p = ImportPlanner.Plan(t, Opt(ExchangeKind.Terminals, strips: true), es, null, null);
        p.CanApply.Should().BeFalse();
        p.Rows.Should().OnlyContain(r => r.Action == RowAction.Rejected);
        p.Messages.Where(m => m.Severity == ImportSeverity.Error).Select(m => m.Code).Should().Contain("row.key-ambiguous");
        p.Added.Select(e => e.Id).Should().OnlyHaveUniqueItems();

        var skip = ImportPlanner.Plan(t, Opt(ExchangeKind.Terminals, p: ImportPolicy.SkipInvalidRows, strips: true), es, null, null);
        skip.Added.Select(e => e.Id).Should().OnlyHaveUniqueItems();
        Apply(es, skip).Should().BeEmpty();
    }

    [Fact]
    public void M1_strip_tags_differing_only_by_accent_are_a_conflict_and_identical_tags_share_one_strip()
    {
        var es = new List<Entity>();
        var bad = ImportPlanner.Plan(Tab(new[] { "Bornier", "Numéro" }, new[] { "Élec", "1" }, new[] { "Elec", "2" }), Opt(ExchangeKind.Terminals, strips: true), es, null, null);
        bad.CanApply.Should().BeFalse();
        var ok = ImportPlanner.Plan(Tab(new[] { "Bornier", "Numéro" }, new[] { "X1", "1" }, new[] { "X1", "2" }), Opt(ExchangeKind.Terminals, strips: true), es, null, null);
        ok.CanApply.Should().BeTrue();
        var applied = Apply(es, ok);
        applied.OfType<TerminalStrip>().Should().ContainSingle();
        applied.OfType<Terminal>().Should().HaveCount(2);
    }

    [Fact]
    public void M3_formula_rows_plan_in_near_linear_time_median_of_five()
    {
        const int n = 40_000;
        var lines = new List<TabularLine>(n);
        for (int i = 0; i < n; i++) lines.Add(new TabularLine(i + 2, ValueList.Of("K" + i, "d" + i)));
        var read = new List<ImportMessage>(n);
        for (int i = 0; i < n; i++) read.Add(new ImportMessage(n + 10 + i, "B", ImportSeverity.Error, "file.formula", "formule refusée"));
        var table = new TabularTable(ValueList.Of("Repère", "Description"), lines.ToValueList(), new TabularSource("f.xlsx", "xlsx", "", null, "S", read.ToValueList()));
        var o = Opt(ExchangeKind.Components);
        ImportPlanner.Plan(table, o, new List<Entity>(), null, null);
        var times = new List<double>();
        ImportPlan plan = null!;
        for (int i = 0; i < 5; i++)
        {
            var sw = Stopwatch.StartNew();
            plan = ImportPlanner.Plan(table, o, new List<Entity>(), null, null);
            sw.Stop();
            times.Add(sw.Elapsed.TotalSeconds);
        }
        plan.Rows.Count(r => r.Action == RowAction.Rejected).Should().Be(n);
        times.Sort();
        times[2].Should().BeLessThan(2.0, "la médiane de 5 mesures doit rester sous 2 s (8,9 s avant correction)");
    }

    private static (List<Entity> Es, Cable W1) AmbiguousDoc(int cores = 2)
    {
        var strip = new TerminalStrip { Id = EntityId.New(), Tag = "X1" };
        var dup = new Component { Id = EntityId.New(), Tag = "X1" };
        var k1 = new Component { Id = EntityId.New(), Tag = "K1" };
        var w1 = new Cable { Id = EntityId.New(), Tag = "W1", CoreCount = cores, From = strip.Id, To = k1.Id };
        var es = new List<Entity> { strip, dup, k1, w1 };
        for (int i = 1; i <= cores; i++) es.Add(new CableCore { Id = EntityId.New(), CableId = w1.Id, Index = i, Color = "BK" });
        return (es, w1);
    }

    [Fact]
    public void M4_unchanged_ambiguous_origin_does_not_block_the_cable_round_trip()
    {
        var (es, _) = AmbiguousDoc();
        var t = Tab(new[] { "Repère", "Origine", "Destination", "Âmes" }, new[] { "W1", "X1", "K1", "2" });
        var p = ImportPlanner.Plan(t, Opt(ExchangeKind.Cables), es, null, null);
        p.Messages.Where(m => m.Severity == ImportSeverity.Error).Should().BeEmpty();
        p.Rows.Single().Action.Should().Be(RowAction.Unchanged);
        p.Added.Should().BeEmpty();
        p.Updated.Should().BeEmpty();
    }

    [Fact]
    public void M4_changed_ambiguous_origin_is_still_refused()
    {
        var (es, w1) = AmbiguousDoc();
        var es2 = es.Select(e => e.Id == w1.Id ? w1 with { From = null } : e).ToList();
        var t = Tab(new[] { "Repère", "Origine" }, new[] { "W1", "X1" });
        ImportPlanner.Plan(t, Opt(ExchangeKind.Cables), es2, null, null).Messages.Should().Contain(m => m.Code == "row.link-ambiguous");
    }

    [Fact]
    public void M4_cable_of_300_cores_round_trips_with_zero_change()
    {
        var (es, _) = AmbiguousDoc(300);
        var t = Tab(new[] { "Repère", "Âmes" }, new[] { "W1", "300" });
        var p = ImportPlanner.Plan(t, Opt(ExchangeKind.Cables), es, null, null);
        p.Messages.Where(m => m.Severity == ImportSeverity.Error).Should().BeEmpty();
        p.Rows.Single().Action.Should().Be(RowAction.Unchanged);
        ImportPlanner.Plan(Tab(new[] { "Repère", "Âmes" }, new[] { "W1", "1001" }), Opt(ExchangeKind.Cables), es, null, null).Messages.Should().Contain(m => m.Code == "value.range");
    }
}
