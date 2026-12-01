using LammeCAD.Application.Documents;
using LammeCAD.Application.Scene;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;

namespace LammeCAD.Application.Tools;

/// <summary>Fils reroutés et extrémités qui n'ont pas pu suivre leur broche (laissées en place, donc déconnectées).</summary>
public sealed record RubberBandResult(IReadOnlyList<Wire> Moved, int Disconnected);

/// <summary>
/// Retenue de câblage (spec P12 § 4) : fils non concernés dont une extrémité est posée sur une broche qui bouge. Le déplacement est
/// donné <b>par extrémité</b> (<c>position de broche avant → après</c>), ce qui couvre translation, rotation, miroir et remplacement de
/// symbole. Un coude est inséré là où le segment adjacent cesserait d'être orthogonal ; si le fil ne peut pas rester orthogonal, il
/// reste en place et ses extrémités mobiles sont comptées comme déconnectées. Dérivations en T : un fil dont une extrémité était posée
/// sur un fil rerouté (et qui n'y est plus) suit en rejoignant le point le plus proche du nouveau tracé (un niveau, mêmes règles).
/// </summary>
public static class WireRubberBand
{
    /// <param name="doc">Document (fils lus à leur état courant).</param>
    /// <param name="index">Index spatial (fils proches des broches).</param>
    /// <param name="folio">Folio des broches.</param>
    /// <param name="exclude">Entités transformées elles-mêmes (sélection) : jamais reroutées.</param>
    /// <param name="pins">Positions des broches avant transformation.</param>
    /// <param name="move">Position après pour une position avant ; nul = ne bouge pas.</param>
    public static RubberBandResult Compute(ProjectDocument doc, SceneIndex index, EntityId folio, IReadOnlyCollection<EntityId> exclude,
        IReadOnlyList<Point2> pins, Func<Point2, Point2?> move)
    {
        ArgumentNullException.ThrowIfNull(index);
        return Compute(doc, index.Query, folio, exclude, pins, move);
    }

    /// <summary>
    /// Même calcul avec une recherche fournie (folio, zone → identifiants candidats) : un appelant qui connaît déjà les seuls fils concernés
    /// (ex. fils d'une occurrence de macro) évite de construire un index de scène complet. La recherche peut rendre un sur-ensemble.
    /// </summary>
    public static RubberBandResult Compute(ProjectDocument doc, Func<EntityId, Rect2, IEnumerable<EntityId>> query, EntityId folio, IReadOnlyCollection<EntityId> exclude,
        IReadOnlyList<Point2> pins, Func<Point2, Point2?> move)
    {
        ArgumentNullException.ThrowIfNull(query);
        var result = new List<Wire>();
        int lost = 0;
        if (pins.Count == 0) return new RubberBandResult(result, 0);
        const double tol = Point2.Tolerance;
        var skip = exclude as ISet<EntityId> ?? exclude.ToHashSet();
        var seen = new HashSet<EntityId>();
        foreach (var pin in pins)
        {
            foreach (var id in query(folio, new Rect2(pin.X - tol, pin.Y - tol, 2 * tol, 2 * tol)).ToList())
            {
                if (skip.Contains(id) || !seen.Add(id) || doc.Get(id) is not Wire w || w.Points.Count < 2) continue;
                Point2? first = pins.Any(q => q.Near(w.Points[0], tol)) ? Moved(move(w.Points[0]), w.Points[0]) : null;
                Point2? last = pins.Any(q => q.Near(w.Points[^1], tol)) ? Moved(move(w.Points[^1]), w.Points[^1]) : null;
                if (first == null && last == null) continue;
                var r = Reroute(w, first, last);
                if (r != null && Wire.IsOrthogonal(r.Points)) result.Add(r);
                else lost += (first != null ? 1 : 0) + (last != null ? 1 : 0);
            }
        }
        // Dérivations : chaque extrémité est confrontée à TOUS les fils reroutés (un échelon entre deux rails suit des deux côtés), un seul reroutage par fil.
        var rerouted = result.Select(r => (Before: doc.Get<Wire>(r.Id)!.Points, After: r.Points)).ToList();
        var candidates = new HashSet<EntityId>();
        foreach (var (before, _) in rerouted)
        {
            var box = Rect2.FromPoints(new Point2(before.Min(p => p.X) - tol, before.Min(p => p.Y) - tol), new Point2(before.Max(p => p.X) + tol, before.Max(p => p.Y) + tol));
            foreach (var id in query(folio, box)) if (!skip.Contains(id) && !seen.Contains(id)) candidates.Add(id);
        }
        Point2? Follow(Point2 end)
        {
            foreach (var (before, after) in rerouted)
                if (OnPolyline(before, end)) return OnPolyline(after, end) ? null : Closest(after, end);
            return null;
        }
        foreach (var id in candidates.OrderBy(i => i.Value))
        {
            if (doc.Get(id) is not Wire b || b.Points.Count < 2) continue;
            Point2? first = Follow(b.Points[0]), last = Follow(b.Points[^1]);
            if (first == null && last == null) continue;
            seen.Add(id);
            var rb = Reroute(b, first, last);
            if (rb != null && Wire.IsOrthogonal(rb.Points)) result.Add(rb);
            else lost += (first != null ? 1 : 0) + (last != null ? 1 : 0);
        }
        return new RubberBandResult(result, lost);
    }

    private static bool OnPolyline(IReadOnlyList<Point2> pts, Point2 p)
    {
        for (int i = 1; i < pts.Count; i++)
            if (Closest(pts[i - 1], pts[i], p).Near(p)) return true;
        return false;
    }

    private static Point2 Closest(IReadOnlyList<Point2> pts, Point2 p)
    {
        var best = pts[0];
        double bd = double.MaxValue;
        for (int i = 1; i < pts.Count; i++)
        {
            var c = Closest(pts[i - 1], pts[i], p);
            double d = ((c.X - p.X) * (c.X - p.X)) + ((c.Y - p.Y) * (c.Y - p.Y));
            if (d < bd) { bd = d; best = c; }
        }
        return best;
    }

    private static Point2 Closest(Point2 a, Point2 b, Point2 p)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y, l2 = (dx * dx) + (dy * dy);
        if (l2 < 1e-12) return a;
        double t = Math.Clamp((((p.X - a.X) * dx) + ((p.Y - a.Y) * dy)) / l2, 0, 1);
        return new Point2(a.X + (t * dx), a.Y + (t * dy));
    }

    /// <summary>Paires (avant, après) → fonction de déplacement (tolérance de connexion).</summary>
    public static Func<Point2, Point2?> FromPairs(IReadOnlyList<(Point2 Before, Point2 After)> pairs) => p =>
    {
        foreach (var (b, a) in pairs) if (b.Near(p)) return a;
        return null;
    };

    private static Point2? Moved(Point2? to, Point2 from) => to is { } t && !t.Near(from, 0) ? t : null;

    private static Wire? Reroute(Wire w, Point2? newFirst, Point2? newLast)
    {
        var old = w.Points;
        int n = old.Count;
        bool IsMoved(int i) => (i == 0 && newFirst != null) || (i == n - 1 && newLast != null);
        Point2 At(int i) => i == 0 && newFirst is { } f ? f : i == n - 1 && newLast is { } l ? l : old[i];
        var pts = new List<Point2>(n + 2);
        for (int i = 0; i < n; i++)
        {
            bool moved = IsMoved(i);
            var cur = At(i);
            if (i > 0)
            {
                var prev = pts[^1];
                bool prevMoved = IsMoved(i - 1);
                bool ortho = Math.Abs(prev.X - cur.X) < Point2.Tolerance || Math.Abs(prev.Y - cur.Y) < Point2.Tolerance;
                if (!ortho && prevMoved != moved)
                {
                    // Le coude garde l'orientation d'origine du segment côté point fixe et rejoint l'extrémité mobile par la perpendiculaire.
                    bool wasHorizontal = Math.Abs(old[i - 1].Y - old[i].Y) < Point2.Tolerance;
                    var fixedPt = moved ? prev : cur;
                    var movedPt = moved ? cur : prev;
                    pts.Add(wasHorizontal ? new Point2(movedPt.X, fixedPt.Y) : new Point2(fixedPt.X, movedPt.Y));
                }
            }
            pts.Add(cur);
        }
        var clean = new List<Point2>(pts.Count);
        foreach (var p in pts)
            if (clean.Count == 0 || !clean[^1].Near(p)) clean.Add(p);
        return clean.Count < 2 ? null : w with { Points = new ValueList<Point2>(clean) };
    }
}
