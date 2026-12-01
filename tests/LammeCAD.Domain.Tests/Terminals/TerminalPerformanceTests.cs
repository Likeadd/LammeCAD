using System.Diagnostics;
using FluentAssertions;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Terminals;
using Xunit;
using Xunit.Abstractions;
using static LammeCAD.Domain.Tests.Terminals.ElecKit;

namespace LammeCAD.Domain.Tests.Terminals;

/// <summary>1 000 bornes dessinées et raccordées (10 borniers × 100, 10 folios). Cible : médiane de 5 mesures &lt; 300 ms (Debug).</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class P5PerformanceCollection
{
    /// <summary>Mesures P5 : exécutées seules, après les classes parallèles (ni bruit subi, ni bruit causé aux autres mesures).</summary>
    public const string Name = "P5 performance";
}

[Collection(P5PerformanceCollection.Name)]
public class TerminalPerformanceTests(ITestOutputHelper output)
{
    internal static long Median(ITestOutputHelper output, string name, Action a)
    {
        a(); // échauffement JIT
        var times = new List<long>();
        for (int i = 0; i < 5; i++)
        {
            var sw = Stopwatch.StartNew();
            a();
            times.Add(sw.ElapsedMilliseconds);
        }
        times.Sort();
        output.WriteLine($"{name} : médiane {times[2]} ms ({string.Join(", ", times)})");
        return times[2];
    }

    private static List<Entity> Big()
    {
        var es = new List<Entity>();
        for (int s = 0; s < 10; s++)
        {
            var f = F(s + 1);
            var strip = Strip("X" + (s + 1));
            es.Add(f);
            es.Add(strip);
            for (int i = 0; i < 100; i++)
            {
                double x = 20 + (i % 25 * 15), y = 40 + (i / 25 * 60);
                var sym = S(f, Term, x, y);
                var dev = S(f, Dev, x, y - 25, $"Q{s}_{i}");
                es.AddRange(new Entity[] { sym, dev, W(f, x, y - 15, x, y - 5), T(strip, L(sym, bridge: i % 10 < 2 ? $"B{i / 10}" : "")) });
            }
        }
        return es;
    }

    [Fact]
    public void Numbering_lists_and_folios_on_1000_terminals_under_300_ms()
    {
        var es = Big();
        TerminalNumberPlan plan = null!;
        Median(output, "TerminalNumbering.Plan", () => plan = TerminalNumbering.Plan(es)).Should().BeLessThan(300);
        plan.Changes.Should().HaveCount(1000);
        es = plan.ApplyTo(es).ToList();
        var pots = Pots(es);
        ConnectionReport report = null!;
        Median(output, "ConnectionLists.Build", () => report = ConnectionLists.Build(es, Catalog, pots)).Should().BeLessThan(300);
        report.Strips.Sum(l => l.Rows.Count).Should().Be(1000);
        var strip = es.OfType<TerminalStrip>().First();
        Median(output, "TerminalStripFolioGenerator.Plan", () => TerminalStripFolioGenerator.Plan(es, strip.Id, report)).Should().BeLessThan(300);
    }
}
