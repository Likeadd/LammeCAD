using System.Diagnostics;
using FluentAssertions;
using FsCheck;
using FsCheck.Xunit;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Potentials;
using Xunit;
using Xunit.Abstractions;
using static LammeCAD.Domain.Tests.Potentials.PotentialTestKit;
using Random = System.Random;

namespace LammeCAD.Domain.Tests.Potentials;

/// <summary>
/// Propriétés FsCheck. Tout l'aléa (schéma, options, mélange, identifiants, mutations) découle de la graine (entier non dimensionné,
/// donc toute la plage int) :
/// en cas d'échec, FsCheck affiche le contre-exemple (la graine) et le libellé indique l'écart ; rejouer avec
/// <c>new Random(graine)</c> ou <c>[Property(Replay = "…")]</c>.
/// </summary>
public class PotentialPropertyTests
{
    private static Property Check(int seed, List<string> errs) =>
        (errs.Count == 0).Label($"graine {seed} : {string.Join(" | ", errs.Take(3))}");

    [Property(MaxTest = 300)]
    public Property Result_is_identical_for_any_insertion_order(DoNotSize<int> graine)
    {
        int seed = graine.Item;
        var r = new Random(seed);
        var es = RandomScenario(r);
        var o = RandomOptions(r);
        var shuffled = es.OrderBy(_ => r.Next()).ToList();
        var reference = Canon(Run(es, o));
        var errs = new List<string>();
        if (reference != Canon(Run(shuffled, o))) errs.Add("mélange");
        if (reference != Canon(Run(es.AsEnumerable().Reverse(), o))) errs.Add("ordre inverse");
        return Check(seed, errs);
    }

    [Property(MaxTest = 500)]
    public Property Equivalent_to_naive_reference_written_from_the_spec(DoNotSize<int> graine)
    {
        int seed = graine.Item;
        var r = new Random(seed);
        var es = RandomScenario(r);
        var o = RandomOptions(r);
        return Check(seed, Diff(Reference(es, o), Run(es, o), es.Select(e => e.FolioId)));
    }

    [Property(MaxTest = 200)]
    public Property Incremental_update_equals_full_recompute(DoNotSize<int> graine)
    {
        int seed = graine.Item;
        var r = new Random(seed);
        var es = RandomScenario(r);
        var o = RandomOptions(r);
        var engine = new PotentialEngine(Catalog, o);
        engine.Compute(es);
        var folios = es.Select(e => e.FolioId).Distinct().Append(NextId(r)).ToList();
        var errs = new List<string>();
        for (int step = 0; step < 4 && errs.Count == 0; step++)
        {
            var f = folios[r.Next(folios.Count)];
            var g = folios[r.Next(folios.Count)];
            switch (r.Next(4))
            {
                case 0: // retire ~1/3 du folio et ajoute des fils
                    es = es.Where(e => e.FolioId != f || r.Next(3) != 0).ToList();
                    for (int i = r.Next(0, 3); i > 0; i--) es.Add(RandomWire(r, f, NextId(r)));
                    break;
                case 1: // change le label d'un symbole
                    var syms = es.OfType<SymbolInstance>().Where(s => s.FolioId == f).ToList();
                    if (syms.Count == 0) break;
                    var s = syms[r.Next(syms.Count)];
                    es[es.IndexOf(s)] = s with { Attributes = s.Attributes.With("label", new[] { "A", "B", "", "C" }[r.Next(4)]) };
                    break;
                case 2: // déplace une entité vers un autre folio (les deux sont touchés)
                    var mine = es.Where(e => e.FolioId == f).ToList();
                    if (mine.Count == 0) break;
                    var e = mine[r.Next(mine.Count)];
                    es[es.IndexOf(e)] = e with { FolioId = g };
                    break;
                default: // supprime tout le folio
                    es = es.Where(e => e.FolioId != f).ToList();
                    break;
            }
            var current = es;
            var upd = engine.Update(new[] { f, g }, id => current.Where(e => e.FolioId == id));
            if (Canon(upd) != Canon(Run(es, o))) errs.Add($"étape {step}");
        }
        return Check(seed, errs);
    }
}

[Collection(LammeCAD.Domain.Tests.Terminals.P5PerformanceCollection.Name)]
public class PotentialPerformanceTests
{
    private readonly ITestOutputHelper _out;
    public PotentialPerformanceTests(ITestOutputHelper output) => _out = output;

    private static List<FolioEntity> Scenario(EntityId folio)
    {
        var es = new List<FolioEntity>();
        for (int i = 0; i < 5000; i++)
        {
            double x = (i % 100) * 20, y = (i / 100) * 40;
            es.Add(S(folio, Res, x, y));                                                            // broches (x,y) et (x,y+10)
            es.Add(W(folio, (x, y + 10), (x + 5, y + 10), (x + 5, y + 20), (x + 10, y + 20), (x + 10, y + 30)));
        }
        es.Add(W(folio, (0, 10), (0, 2000)));                                                      // un bus traversant + T
        return es;
    }

    private (double Full, double Inc, PotentialResult R) Measure(List<FolioEntity> es, EntityId folio)
    {
        var engine = new PotentialEngine(Catalog);
        engine.Compute(es); // échauffement JIT
        var sw = Stopwatch.StartNew();
        var r = engine.Compute(es);
        var full = sw.Elapsed.TotalMilliseconds;
        sw.Restart();
        engine.Update(new[] { folio }, _ => es);
        var inc = sw.Elapsed.TotalMilliseconds;
        _out.WriteLine($"complet {full:F1} ms, incrémental (folio touché) {inc:F1} ms, {r.Potentials.Count} potentiels");
        return (full, inc, r);
    }

    [Fact]
    public void Five_thousand_symbols_and_twenty_thousand_segments_under_300_ms()
    {
        var folio = EntityId.New();
        var es = Scenario(folio);
        es.OfType<Wire>().Sum(w => w.Points.Count - 1).Should().BeGreaterThanOrEqualTo(20000);
        var (full, inc, r) = Measure(es, folio);
        r.ByNode.Count.Should().Be(5000 * 2 + 5001);
        full.Should().BeLessThan(300);
        inc.Should().BeLessThan(300);
    }

    /// <summary>Non-régression B1 : l'étendue du dessin ne doit pas influer sur le coût (avant : 32 s avec un fil en 1e7).</summary>
    [Fact]
    public void Far_away_and_very_long_wires_do_not_change_the_cost()
    {
        var folio = EntityId.New();
        var es = Scenario(folio);
        var far = W(folio, (1e7, 1e7), (1e7, 1e7 + 10));
        var span = W(folio, (-1e9, -5), (1e9, -5));                                                // segment de 2e9 mm : inscriptions bornées
        es.Add(far);
        es.Add(span);
        var (full, inc, r) = Measure(es, folio);
        r.ByNode.Count.Should().Be(5000 * 2 + 5001 + 2);
        r.OfWire(far.Id)!.Members.Should().Equal(new NodeRef(far.Id));
        full.Should().BeLessThan(300);
        inc.Should().BeLessThan(300);
    }
}
