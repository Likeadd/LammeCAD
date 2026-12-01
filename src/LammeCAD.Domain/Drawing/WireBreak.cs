using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;

namespace LammeCAD.Domain.Drawing;

/// <summary>Motif de refus d'une coupure de fil.</summary>
public enum WireBreakRefusal
{
    /// <summary>Le point n'est sur aucun segment du fil.</summary>
    NotOnWire,
    /// <summary>Le point est une extrémité du fil.</summary>
    AtEndpoint,
    /// <summary>Le point est un coude du fil.</summary>
    AtBend,
    /// <summary>Écart demandé : le segment coupé est trop court pour l'écart, d'un côté comme de l'autre.</summary>
    SegmentTooShort,
    /// <summary>Écart négatif ou non fini.</summary>
    InvalidGap,
}

/// <summary>Les deux parties d'un fil coupé : <see cref="First"/> garde l'Id d'origine.</summary>
public sealed record WireBreakResult(Wire First, Wire Second);

/// <summary>
/// Coupure d'un fil en deux (spec P12 § 7, <c>wire.break</c>). Sans écart : les deux parties partagent le point de coupure (même potentiel) ;
/// la 2e partie reçoit un nouvel Id et les mêmes valeurs (numéro, verrou, couleur, type, calque, ordre Z). Avec écart (un pas de grille) :
/// la 2e partie commence « gap » mm plus loin sur le même segment (ou la 1re finit plus tôt si la place manque en aval) ;
/// elle perd son numéro et son verrou (deux potentiels distincts : aucun numéro dupliqué, I3). Fonction pure.
/// </summary>
public static class WireBreak
{
    public static Result<WireBreakResult, WireBreakRefusal> Split(Wire wire, Point2 at, double gap, EntityId secondId)
    {
        ArgumentNullException.ThrowIfNull(wire);
        if (!double.IsFinite(gap) || gap < 0) return Fail(WireBreakRefusal.InvalidGap);
        var pts = wire.Points;
        const double tol = Point2.Tolerance;
        for (int i = 0; i < pts.Count; i++)
            if (Near(pts[i], at, tol)) return Fail(i == 0 || i == pts.Count - 1 ? WireBreakRefusal.AtEndpoint : WireBreakRefusal.AtBend);

        for (int k = 0; k + 1 < pts.Count; k++)
        {
            Point2 a = pts[k], b = pts[k + 1];
            if (Near(a, b, tol)) continue;
            bool horizontal = Math.Abs(a.Y - b.Y) < tol;
            Point2 cut;
            if (horizontal)
            {
                if (Math.Abs(at.Y - a.Y) > tol || at.X < Math.Min(a.X, b.X) - tol || at.X > Math.Max(a.X, b.X) + tol) continue;
                cut = new Point2(at.X, a.Y);
            }
            else
            {
                if (Math.Abs(at.X - a.X) > tol || at.Y < Math.Min(a.Y, b.Y) - tol || at.Y > Math.Max(a.Y, b.Y) + tol) continue;
                cut = new Point2(a.X, at.Y);
            }
            Point2 end1 = cut, start2 = cut;
            if (gap > 0)
            {
                double len = a.DistanceTo(b);
                double dx = (b.X - a.X) / len, dy = (b.Y - a.Y) / len;
                if (cut.DistanceTo(b) > gap + tol) start2 = new Point2(cut.X + (dx * gap), cut.Y + (dy * gap));
                else if (a.DistanceTo(cut) > gap + tol) end1 = new Point2(cut.X - (dx * gap), cut.Y - (dy * gap));
                else return Fail(WireBreakRefusal.SegmentTooShort);
            }
            var first = pts.Take(k + 1).Append(end1).ToValueList();
            var second = new[] { start2 }.Concat(pts.Skip(k + 1)).ToValueList();
            var w1 = wire with { Points = first };
            var w2 = wire with { Id = secondId, Points = second };
            if (gap > 0) w2 = w2 with { Number = null, NumberLocked = false };
            return Result<WireBreakResult, WireBreakRefusal>.Ok(new WireBreakResult(w1, w2));
        }
        return Fail(WireBreakRefusal.NotOnWire);
    }

    /// <summary>Point du fil le plus proche de <paramref name="p"/> (projection sur le segment le plus proche ; à égalité, le premier).</summary>
    public static Point2 NearestPoint(Wire wire, Point2 p)
    {
        ArgumentNullException.ThrowIfNull(wire);
        var pts = wire.Points;
        if (pts.Count == 0) return p;
        Point2 best = pts[0];
        double bestD = double.MaxValue;
        for (int k = 0; k + 1 < pts.Count; k++)
        {
            Point2 a = pts[k], b = pts[k + 1];
            double len2 = ((b.X - a.X) * (b.X - a.X)) + ((b.Y - a.Y) * (b.Y - a.Y));
            double t = len2 <= 0 ? 0 : Math.Clamp((((p.X - a.X) * (b.X - a.X)) + ((p.Y - a.Y) * (b.Y - a.Y))) / len2, 0, 1);
            var q = new Point2(a.X + (t * (b.X - a.X)), a.Y + (t * (b.Y - a.Y)));
            double d = q.DistanceTo(p);
            if (d < bestD) { bestD = d; best = q; }
        }
        return best;
    }

    /// <summary>Vrai si <paramref name="p"/> est sur le fil (tolérance <see cref="Point2.Tolerance"/>).</summary>
    public static bool IsOn(Wire wire, Point2 p) => NearestPoint(wire, p).DistanceTo(p) <= Point2.Tolerance;

    private static bool Near(Point2 p, Point2 q, double tol) => Math.Abs(p.X - q.X) <= tol && Math.Abs(p.Y - q.Y) <= tol;

    private static Result<WireBreakResult, WireBreakRefusal> Fail(WireBreakRefusal r) => Result<WireBreakResult, WireBreakRefusal>.Fail(r);
}
