using System.Diagnostics;
using FluentAssertions;
using LammeCAD.Domain.CrossRef;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Tagging;
using Xunit;
using Xunit.Abstractions;
using static LammeCAD.Domain.Tests.Tagging.TagKit;

namespace LammeCAD.Domain.Tests.Tagging;

/// <summary>5 000 symboles (1 000 composants bobine + 3 contacts, 1 000 boutons) sur 10 folios ; 5 000 fils. Cible : moins de 300 ms (Debug).</summary>
[Collection(LammeCAD.Domain.Tests.Terminals.P5PerformanceCollection.Name)]
public class TagPerformanceTests(ITestOutputHelper output)
{
    private static List<Entity> Big()
    {
        var folios = Enumerable.Range(1, 10).Select(F).ToList();
        var es = new List<Entity>(folios);
        var r = new Random(1);
        for (int i = 0; i < 1000; i++)
        {
            var k = C();
            es.Add(k);
            es.Add(S(folios[r.Next(10)], Coil, r.Next(1, 21), r.Next(0, 290), component: k.Id));
            foreach (var key in new[] { Pow, No, Nc }) es.Add(S(folios[r.Next(10)], key, r.Next(1, 21), r.Next(0, 290), component: k.Id));
            es.Add(S(folios[r.Next(10)], Push, r.Next(1, 21), r.Next(0, 290)));
        }
        for (int i = 0; i < 5000; i++) es.Add(W(folios[i % 10], (i % 40 * 10, i / 40 * 2.0), ((i % 40 * 10) + 5, i / 40 * 2.0)));
        return es;
    }

    private long Time(string name, Action a)
    {
        a(); // échauffement JIT
        var sw = Stopwatch.StartNew();
        a();
        output.WriteLine($"{name} : {sw.ElapsedMilliseconds} ms");
        return sw.ElapsedMilliseconds;
    }

    [Fact]
    public void Plans_and_cross_references_on_5000_symbols_under_300_ms()
    {
        var es = Big();
        var pots = ComputePotentials(es);
        TagPlan plan = null!;
        Time("TagEngine.Plan", () => plan = TagEngine.Plan(es, Catalog)).Should().BeLessThan(300);
        plan.Changes.Count.Should().Be(2000); // 1 000 composants (membres vides inchangés) + 1 000 boutons seuls
        Time("CrossReferenceEngine.Build", () => CrossReferenceEngine.Build(es, Catalog, pots).Coils.Count.Should().Be(1000)).Should().BeLessThan(300);
        Time("WireNumbering.Plan", () => WireNumbering.Plan(es, pots).Changes.Count.Should().Be(5000)).Should().BeLessThan(300);
    }

    [Fact]
    public void One_potential_of_20000_wires_under_300_ms()
    {
        var f = F(1);
        var es = new List<Entity> { f };
        for (int i = 0; i < 20000; i++) es.Add(W(f, (i, 20), (i + 1, 20)));
        var pots = ComputePotentials(es);
        pots.Potentials.Count(p => p.Members.Any(m => m.IsWire)).Should().Be(1);
        Time("WireNumbering.Plan (1 potentiel, 20 000 fils)", () => WireNumbering.Plan(es, pots).Changes.Count.Should().Be(20000)).Should().BeLessThan(300);
    }

    [Fact]
    public void Five_thousand_locked_tags_plus_five_thousand_new_under_300_ms()
    {
        var folios = Enumerable.Range(1, 10).Select(F).ToList();
        var es = new List<Entity>(folios);
        for (int i = 0; i < 5000; i++) es.Add(S(folios[i % 10], Coil, (i % 20) + 1, 20 + (i % 250), tag: $"K{i + 1}", locked: true));
        for (int i = 0; i < 5000; i++) es.Add(S(folios[i % 10], Coil, (i % 20) + 1, 20 + (i % 250)));
        foreach (var scheme in new[] { "sequential", "folioColumn" })
        {
            var all = es.Append(Project(("tag.scheme", scheme))).ToList();
            TagPlan plan = null!;
            Time($"TagEngine.Plan ({scheme}, 5 000 verrouillés + 5 000 nouveaux)", () => plan = TagEngine.Plan(all, Catalog)).Should().BeLessThan(300);
            plan.Changes.Should().HaveCount(5000);
        }
    }
}
