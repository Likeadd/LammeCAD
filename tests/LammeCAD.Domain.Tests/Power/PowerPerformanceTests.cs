using FluentAssertions;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Power;
using LammeCAD.Domain.SingleLine;
using LammeCAD.Domain.Tests.Terminals;
using Xunit;
using Xunit.Abstractions;
using static LammeCAD.Domain.Tests.Power.PowerKit;

namespace LammeCAD.Domain.Tests.Power;

/// <summary>500 circuits : bilan, équilibrage, table, unifilaire (63 pages). Cible : médiane de 5 &lt; 300 ms (Debug), seuil large.</summary>
[Collection(P5PerformanceCollection.Name)]
public class PowerPerformanceTests(ITestOutputHelper output)
{
    private static (List<Entity> Es, Board Big) Scenario()
    {
        var tgbt = B("TGBT", ks: 0.8);
        var es = new List<Entity> { tgbt };
        for (int i = 0; i < 500; i++)
        {
            var c = C(tgbt, $"C{i + 1}", 0.5 + (i % 17), n: i % 5 == 0 ? 3 : 1, pf: 0.8 + (i % 3 * 0.1), ku: 0.5 + (i % 6 * 0.1));
            es.Add(c);
            if (i % 50 == 0)
            {
                var td = B($"TD{i}", ks: 0.7, supply: c.Id);
                es.Add(td);
                es.Add(C(td, "A", 2, ph: PhaseSet.L1));
            }
        }
        return (es, tgbt);
    }

    [Fact]
    public void Balance_balancing_table_and_single_line_on_500_circuits_under_300_ms()
    {
        var (es, big) = Scenario();
        var balanced = PhaseBalancer.Plan(es).ApplyTo(es).ToList();
        TerminalPerformanceTests.Median(output, "bilan", () => PowerBalance.Compute(balanced)).Should().BeLessThan(300);
        TerminalPerformanceTests.Median(output, "équilibrage", () => PhaseBalancer.Plan(es)).Should().BeLessThan(300);
        TerminalPerformanceTests.Median(output, "table", () => CircuitTable.Build(balanced)).Should().BeLessThan(300);
        TerminalPerformanceTests.Median(output, "unifilaire", () => SingleLineGenerator.Plan(balanced, big.Id)).Should().BeLessThan(300);
        var applied = SingleLineGenerator.Plan(balanced, big.Id).ApplyTo(balanced).ToList();
        applied.OfType<Folio>().Should().HaveCount(63);
        TerminalPerformanceTests.Median(output, "régénération", () => SingleLineGenerator.Plan(applied, big.Id)).Should().BeLessThan(300);
    }

    [Fact]
    public void Fifty_cascaded_boards_balance_and_regenerate_under_300_ms()
    {
        // revue P7 m12 : TGBT → TD1 → … → TD49 (chaque tableau alimenté par le départ tri du précédent), 10 circuits par tableau
        var es = new List<Entity>();
        EntityId? supply = null;
        Board first = null!;
        for (int k = 0; k < 50; k++)
        {
            var b = B(k == 0 ? "TGBT" : $"TD{k}", ks: 0.9, supply: supply);
            first ??= b;
            es.Add(b);
            var feeder = C(b, "Q0", 0, n: 3);
            es.Add(feeder);
            for (int i = 1; i < 10; i++) es.Add(C(b, $"C{i}", 0.5 + (i % 4), n: i % 3 == 0 ? 2 : 1));
            supply = feeder.Id;
        }
        TerminalPerformanceTests.Median(output, "bilan cascade", () => PowerBalance.Compute(es)).Should().BeLessThan(300);
        TerminalPerformanceTests.Median(output, "équilibrage cascade", () => PhaseBalancer.Plan(es)).Should().BeLessThan(300);
        var balanced = PhaseBalancer.Plan(es).ApplyTo(es).ToList();
        PhaseBalancer.Plan(balanced).IsEmpty.Should().BeTrue();
        PowerBalance.Compute(balanced).Issues.Should().NotContain(i => i.Kind == PowerIssueKind.ProvisionalCurrent);
        TerminalPerformanceTests.Median(output, "unifilaire cascade", () => SingleLineGenerator.Plan(balanced, first.Id)).Should().BeLessThan(300);
    }
}
