using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Symbols;

namespace LammeCAD.Domain.Geometry;

/// <summary>Boîtes englobantes et distances de sélection des entités (pur, sans rendu).</summary>
public static class EntityGeometry
{
    /// <summary>Boîte englobante d'une entité dessinée ; <see cref="Rect2.Empty"/> pour une entité non graphique.</summary>
    public static Rect2 Bounds(Entity e, ISymbolCatalog? catalog = null) => e switch
    {
        GraphicShape s => ShapeBounds(s),
        TextItem t => TextBox(t),
        SymbolInstance i => SymbolBounds(i, catalog),
        Wire w => Rect2.Bounding(w.Points),
        FolioImage im => im.Box,
        _ => Rect2.Empty,
    };

    private static Rect2 ShapeBounds(GraphicShape s) => s.Kind switch
    {
        ShapeKind.Circle or ShapeKind.Arc when s.Points.Count > 0 =>
            new Rect2(s.Points[0].X - s.Radius, s.Points[0].Y - s.Radius, 2 * s.Radius, 2 * s.Radius),
        ShapeKind.Rect when s.Points.Count >= 2 => Rect2.FromPoints(s.Points[0], s.Points[1]),
        _ => Rect2.Bounding(s.Points),
    };

    public static Rect2 SymbolBounds(SymbolInstance i, ISymbolCatalog? catalog)
    {
        var def = catalog?.Find(i.SymbolKey);
        var local = def?.Bounds() ?? new Rect2(-5, -5, 10, 10);
        return i.Transform.Apply(local);
    }

    /// <summary>Boîte du texte (tient compte de l'ancrage et de l'angle).</summary>
    public static Rect2 TextBox(TextItem t)
    {
        double w = Math.Max(t.Text.Length, 1) * t.Height * 0.6, h = t.Height;
        var (ax, ay) = t.Anchor switch
        {
            TextAnchor.TopLeft => (0.0, 0.0), TextAnchor.TopCenter => (0.5, 0.0), TextAnchor.TopRight => (1.0, 0.0),
            TextAnchor.MiddleLeft => (0.0, 0.5), TextAnchor.Center => (0.5, 0.5), TextAnchor.MiddleRight => (1.0, 0.5),
            TextAnchor.BottomLeft => (0.0, 1.0), TextAnchor.BottomCenter => (0.5, 1.0), _ => (1.0, 1.0),
        };
        double x0 = -ax * w, y0 = -ay * h;
        double rad = t.Angle * Math.PI / 180, cos = Math.Cos(rad), sin = Math.Sin(rad);
        Point2 P(double x, double y) => new(t.Position.X + (x * cos) - (y * sin), t.Position.Y + (x * sin) + (y * cos));
        return Rect2.Bounding(new[] { P(x0, y0), P(x0 + w, y0), P(x0 + w, y0 + h), P(x0, y0 + h) });
    }

    /// <summary>Distance (mm) du point au tracé de l'entité ; 0 à l'intérieur d'un symbole, d'un texte ou d'une forme pleine.</summary>
    public static double Distance(Entity e, Point2 p, ISymbolCatalog? catalog = null) => e switch
    {
        GraphicShape s => ShapeDistance(s, p),
        Wire w => PolylineDistance(w.Points, p),
        TextItem or SymbolInstance or FolioImage => RectDistance(Bounds(e, catalog), p),
        _ => double.PositiveInfinity,
    };

    private static double ShapeDistance(GraphicShape s, Point2 p)
    {
        switch (s.Kind)
        {
            case ShapeKind.Line or ShapeKind.Polyline:
                return PolylineDistance(s.Points, p);
            case ShapeKind.Rect when s.Points.Count >= 2:
                var r = Rect2.FromPoints(s.Points[0], s.Points[1]);
                if (s.Filled && r.Contains(p)) return 0;
                return Math.Min(Math.Min(SegDistance(p, new(r.X, r.Y), new(r.Right, r.Y)), SegDistance(p, new(r.Right, r.Y), new(r.Right, r.Bottom))),
                                Math.Min(SegDistance(p, new(r.Right, r.Bottom), new(r.X, r.Bottom)), SegDistance(p, new(r.X, r.Bottom), new(r.X, r.Y))));
            case ShapeKind.Circle when s.Points.Count >= 1:
                double dc = p.DistanceTo(s.Points[0]);
                return s.Filled && dc <= s.Radius ? 0 : Math.Abs(dc - s.Radius);
            case ShapeKind.Arc when s.Points.Count >= 1:
                var c = s.Points[0];
                double ang = Math.Atan2(p.Y - c.Y, p.X - c.X) * 180 / Math.PI;
                if (InSweep(ang, s.StartAngle, s.SweepAngle)) return Math.Abs(p.DistanceTo(c) - s.Radius);
                return Math.Min(p.DistanceTo(ArcPoint(c, s.Radius, s.StartAngle)), p.DistanceTo(ArcPoint(c, s.Radius, s.StartAngle + s.SweepAngle)));
            default:
                return double.PositiveInfinity;
        }
    }

    public static Point2 ArcPoint(Point2 c, double r, double deg) =>
        new(c.X + (r * Math.Cos(deg * Math.PI / 180)), c.Y + (r * Math.Sin(deg * Math.PI / 180)));

    /// <summary>Angle dans l'arc [start, start+sweep] (sweep signé, modulo 360).</summary>
    public static bool InSweep(double angle, double start, double sweep)
    {
        double a0 = sweep >= 0 ? start : start + sweep, len = Math.Abs(sweep);
        if (len >= 360) return true;
        double d = (((angle - a0) % 360) + 360) % 360;
        return d <= len;
    }

    private static double PolylineDistance(IReadOnlyList<Point2> pts, Point2 p)
    {
        if (pts.Count == 0) return double.PositiveInfinity;
        if (pts.Count == 1) return p.DistanceTo(pts[0]);
        double best = double.PositiveInfinity;
        for (int i = 1; i < pts.Count; i++) best = Math.Min(best, SegDistance(p, pts[i - 1], pts[i]));
        return best;
    }

    public static double SegDistance(Point2 p, Point2 a, Point2 b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y, l2 = (dx * dx) + (dy * dy);
        double t = l2 == 0 ? 0 : Math.Clamp((((p.X - a.X) * dx) + ((p.Y - a.Y) * dy)) / l2, 0, 1);
        return p.DistanceTo(new Point2(a.X + (t * dx), a.Y + (t * dy)));
    }

    private static double RectDistance(Rect2 r, Point2 p)
    {
        if (r.IsEmpty) return double.PositiveInfinity;
        double dx = Math.Max(Math.Max(r.X - p.X, 0), p.X - r.Right), dy = Math.Max(Math.Max(r.Y - p.Y, 0), p.Y - r.Bottom);
        return Math.Sqrt((dx * dx) + (dy * dy));
    }
}
