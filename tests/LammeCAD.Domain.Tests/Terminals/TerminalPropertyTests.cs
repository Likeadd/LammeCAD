using FsCheck;
using FsCheck.Xunit;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Terminals;
using static LammeCAD.Domain.Tests.Terminals.ElecKit;
using Random = System.Random;

namespace LammeCAD.Domain.Tests.Terminals;

/// <summary>Propriétés FsCheck : tout l'aléa découle de la graine (rejouer avec <c>new Random(graine)</c>).</summary>
public class TerminalPropertyTests
{
    private static readonly string[] Numbers = { "", "", "1", "2", "3", "10", " 2 ", "A", "x" };
    private static readonly string[] Bridges = { "", "", "", "B1", "B2" };

    private static EntityId Id(Random r)
    {
        var b = new byte[16];
        r.NextBytes(b);
        return new EntityId(new Guid(b));
    }

    /// <summary>
    /// 1-2 borniers, 0-25 bornes (dessinées ou non, ordre imposé ou non, verrous, niveaux, ponts), câblage aléatoire, plus
    /// (revue P5, M4) : fils orthogonaux entre broches de bornes voisines (potentiels à plus de deux broches, barrettes) et
    /// âmes de 1-2 câbles affectées au hasard à ces fils.
    /// </summary>
    internal static List<Entity> Scenario(Random r)
    {
        var f = new Folio { Id = Id(r), Number = 1 };
        var es = new List<Entity> { f };
        var strips = Enumerable.Range(0, r.Next(1, 3)).Select(i => new TerminalStrip { Id = Id(r), Tag = "X" + (i + 1), FirstNumber = new[] { "1", "01", "A", "" }[r.Next(4)] }).ToList();
        es.AddRange(strips);
        int n = r.Next(0, 26);
        var pins = new List<Geometry.Point2>();
        for (int i = 0; i < n; i++)
        {
            int levels = r.Next(4) == 0 ? 2 : 1;
            SymbolInstance? s = null;
            if (r.Next(3) > 0)
            {
                s = new SymbolInstance { Id = Id(r), FolioId = f.Id, SymbolKey = levels == 2 ? Term2 : Term, Position = new Geometry.Point2(20 + (r.Next(0, 20) * 20), 50 + (r.Next(0, 4) * 50)) };
                es.Add(s);
                double px = s.Position.X - (levels == 2 ? 5 : 0), py = s.Position.Y - 5;
                pins.Add(new Geometry.Point2(px, py));
                pins.Add(new Geometry.Point2(px, py + 10));
                if (r.Next(2) == 0) es.Add(new Wire { Id = Id(r), FolioId = f.Id, Points = ValueList.Of(new Geometry.Point2(px, py), new Geometry.Point2(px, py - 20)) });
            }
            var lv = Enumerable.Range(0, levels).Select(k => new TerminalLevel
            {
                Symbol = s == null ? null : new SymbolLink(s.Id, levels == 2 ? (k == 0 ? "1" : "3") : ""),
                Bridge = Bridges[r.Next(Bridges.Length)],
            }).ToValueList();
            var num = Numbers[r.Next(Numbers.Length)];
            es.Add(new Terminal
            {
                Id = Id(r), StripId = strips[r.Next(strips.Count)].Id, Levels = lv, Number = num, NumberLocked = r.Next(5) == 0,
                Order = r.Next(3) == 0 ? r.Next(-2, 3) : 0, Reserved = r.Next(8) == 0,
            });
        }
        // fils entre broches voisines (polyligne orthogonale en L) et âmes
        var chain = new List<Wire>();
        for (int i = 1; i < pins.Count; i++)
        {
            if (r.Next(3) == 0) continue;
            var a = pins[r.Next(Math.Max(0, i - 3), i)];
            var b = pins[i];
            if (a.Near(b)) continue;
            var pts = a.X == b.X || a.Y == b.Y ? ValueList.Of(a, b) : ValueList.Of(a, new Geometry.Point2(b.X, a.Y), b);
            chain.Add(new Wire { Id = Id(r), FolioId = f.Id, Points = pts, Number = r.Next(4) == 0 ? "N" + i : null });
        }
        es.AddRange(chain);
        var cables = Enumerable.Range(0, r.Next(1, 3)).Select(i => new Cable { Id = Id(r), Tag = "W" + (i + 1), CoreCount = 30 }).ToList();
        es.AddRange(cables);
        var next = new int[cables.Count];
        foreach (var w in chain.Where(_ => r.Next(3) > 0))
        {
            int c = r.Next(cables.Count);
            es.Add(new CableCore { Id = Id(r), CableId = cables[c].Id, Index = ++next[c], Wire = w.Id, Color = new[] { "BK", "BN", "BU", "" }[r.Next(4)] });
        }
        return es;
    }

    private static string Canon(TerminalNumberPlan p) => string.Join(";", p.Changes) + "#" + string.Join(";", p.Issues);

    [Property(MaxTest = 200)]
    public Property Plan_is_deterministic_and_order_independent(DoNotSize<int> graine)
    {
        var r = new Random(graine.Item);
        var es = Scenario(r);
        bool all = r.Next(2) == 0;
        var reference = Canon(TerminalNumbering.Plan(es, all));
        bool ok = reference == Canon(TerminalNumbering.Plan(es, all))
            && reference == Canon(TerminalNumbering.Plan(es.OrderBy(_ => r.Next()).ToList(), all))
            && reference == Canon(TerminalNumbering.Plan(es.AsEnumerable().Reverse().ToList(), all));
        return ok.Label($"graine {graine.Item}");
    }

    [Property(MaxTest = 200)]
    public Property Applied_plan_is_idempotent_and_numbers_are_unique(DoNotSize<int> graine)
    {
        var r = new Random(graine.Item);
        var es = Scenario(r);
        bool all = r.Next(2) == 0;
        var after = TerminalNumbering.Plan(es, all).ApplyTo(es).ToList();
        var errs = new List<string>();
        if (!TerminalNumbering.Plan(after, all).IsEmpty) errs.Add("non idempotent");
        foreach (var g in after.OfType<Terminal>().GroupBy(t => t.StripId))
        {
            var locked = g.Where(t => t.NumberLocked && t.Number.Trim().Length > 0).Select(t => t.Number.Trim()).ToHashSet();
            var free = g.Where(t => !(t.NumberLocked && t.Number.Trim().Length > 0)).Select(t => t.Number).ToList();
            if (free.Any(n => n.Trim().Length == 0)) errs.Add("borne non numérotée");
            if (free.Distinct().Count() != free.Count) errs.Add("doublon");
            if (free.Any(locked.Contains)) errs.Add("collision avec un verrou");
        }
        var before = es.OfType<Terminal>().ToDictionary(t => t.Id);
        if (after.OfType<Terminal>().Any(t => before[t.Id].NumberLocked && before[t.Id].Number.Trim().Length > 0 && t.Number != before[t.Id].Number))
            errs.Add("verrou modifié");
        return (errs.Count == 0).Label($"graine {graine.Item} : {string.Join(", ", errs)}");
    }

    [Property(MaxTest = 60)]
    public Property Generated_folios_are_idempotent_and_lists_order_independent(DoNotSize<int> graine)
    {
        var r = new Random(graine.Item);
        var es = Scenario(r);
        es = TerminalNumbering.Plan(es).ApplyTo(es).ToList();
        var report = ConnectionLists.Build(es, Catalog, Pots(es));
        var shuffled = es.OrderBy(_ => r.Next()).ToList();
        var report2 = ConnectionLists.Build(shuffled, Catalog, Pots(shuffled));
        bool same = report.Strips.Select(l => string.Join("|", l.Rows)).SequenceEqual(report2.Strips.Select(l => string.Join("|", l.Rows)))
            && report.Issues.SequenceEqual(report2.Issues);
        var o = new GeneratedFolioOptions(RowHeight: 20 + r.Next(30));
        foreach (var strip in es.OfType<TerminalStrip>().ToList())
            es = TerminalStripFolioGenerator.Plan(es, strip.Id, ConnectionLists.Build(es, Catalog, Pots(es)), o).ApplyTo(es).ToList();
        bool idem = es.OfType<TerminalStrip>().All(s => TerminalStripFolioGenerator.Plan(es, s.Id, ConnectionLists.Build(es, Catalog, Pots(es)), o).IsEmpty);
        return (same && idem).Label($"graine {graine.Item} : listes {same}, folios {idem}");
    }

    /// <summary>
    /// Cohérence listes de bornier / listes de câble (revue P5, B1) : l'âme montrée sur une ligne de bornier (From → To) est
    /// posée sur un fil dont les extrémités sont From et To (quand la liste de câble les donne sans ambiguïté).
    /// </summary>
    [Property(MaxTest = 150)]
    public Property Strip_row_core_runs_between_the_row_ends(DoNotSize<int> graine)
    {
        var r = new Random(graine.Item);
        var es = Scenario(r);
        es = TerminalNumbering.Plan(es).ApplyTo(es).ToList();
        var report = ConnectionLists.Build(es, Catalog, Pots(es));
        var ends = report.Cables.SelectMany(l => l.Rows.Select(x => (Key: (l.Title, x.Core), x.From, x.To)))
            .GroupBy(x => x.Key).ToDictionary(g => g.Key, g => g.First());
        // fil « net » : aucune extrémité d'un autre fil sur son intérieur (sinon le dessin est ambigu : dérivation en milieu de fil)
        var wires = es.OfType<Wire>().ToList();
        var tag = es.OfType<Cable>().ToDictionary(c => c.Id, c => c.Tag);
        var wireOf = es.OfType<CableCore>().Where(k => k.Wire != null).ToDictionary(k => (tag[k.CableId], k.Index.ToString()), k => k.Wire!.Value);
        bool Clean(EntityId id)
        {
            var w = wires.Single(x => x.Id == id);
            bool Inside(Geometry.Point2 p) => !p.Near(w.Points[0]) && !p.Near(w.Points[^1]) && w.Points.Zip(w.Points.Skip(1)).Any(s =>
                p.X >= Math.Min(s.First.X, s.Second.X) - 0.01 && p.X <= Math.Max(s.First.X, s.Second.X) + 0.01
                && p.Y >= Math.Min(s.First.Y, s.Second.Y) - 0.01 && p.Y <= Math.Max(s.First.Y, s.Second.Y) + 0.01);
            return !wires.Where(o => o.Id != id).Any(o => Inside(o.Points[0]) || Inside(o.Points[^1]));
        }
        var errs = new List<string>();
        foreach (var row in report.Strips.SelectMany(l => l.Rows).Where(x => x.Cable.Length > 0))
        {
            var e = ends[(row.Cable, row.Core)];
            if (e.From.Length == 0 || e.To.Length == 0 || e.From.Contains(", ") || e.To.Contains(", ") || !Clean(wireOf[(row.Cable, row.Core)])) continue;
            var pair = new[] { e.From, e.To }.Order(StringComparer.Ordinal);
            if (!pair.SequenceEqual(new[] { row.From, row.To }.Order(StringComparer.Ordinal)))
                errs.Add($"{row.From}→{row.To} montre {row.Cable}.{row.Core} ({e.From}→{e.To})");
        }
        return (errs.Count == 0).Label($"graine {graine.Item} : {string.Join(" ; ", errs.Take(3))}");
    }
}
