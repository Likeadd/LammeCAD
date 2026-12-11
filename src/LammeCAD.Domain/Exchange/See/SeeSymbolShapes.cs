using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Symbols;

namespace LammeCAD.Domain.Exchange.See;

/// <summary>Broche à placer, en mm par rapport au point d'insertion (axe Y vers le bas) ; <see cref="Source"/> : identifiant de la broche d'origine.</summary>
public sealed record ShapePin(long Source, string Name, Point2 At);

/// <summary>Symbole retenu et correspondance broche d'origine → broche LammeCAD.</summary>
public sealed record ShapeMatch(SymbolDefinition Definition, Point2 Offset, Rotation90 Rotation, bool Mirror, IReadOnlyDictionary<long, string> Pins);

/// <summary>
/// Choix du dessin d'un symbole importé : un symbole du catalogue LammeCAD si toutes ses broches tombent sur celles d'origine, sinon un symbole tracé ici
/// (cadre, cercle, pôles de coupure). Aucun dessin de SEE n'est lu ni copié. Pur et déterministe.
/// </summary>
public static class SeeSymbolShapes
{
    public const string KeyPrefix = "user.import.";
    public const double PinGrid = 5;

    public static bool OnGrid(Point2 p) => Near(p.X / PinGrid) && Near(p.Y / PinGrid);

    private static bool Near(double v) => Math.Abs(v - Math.Round(v)) < 1e-6;

    /// <summary>Première définition dont les broches coïncident ; à égalité, l'orientation qui garde le neutre et le n° 1 à leur place.</summary>
    public static ShapeMatch? Fit(IEnumerable<SymbolDefinition> candidates, IReadOnlyList<ShapePin> pins)
    {
        if (pins.Count == 0) return null;
        foreach (var def in candidates)
        {
            if (def.ConnectionPoints.Count != pins.Count) continue;
            ShapeMatch? best = null;
            int bestScore = -1;
            foreach (var mirror in new[] { false, true })
                foreach (var rot in Enum.GetValues<Rotation90>())
                {
                    var t = new Transform2(Point2.Origin, rot, mirror);
                    var at = def.ConnectionPoints.Select(c => (c.Id, P: t.Apply(c.Position))).ToList();
                    var offset = new Point2(pins.Min(p => p.At.X) - at.Min(a => a.P.X), pins.Min(p => p.At.Y) - at.Min(a => a.P.Y));
                    var map = new Dictionary<long, string>();
                    int score = 0;
                    foreach (var pin in pins)
                    {
                        var hit = at.FirstOrDefault(a => new Point2(a.P.X + offset.X, a.P.Y + offset.Y).Near(pin.At));
                        if (hit.Id == null || map.ContainsValue(hit.Id)) { map.Clear(); break; }
                        map[pin.Source] = hit.Id;
                        bool neutral = pin.Name.StartsWith('N');
                        if (neutral && hit.Id.StartsWith('N')) score += 4;
                        else if (pin.Name.Length > 0 && pin.Name == hit.Id) score += 1;
                    }
                    if (map.Count != pins.Count || score <= bestScore) continue;
                    (best, bestScore) = (new ShapeMatch(def, offset, rot, mirror, map), score);
                }
            if (best != null) return best;
        }
        return null;
    }

    /// <summary>
    /// Symbole tracé par LammeCAD sur les broches d'origine. <paramref name="box"/> : encombrement en mm. <paramref name="outline"/> : contour de l'équipement
    /// entier quand le symbole n'en est qu'une partie (seuls les bords communs sont tracés).
    /// </summary>
    public static ShapeMatch Draw(SymbolRole role, string letter, string name, Rect2 box, IReadOnlyList<ShapePin> pins, Rect2? outline = null)
    {
        var ids = new Dictionary<long, string>();
        var used = new HashSet<string>(StringComparer.Ordinal);
        var points = new List<ConnectionPoint>();
        foreach (var (p, i) in pins.Select((p, i) => (p, i)))
        {
            var id = Clean(p.Name);
            if (id.Length == 0 || !used.Add(id))
            {
                int n = i + 1;
                while (!used.Add(id = "p" + n.ToString(CultureInfo.InvariantCulture))) n++;
            }
            ids[p.Source] = id;
            points.Add(new ConnectionPoint { Id = id, Position = p.At, Label = Clean(p.Name) });
        }
        var shapes = role == SymbolRole.Protection && Poles(pins) is { } poles ? Switch(poles)
            : outline == null && pins.Count <= 1 && box.Width <= PinGrid && box.Height <= PinGrid ? Dot(pins.Count == 1 ? pins[0].At : Center(box))
            : Box(box, pins, outline ?? box);
        var def = new SymbolDefinition
        {
            Key = "", Name = name, Category = "Import", Role = role, FunctionLetter = letter, Primitives = shapes.ToValueList(), ConnectionPoints = points.ToValueList(),
        };
        return new ShapeMatch(def with { Key = KeyPrefix + Signature(def) }, Point2.Origin, Rotation90.R0, false, ids);
    }

    /// <summary>Petite flèche de départ ou d'arrivée sans correspondant dans le dossier.</summary>
    public static ShapeMatch Arrow(long pin, Point2 direction)
    {
        var (dx, dy) = (Math.Sign(direction.X), Math.Sign(direction.Y));
        if (dx != 0) dy = 0; else if (dy == 0) dx = 1;
        Point2 At(double along, double across) => new((dx * along) - (dy * across), (dy * along) + (dx * across));
        var def = new SymbolDefinition
        {
            Key = KeyPrefix + "arrow_" + (dx > 0 ? "right" : dx < 0 ? "left" : dy > 0 ? "down" : "up"), Name = "Liaison extérieure", Category = "Import", Role = SymbolRole.Generic,
            Primitives = ValueList.Of(Line(At(0, 0), At(1.5, 0)), new SymbolPrimitive { Kind = PrimitiveKind.Polyline, Points = ValueList.Of(At(1.5, -1), At(4, 0), At(1.5, 1), At(1.5, -1)) }),
            ConnectionPoints = ValueList.Of(new ConnectionPoint { Id = "1", Position = Point2.Origin }),
        };
        return new ShapeMatch(def, Point2.Origin, Rotation90.R0, false, new Dictionary<long, string> { [pin] = "1" });
    }

    /// <summary>Pôles alignés deux à deux (même X ou même Y) ; nul si les broches ne forment pas des pôles.</summary>
    private static List<(Point2 A, Point2 B)>? Poles(IReadOnlyList<ShapePin> pins)
    {
        if (pins.Count is < 2 or > 8 || pins.Count % 2 != 0) return null;
        List<(Point2, Point2)>? Try(Func<Point2, double> key, Func<Point2, double> along)
        {
            var r = new List<(Point2, Point2)>();
            foreach (var g in pins.GroupBy(p => Math.Round(key(p.At), 2)).OrderBy(g => g.Key))
            {
                var two = g.OrderBy(p => along(p.At)).ToList();
                if (two.Count != 2 || two[0].At.Near(two[1].At)) return null;
                r.Add((two[0].At, two[1].At));
            }
            // tous les pôles ont la même étendue
            return r.Select(p => (Math.Round(along(p.Item1), 2), Math.Round(along(p.Item2), 2))).Distinct().Count() == 1 ? r : null;
        }
        var horizontal = Try(p => p.Y, p => p.X);
        var vertical = Try(p => p.X, p => p.Y);
        if (horizontal == null || vertical == null) return horizontal ?? vertical;
        // carré de broches : le n° 1 et le n° 2 sont les deux extrémités d'un même pôle
        var one = pins.FirstOrDefault(p => p.Name == "1");
        var two = pins.FirstOrDefault(p => p.Name == "2");
        return one != null && two != null && Math.Abs(one.At.Y - two.At.Y) < 0.01 ? horizontal : vertical;
    }

    private static List<SymbolPrimitive> Switch(List<(Point2 A, Point2 B)> poles)
    {
        var r = new List<SymbolPrimitive>();
        var middles = new List<Point2>();
        foreach (var (a, b) in poles)
        {
            double dx = b.X - a.X, dy = b.Y - a.Y, len = Math.Abs(dx) + Math.Abs(dy);
            var (ux, uy) = (dx / len, dy / len);
            Point2 At(double f, double across) => new(a.X + (dx * f) + (uy * across), a.Y + (dy * f) - (ux * across));
            double open = Math.Min(2.5, len * 0.25);
            r.Add(Line(a, At(0.3, 0)));
            r.Add(Line(At(0.7, 0), b));
            r.Add(Line(At(0.7, 0), At(0.3, open)));
            middles.Add(At(0.5, open / 2));
        }
        if (middles.Count > 1) r.Add(Line(middles[0], middles[^1]));   // liaison mécanique des pôles
        return r;
    }

    private static List<SymbolPrimitive> Dot(Point2 p) => new() { new SymbolPrimitive { Kind = PrimitiveKind.Circle, Points = ValueList.Of(p), Radius = 1 } };

    private static List<SymbolPrimitive> Box(Rect2 box, IReadOnlyList<ShapePin> pins, Rect2 outline)
    {
        var r = new List<SymbolPrimitive>();
        if (outline == box) r.Add(new SymbolPrimitive { Kind = PrimitiveKind.Rect, Points = ValueList.Of(new Point2(box.X, box.Y), new Point2(box.Right, box.Bottom)) });
        else
        {
            static bool Same(double a, double b) => Math.Abs(a - b) < 0.01;
            if (Same(box.X, outline.X)) r.Add(Line(new(box.X, box.Y), new(box.X, box.Bottom)));
            if (Same(box.Right, outline.Right)) r.Add(Line(new(box.Right, box.Y), new(box.Right, box.Bottom)));
            if (Same(box.Y, outline.Y)) r.Add(Line(new(box.X, box.Y), new(box.Right, box.Y)));
            if (Same(box.Bottom, outline.Bottom)) r.Add(Line(new(box.X, box.Bottom), new(box.Right, box.Bottom)));
        }
        foreach (var p in pins)
        {
            // broche hors du cadre : trait jusqu'au bord
            var edge = new Point2(Math.Clamp(p.At.X, box.X, box.Right), Math.Clamp(p.At.Y, box.Y, box.Bottom));
            if (!edge.Near(p.At)) r.Add(Line(p.At, edge));   // le nom de broche est écrit par le rendu
        }
        return r;
    }

    private static SymbolPrimitive Line(Point2 a, Point2 b) => new() { Kind = PrimitiveKind.Line, Points = ValueList.Of(a, b) };

    private static Point2 Center(Rect2 b) => new(b.X + (b.Width / 2), b.Y + (b.Height / 2));

    private static string Clean(string s)
    {
        var t = new string(s.Where(c => !char.IsControl(c)).ToArray()).Trim();
        return t.Length > 32 ? t[..32] : t;
    }

    private static string Signature(SymbolDefinition d)
    {
        var sb = new StringBuilder();
        string F(double v) => Math.Round(v, 3).ToString(CultureInfo.InvariantCulture);
        sb.Append(d.Role).Append('|').Append(d.FunctionLetter).Append('|').Append(d.Name);
        foreach (var p in d.Primitives)
        {
            sb.Append('|').Append(p.Kind).Append(p.Text);
            foreach (var pt in p.Points) sb.Append(',').Append(F(pt.X)).Append(';').Append(F(pt.Y));
        }
        foreach (var c in d.ConnectionPoints) sb.Append('|').Append(c.Id).Append('#').Append(c.Label).Append('@').Append(F(c.Position.X)).Append(';').Append(F(c.Position.Y));
        return "s" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())))[..16].ToLowerInvariant();
    }
}
