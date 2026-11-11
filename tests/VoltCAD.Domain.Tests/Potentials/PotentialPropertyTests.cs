using System.Diagnostics;
using FluentAssertions;
using FsCheck.Xunit;
using VoltCAD.Domain.Entities;
using VoltCAD.Domain.Potentials;
using Xunit;
using Xunit.Abstractions;
using static VoltCAD.Domain.Tests.Potentials.PotentialTestKit;

namespace VoltCAD.Domain.Tests.Potentials;

/// <summary>Propriétés FsCheck : la graine générée pilote un schéma aléatoire reproductible (rejouable via la graine affichée).</summary>
public class PotentialPropertyTests
{
    [Property(MaxTest = 300)]
    public bool Result_is_identical_for_any_insertion_order(int seed)
    {
        var es = RandomScenario(new Random(seed));
        var shuffled = es.OrderBy(_ => Guid.NewGuid()).ToList();
        shuffled.Reverse();
        return Canon(Run(es)) == Canon(Run(shuffled)) && Canon(Run(es)) == Canon(Run(es.AsEnumerable().Reverse()));
    }

    [Property(MaxTest = 300)]
    public bool Equivalent_to_naive_breadth_first_reference(int seed, bool mergeEarth)
    {
        var es = RandomScenario(new Random(seed));
        var r = Run(es, new PotentialOptions(MergeEarth: mergeEarth));
        var naive = NaiveBfs(es, mergeEarth);
        return naive.Count == r.ByNode.Count && naive.All(kv => r.ByNode.TryGetValue(kv.Key, out var p) && p.Id == kv.Value);
    }

    [Property(MaxTest = 200)]
    public bool Incremental_update_equals_full_recompute(int seed)
    {
        var r = new Random(seed);
        var es = RandomScenario(r);
        var engine = new PotentialEngine(Catalog);
        engine.Compute(es);
        var folios = es.Select(e => e.FolioId).Distinct().ToList();
        for (int step = 0; step < 3 && folios.Count > 0; step++)
        {
            var f = folios[r.Next(folios.Count)];
            es = es.Where(e => e.FolioId != f || r.Next(3) != 0).ToList();          // retire ~1/3 du folio
            for (int i = 0; i < r.Next(0, 3); i++) es.Add(RandomWire(r, f, EntityId.New()));
            var current = es;
            var upd = engine.Update(new[] { f }, id => current.Where(e => e.FolioId == id));
            if (Canon(upd) != Canon(Run(es))) return false;
        }
        return true;
    }
}

public class PotentialPerformanceTests
{
    private readonly ITestOutputHelper _out;
    public PotentialPerformanceTests(ITestOutputHelper output) => _out = output;

    [Fact]
    public void Five_thousand_symbols_and_twenty_thousand_segments_under_300_ms()
    {
        var folio = EntityId.New();
        var es = new List<FolioEntity>();
        for (int i = 0; i < 5000; i++)
        {
            double x = (i % 100) * 20, y = (i / 100) * 40;
            es.Add(S(folio, Res, x, y));                                                            // broches (x,y) et (x,y+10)
            es.Add(W(folio, (x, y + 10), (x + 5, y + 10), (x + 5, y + 20), (x + 10, y + 20), (x + 10, y + 30)));
        }
        es.Add(W(folio, (0, 10), (0, 2000)));                                                      // un bus traversant + T
        es.OfType<Wire>().Sum(w => w.Points.Count - 1).Should().BeGreaterThanOrEqualTo(20000);

        var engine = new PotentialEngine(Catalog);
        engine.Compute(es); // échauffement JIT
        var sw = Stopwatch.StartNew();
        var r = engine.Compute(es);
        var full = sw.Elapsed;
        sw.Restart();
        engine.Update(new[] { folio }, _ => es);
        var inc = sw.Elapsed;
        _out.WriteLine($"complet {full.TotalMilliseconds:F1} ms, incrémental (folio touché) {inc.TotalMilliseconds:F1} ms, {r.Potentials.Count} potentiels");

        r.ByNode.Count.Should().Be(5000 * 2 + 5001);
        full.TotalMilliseconds.Should().BeLessThan(300);
        inc.TotalMilliseconds.Should().BeLessThan(300);
    }
}
