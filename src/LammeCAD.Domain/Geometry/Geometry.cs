using System.Text.Json.Serialization;

namespace LammeCAD.Domain.Geometry;

/// <summary>Point en millimètres, axe Y vers le bas (convention dessin/écran).</summary>
public readonly record struct Point2(double X, double Y)
{
    public static readonly Point2 Origin = new(0, 0);
    public static Point2 operator +(Point2 a, Vector2 v) => new(a.X + v.X, a.Y + v.Y);
    public static Point2 operator -(Point2 a, Vector2 v) => new(a.X - v.X, a.Y - v.Y);
    public static Vector2 operator -(Point2 a, Point2 b) => new(a.X - b.X, a.Y - b.Y);
    public double DistanceTo(Point2 o) => Math.Sqrt(((X - o.X) * (X - o.X)) + ((Y - o.Y) * (Y - o.Y)));

    /// <summary>Égalité à tolérance (mm) — utilisée pour les connexions fil/broche.</summary>
    public bool Near(Point2 o, double tol = Tolerance) => Math.Abs(X - o.X) <= tol && Math.Abs(Y - o.Y) <= tol;

    /// <summary>Tolérance de connexion par défaut : 0,01 mm.</summary>
    public const double Tolerance = 0.01;
}

public readonly record struct Vector2(double X, double Y)
{
    public double Length => Math.Sqrt((X * X) + (Y * Y));
}

/// <summary>Rectangle axe-aligné (mm).</summary>
public readonly record struct Rect2(double X, double Y, double Width, double Height)
{
    public static readonly Rect2 Empty = new(0, 0, -1, -1);
    [JsonIgnore] public bool IsEmpty => Width < 0 || Height < 0;
    [JsonIgnore] public double Right => X + Width;
    [JsonIgnore] public double Bottom => Y + Height;
    [JsonIgnore] public Point2 Center => new(X + (Width / 2), Y + (Height / 2));

    public static Rect2 FromPoints(Point2 a, Point2 b) =>
        new(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));

    public static Rect2 Bounding(IEnumerable<Point2> pts)
    {
        double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
        bool any = false;
        foreach (var p in pts)
        {
            any = true;
            minX = Math.Min(minX, p.X); minY = Math.Min(minY, p.Y);
            maxX = Math.Max(maxX, p.X); maxY = Math.Max(maxY, p.Y);
        }
        return any ? new Rect2(minX, minY, maxX - minX, maxY - minY) : Empty;
    }

    public bool Contains(Point2 p) => !IsEmpty && p.X >= X && p.X <= Right && p.Y >= Y && p.Y <= Bottom;
    public bool Contains(Rect2 o) => !IsEmpty && !o.IsEmpty && o.X >= X && o.Right <= Right && o.Y >= Y && o.Bottom <= Bottom;
    public bool Intersects(Rect2 o) => !IsEmpty && !o.IsEmpty && o.X <= Right && o.Right >= X && o.Y <= Bottom && o.Bottom >= Y;

    public Rect2 Union(Rect2 o)
    {
        if (IsEmpty) return o;
        if (o.IsEmpty) return this;
        double x = Math.Min(X, o.X), y = Math.Min(Y, o.Y);
        return new Rect2(x, y, Math.Max(Right, o.Right) - x, Math.Max(Bottom, o.Bottom) - y);
    }

    public Rect2 Inflate(double d) => IsEmpty ? this : new Rect2(X - d, Y - d, Width + (2 * d), Height + (2 * d));
}

/// <summary>Rotation par quarts de tour (sens horaire à l'écran).</summary>
public enum Rotation90 { R0 = 0, R90 = 90, R180 = 180, R270 = 270 }

/// <summary>Transformation d'un symbole : miroir horizontal, puis rotation, puis translation.</summary>
public readonly record struct Transform2(Point2 Position, Rotation90 Rotation = Rotation90.R0, bool Mirror = false)
{
    public Point2 Apply(Point2 local)
    {
        double x = Mirror ? -local.X : local.X, y = local.Y;
        (x, y) = Rotation switch
        {
            Rotation90.R90 => (-y, x),
            Rotation90.R180 => (-x, -y),
            Rotation90.R270 => (y, -x),
            _ => (x, y),
        };
        return new Point2(Position.X + x, Position.Y + y);
    }

    public Rect2 Apply(Rect2 r)
    {
        if (r.IsEmpty) return r;
        return Rect2.Bounding(new[] { Apply(new Point2(r.X, r.Y)), Apply(new Point2(r.Right, r.Y)), Apply(new Point2(r.Right, r.Bottom)), Apply(new Point2(r.X, r.Bottom)) });
    }
}
