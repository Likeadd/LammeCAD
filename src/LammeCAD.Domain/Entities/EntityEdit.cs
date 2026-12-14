using LammeCAD.Domain.Geometry;

namespace LammeCAD.Domain.Entities;

/// <summary>Transformations pures d'entités (déplacement, rotation, miroir) — retournent une nouvelle entité.</summary>
public static class EntityEdit
{
    public static Entity Translate(this Entity e, Vector2 d)
    {
        if (d.X == 0 && d.Y == 0) return e;
        return e switch
        {
            GraphicShape s => s with { Points = Shift(s.Points, d) },
            Wire w => w with { Points = Shift(w.Points, d) },
            TextItem t => t with { Position = t.Position + d },
            SymbolInstance i => i with { Position = i.Position + d },
            LayoutView v => v with { Origin = v.Origin + d },
            FolioImage im => im with { Box = im.Box with { X = im.Box.X + d.X, Y = im.Box.Y + d.Y } },
            _ => e,
        };
    }

    private static ValueList<Point2> Shift(ValueList<Point2> pts, Vector2 d) => new(pts.Select(p => p + d));

    /// <summary>Rotation de 90° (sens horaire à l'écran) autour d'un centre, <paramref name="quarterTurns"/> fois.</summary>
    public static Entity RotateAround(this Entity e, Point2 c, int quarterTurns)
    {
        int q = ((quarterTurns % 4) + 4) % 4;
        if (q == 0) return e;
        Point2 R(Point2 p)
        {
            double dx = p.X - c.X, dy = p.Y - c.Y;
            for (int k = 0; k < q; k++) (dx, dy) = (-dy, dx);
            return new Point2(c.X + dx, c.Y + dy);
        }
        ValueList<Point2> RP(ValueList<Point2> pts) => new(pts.Select(R));
        return e switch
        {
            GraphicShape s => s with { Points = RP(s.Points), StartAngle = s.StartAngle + (90 * q) },
            Wire w => w with { Points = RP(w.Points) },
            TextItem t => t with { Position = R(t.Position), Angle = (t.Angle + (90 * q)) % 360 },
            SymbolInstance i => i with { Position = R(i.Position), Rotation = (Rotation90)((((int)i.Rotation / 90) + q) % 4 * 90) },
            FolioImage im => Recenter(im, R(Center(im.Box))),   // l'image n'est jamais tournée : seul son centre suit la rotation
            _ => e,
        };
    }

    /// <summary>
    /// Miroir horizontal autour de l'axe vertical d'abscisse <paramref name="x"/>. Symbole : position, bascule de <c>Mirror</c> et
    /// rotation inversée (le miroir du monde conjugue la rotation) ; texte : position seule (jamais d'écriture inversée) ;
    /// formes et fils : géométrie (arc : départ 180° − a, ouverture opposée). Deux miroirs successifs rendent l'entité d'origine.
    /// </summary>
    public static Entity MirrorAcross(this Entity e, double x)
    {
        Point2 M(Point2 p) => new((2 * x) - p.X, p.Y);
        ValueList<Point2> MP(ValueList<Point2> pts) => new(pts.Select(M));
        return e switch
        {
            GraphicShape { Kind: ShapeKind.Arc } s => s with { Points = MP(s.Points), StartAngle = 180 - s.StartAngle, SweepAngle = -s.SweepAngle },
            GraphicShape s => s with { Points = MP(s.Points) },
            Wire w => w with { Points = MP(w.Points) },
            TextItem t => t with { Position = M(t.Position) },
            SymbolInstance i => i with { Position = M(i.Position), Mirror = !i.Mirror, Rotation = (Rotation90)((360 - (int)i.Rotation) % 360) },
            FolioImage im => Recenter(im, M(Center(im.Box))),   // jamais d'image inversée : seule sa place suit le miroir
            _ => e,
        };
    }

    private static Point2 Center(Rect2 r) => new(r.X + (r.Width / 2), r.Y + (r.Height / 2));

    private static FolioImage Recenter(FolioImage im, Point2 c) => im with { Box = im.Box with { X = c.X - (im.Box.Width / 2), Y = c.Y - (im.Box.Height / 2) } };
}
