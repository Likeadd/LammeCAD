using FsCheck;
using FsCheck.Xunit;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Tagging;
using static LammeCAD.Domain.Tests.Tagging.TagKit;
using Random = System.Random;

namespace LammeCAD.Domain.Tests.Tagging;

/// <summary>
/// Propriétés FsCheck. Tout l'aléa découle de la graine (toute la plage int) : rejouer avec <c>new Random(graine)</c>.
/// </summary>
public class TagPropertyTests
{
    private static readonly string[] Keys = { Coil, No, Nc, Co, Pow, Push, Motor, Term, Earth, Unknown, Coil, No };
    // m10 : blancs, casse et suffixes « .n » dans la réserve de repères
    private static readonly string[] Tags = { "", "", "", "K1", "K2", "K3", "S1", "=A-K1", "1CR", "K101", " K1 ", "k1", "K305.2", "K1.2" };

    private static Property Check(int seed, List<string> errs) =>
        (errs.Count == 0).Label($"graine {seed} : {string.Join(" | ", errs.Take(3))}");

    private static T Pick<T>(Random r, IReadOnlyList<T> xs) => xs[r.Next(xs.Count)];

    /// <summary>Projet aléatoire : 1-3 folios (numéros éventuellement égaux), composants (certains absents), repères, verrous, schéma.</summary>
    private static List<Entity> Scenario(Random r)
    {
        var folios = Enumerable.Range(0, r.Next(1, 4)).Select(_ => F(r.Next(1, 4))).ToList();
        var comps = Enumerable.Range(0, r.Next(0, 6)).Select(_ => C(Pick(r, Tags), r.Next(5) == 0 ? "M" : "",
            r.Next(6) == 0 ? ValueMap.Empty.With(TagEngine.LockedAttribute, "TRUE") : null)).ToList();
        var es = new List<Entity>(folios);
        es.AddRange(comps);
        int n = r.Next(0, 40);
        for (int i = 0; i < n; i++)
        {
            EntityId? cid = comps.Count > 0 && r.Next(3) == 0 ? comps[r.Next(comps.Count)].Id : r.Next(25) == 0 ? EntityId.New() : null;
            var s = S(Pick(r, folios), Pick(r, Keys), r.Next(1, 21), y: r.Next(0, 4) * 40, tag: Pick(r, Tags), component: cid, locked: r.Next(10) == 0);
            if (r.Next(20) == 0) s = s with { FolioId = EntityId.New() };                          // folio absent
            if (r.Next(20) == 0) s = s with { Position = new Point2(double.NaN, r.Next(2) == 0 ? -40 : double.PositiveInfinity) };
            es.Add(r.Next(10) == 0 ? s with { Attributes = s.Attributes.With(TagEngine.LocationAttribute, "L" + r.Next(3)) } : s);
        }
        var scheme = Pick(r, Enum.GetNames<TagScheme>());
        var settings = new List<(string, string)> { ("tag.scheme", scheme), ("tag.function", r.Next(2) == 0 ? "" : "P") };
        if (r.Next(2) == 0) settings.Add(($"tag.folio.{folios[0].Id}.function", "A" + r.Next(3)));
        es.Add(Project(settings.ToArray()));
        return es;
    }

    private static string Canon(TagPlan p) => string.Join(";", p.Changes) + "#" + string.Join(";", p.Issues);

    [Property(MaxTest = 300)]
    public Property Plan_is_identical_for_any_insertion_order(DoNotSize<int> graine)
    {
        var r = new Random(graine.Item);
        var es = Scenario(r);
        bool all = r.Next(2) == 0;
        var reference = Canon(TagEngine.Plan(es, Catalog, renumberExisting: all));
        var errs = new List<string>();
        if (reference != Canon(TagEngine.Plan(es.OrderBy(_ => r.Next()).ToList(), Catalog, renumberExisting: all))) errs.Add("mélange");
        if (reference != Canon(TagEngine.Plan(es.AsEnumerable().Reverse().ToList(), Catalog, renumberExisting: all))) errs.Add("ordre inverse");
        return Check(graine.Item, errs);
    }

    [Property(MaxTest = 300)]
    public Property Locks_respected_tags_unique_and_replanning_is_idempotent(DoNotSize<int> graine)
    {
        var r = new Random(graine.Item);
        var es = Scenario(r);
        bool all = r.Next(2) == 0;
        var errs = new List<string>();
        var before = DeviceModel.Build(es, Catalog);
        var lockedIds = before.Devices.Where(d => d.Locked)
            .SelectMany(d => d.Members.Select(m => m.Symbol.Id).Append(d.Component?.Id ?? d.Members[0].Symbol.Id)).ToHashSet();
        var plan = TagEngine.Plan(es, Catalog, renumberExisting: all);
        if (plan.Changes.Any(c => lockedIds.Contains(c.Entity))) errs.Add("verrou modifié");

        var after = plan.ApplyTo(es).ToList();
        var model = DeviceModel.Build(after, Catalog);
        foreach (var g in model.Devices.Where(d => d.Tag.Length > 0).GroupBy(d => d.Tag, StringComparer.Ordinal).Where(g => g.Count() > 1))
            if (g.Any(d => !d.Locked && (d.FunctionCode.Length > 0 || d.DefinitionLetter.Length > 0))) errs.Add($"repère en double {g.Key}");
        if (model.Devices.Any(d => !d.Locked && d.Tag.Length == 0 && (d.FunctionCode.Length > 0 || d.DefinitionLetter.Length > 0))) errs.Add("équipement non repéré");
        if (model.Devices.Count != before.Devices.Count) errs.Add("regroupement modifié");

        var again = TagEngine.Plan(after, Catalog, renumberExisting: all);
        if (!again.IsEmpty) errs.Add($"non idempotent : {again.Changes[0]}");
        if (all && !TagEngine.Plan(after, Catalog, renumberExisting: false).IsEmpty) errs.Add("mode nouveaux après complet");
        return Check(graine.Item, errs);
    }

    /// <summary>Fils aléatoires sur une grille de 10 mm (extrémités partagées → potentiels), numéros et verrous aléatoires.</summary>
    private static List<Entity> WireScenario(Random r)
    {
        var folios = Enumerable.Range(0, r.Next(1, 3)).Select(i => F(i + 1)).ToList();
        var es = new List<Entity>(folios);
        string[] numbers = { "", "1", "2", "A", "305" };
        string?[] types = { null, "24VDC", "230VAC" };
        for (int i = r.Next(0, 30); i > 0; i--)
        {
            var a = new Point2(r.Next(0, 12) * 10, r.Next(0, 6) * 10);
            var b = r.Next(2) == 0 ? new Point2(a.X + (r.Next(1, 4) * 10), a.Y) : new Point2(a.X, a.Y + (r.Next(1, 4) * 10));
            var w = W(Pick(r, folios), (a.X, a.Y), (b.X, b.Y)) with { WireType = Pick(r, types), Number = Pick(r, numbers) };
            es.Add(r.Next(6) == 0 ? w with { NumberLocked = true } : w);
        }
        es.Add(Project(("wire.scheme", Pick(r, Enum.GetNames<WireNumberScheme>()))));
        return es;
    }

    [Property(MaxTest = 300)]
    public Property Wire_numbering_permutation_locks_consistency_idempotence(DoNotSize<int> graine)
    {
        var r = new Random(graine.Item);
        var es = WireScenario(r);
        bool all = r.Next(2) == 0;
        var pots = ComputePotentials(es);
        var plan = WireNumbering.Plan(es, pots, renumberExisting: all);
        var errs = new List<string>();
        var shuffled = es.OrderBy(_ => r.Next()).ToList();
        var p2 = WireNumbering.Plan(shuffled, ComputePotentials(shuffled), renumberExisting: all);
        if (string.Join(";", p2.Changes) + "#" + string.Join(";", p2.Issues) != string.Join(";", plan.Changes) + "#" + string.Join(";", plan.Issues)) errs.Add("mélange");

        var wires = es.OfType<Wire>().ToDictionary(w => w.Id);
        if (plan.Changes.Any(c => wires[c.Wire].NumberLocked && !string.IsNullOrWhiteSpace(wires[c.Wire].Number))) errs.Add("fil verrouillé modifié");

        var after = plan.ApplyTo(es).ToList();
        var byId = after.OfType<Wire>().ToDictionary(w => w.Id);
        var conflicted = plan.Issues.Where(i => i.Kind == TagIssueKind.WireNumberConflict).Select(i => i.Subject).ToHashSet();
        var owner = new Dictionary<string, int>(StringComparer.Ordinal);
        int gi = 0;
        foreach (var p in pots.Potentials)
        {
            var ws = p.Members.Where(m => m.IsWire).Select(m => byId[m.Entity]).ToList();
            if (ws.Count == 0 || ws.Any(w => conflicted.Contains(w.Id))) continue;
            var nums = ws.Select(w => w.Number?.Trim()).Distinct().ToList();
            if (nums.Count != 1 || string.IsNullOrEmpty(nums[0])) { errs.Add($"potentiel {p.Id} : {string.Join(",", nums)}"); continue; }
            gi++;
            if (owner.TryGetValue(nums[0]!, out _) && !ws.Any(w => w.NumberLocked && !string.IsNullOrWhiteSpace(w.Number))) errs.Add($"numéro {nums[0]} sur 2 potentiels");
            owner[nums[0]!] = gi;
        }

        var again = WireNumbering.Plan(after, ComputePotentials(after), renumberExisting: all);
        if (!again.IsEmpty) errs.Add($"non idempotent : {again.Changes[0]}");
        return Check(graine.Item, errs);
    }
}
