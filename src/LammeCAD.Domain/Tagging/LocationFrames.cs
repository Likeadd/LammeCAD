using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;

namespace LammeCAD.Domain.Tagging;

/// <summary>Cadres de localisation (<see cref="GraphicShape.IsLocationFrame"/>) : rectangle trait mixte qui attribue une localisation aux symboles placés dedans.</summary>
public static class LocationFrames
{
    /// <summary>Rectangle du cadre (coins dans n'importe quel ordre).</summary>
    public static Rect2 Bounds(GraphicShape frame)
    {
        var a = frame.Points[0];
        var b = frame.Points[1];
        return new Rect2(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(b.X - a.X), Math.Abs(b.Y - a.Y));
    }

    /// <summary>Cadre le plus petit contenant <paramref name="p"/> (cadres imbriqués : le plus précis l'emporte ; égalité : plus petit identifiant), ou nul.</summary>
    public static GraphicShape? Find(IEnumerable<GraphicShape> frames, Point2 p)
    {
        GraphicShape? best = null;
        double bestArea = double.MaxValue;
        foreach (var f in frames)
        {
            if (!f.IsLocationFrame) continue;
            var r = Bounds(f);
            if (p.X < r.X || p.X > r.X + r.Width || p.Y < r.Y || p.Y > r.Y + r.Height) continue;
            double area = r.Width * r.Height;
            if (area < bestArea || (area == bestArea && best != null && f.Id.Value.CompareTo(best.Id.Value) < 0)) { best = f; bestArea = area; }
        }
        return best;
    }
}
