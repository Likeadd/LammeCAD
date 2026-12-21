namespace LammeCAD.Domain.Geometry;

/// <summary>
/// Routage orthogonal simple d'un fil entre deux points en contournant des rectangles (corps de symboles) : essaie les tracés en L,
/// puis en Z / U avec un segment intermédiaire placé sur la grille, et garde le plus court (un coude coûte <see cref="BendCost"/> mm).
/// Un tracé ne traverse jamais l'intérieur d'un obstacle ; longer son bord est permis (les broches sont sur le bord des symboles).
/// </summary>
public static class OrthoRouter
{
    /// <summary>Pénalité d'un coude, en mm de longueur équivalente.</summary>
    public const double BendCost = 4;

    /// <summary>Distance de recherche du segment intermédiaire au-delà des extrémités, en mm.</summary>
    public const double Reach = 80;

    /// <summary>
    /// Sommets du tracé de <paramref name="a"/> à <paramref name="b"/> (extrémités comprises). <c>Routed</c> est faux quand aucun tracé
    /// ne contourne les obstacles : le tracé rendu est alors le L horizontal d'abord.
    /// </summary>
    public static (IReadOnlyList<Point2> Points, bool Routed) Route(Point2 a, Point2 b, IReadOnlyList<Rect2> obstacles, double grid)
    {
        double step = grid > 0 ? grid : 5;
        var candidates = new List<List<Point2>>
        {
            Simplify(new() { a, new Point2(b.X, a.Y), b }),
            Simplify(new() { a, new Point2(a.X, b.Y), b }),
        };
        double minX = Math.Min(a.X, b.X) - Reach, maxX = Math.Max(a.X, b.X) + Reach, minY = Math.Min(a.Y, b.Y) - Reach, maxY = Math.Max(a.Y, b.Y) + Reach;
        for (double x = Math.Ceiling(minX / step) * step; x <= maxX; x += step)
            candidates.Add(Simplify(new() { a, new Point2(x, a.Y), new Point2(x, b.Y), b }));
        for (double y = Math.Ceiling(minY / step) * step; y <= maxY; y += step)
            candidates.Add(Simplify(new() { a, new Point2(a.X, y), new Point2(b.X, y), b }));

        List<Point2>? best = null;
        double bestCost = double.MaxValue;
        foreach (var c in candidates)
        {
            if (!Clear(c, obstacles)) continue;
            double cost = Cost(c);
            if (cost < bestCost - 1e-9) { bestCost = cost; best = c; }
        }
        return best != null ? (best, true) : (candidates[0], false);
    }

    /// <summary>Longueur plus pénalité des coudes.</summary>
    public static double Cost(IReadOnlyList<Point2> pts)
    {
        double len = 0;
        for (int i = 1; i < pts.Count; i++) len += pts[i - 1].DistanceTo(pts[i]);
        return len + (BendCost * Math.Max(0, pts.Count - 2));
    }

    /// <summary>Vrai si aucun segment ne traverse l'intérieur d'un obstacle.</summary>
    public static bool Clear(IReadOnlyList<Point2> pts, IReadOnlyList<Rect2> obstacles)
    {
        for (int i = 1; i < pts.Count; i++)
            foreach (var r in obstacles)
                if (Crosses(pts[i - 1], pts[i], r)) return false;
        return true;
    }

    private static bool Crosses(Point2 p, Point2 q, Rect2 r)
    {
        const double e = 1e-6;
        if (r.IsEmpty || r.Width <= 2 * e || r.Height <= 2 * e) return false;
        double x0 = r.X + e, x1 = r.Right - e, y0 = r.Y + e, y1 = r.Bottom - e;
        if (Math.Abs(p.Y - q.Y) < Point2.Tolerance)
            return p.Y > y0 && p.Y < y1 && Math.Max(p.X, q.X) > x0 && Math.Min(p.X, q.X) < x1;
        return p.X > x0 && p.X < x1 && Math.Max(p.Y, q.Y) > y0 && Math.Min(p.Y, q.Y) < y1;
    }

    /// <summary>Sans doublons ni sommets alignés.</summary>
    private static List<Point2> Simplify(List<Point2> pts)
    {
        var r = new List<Point2>();
        foreach (var p in pts)
        {
            if (r.Count > 0 && r[^1].Near(p)) continue;
            while (r.Count >= 2 && Aligned(r[^2], r[^1], p)) r.RemoveAt(r.Count - 1);
            r.Add(p);
        }
        return r;
    }

    private static bool Aligned(Point2 a, Point2 b, Point2 c) =>
        (Math.Abs(a.X - b.X) < Point2.Tolerance && Math.Abs(b.X - c.X) < Point2.Tolerance)
        || (Math.Abs(a.Y - b.Y) < Point2.Tolerance && Math.Abs(b.Y - c.Y) < Point2.Tolerance);
}
