using LammeCAD.Application.Documents;
using LammeCAD.Application.Localization;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Wiring;

namespace LammeCAD.Application.Editing;

/// <summary>Jeu de conducteurs parallèles : libellés (L1, L2…) et classe de fil de chacun (<see cref="WireClasses"/>).</summary>
public sealed record MultiWirePreset(string Id, IReadOnlyList<string> Labels, IReadOnlyList<string> Classes)
{
    public string Name => Text.Get("p23.mw." + Id);
    public int Count => Labels.Count;
    public string Summary => string.Join(" ", Labels);
}

/// <summary>
/// Tracé multi-fils (P23) : un tracé orthogonal de référence donne N conducteurs parallèles décalés d'un pas réglable (à gauche du sens de tracé),
/// chacun de la classe de fil de son rôle. Les coudes restent parallèles (décalage de chaque segment, sommets recalculés). Une seule transaction.
/// </summary>
public static class MultiWireService
{
    public const double DefaultPitch = 5, MinPitch = 1, MaxPitch = 100;

    /// <summary>Jeux proposés ; classes : puissance pour les phases, neutre, PE, commande DC + et 0 V (conventions de dessin, À VALIDER par le BE).</summary>
    public static IReadOnlyList<MultiWirePreset> Presets { get; } = new[]
    {
        new MultiWirePreset("l123", new[] { "L1", "L2", "L3" }, new[] { "power", "power", "power" }),
        new MultiWirePreset("l123n", new[] { "L1", "L2", "L3", "N" }, new[] { "power", "power", "power", "neutral" }),
        new MultiWirePreset("l123npe", new[] { "L1", "L2", "L3", "N", "PE" }, new[] { "power", "power", "power", "neutral", "pe" }),
        new MultiWirePreset("dc", new[] { "L+", "M" }, new[] { "control-dc", "zero-volt" }),
    };

    public static MultiWirePreset? Find(string? id) => Presets.FirstOrDefault(p => p.Id == id);

    /// <summary>Tracé décalé de <paramref name="distance"/> à gauche du sens de parcours (segments orthogonaux ; sommets = somme des deux normales).</summary>
    public static List<Point2> Offset(IReadOnlyList<Point2> path, double distance)
    {
        var n = new List<Vector2>();   // normale gauche unitaire de chaque segment
        for (int i = 1; i < path.Count; i++)
        {
            double dx = path[i].X - path[i - 1].X, dy = path[i].Y - path[i - 1].Y, len = Math.Sqrt(dx * dx + dy * dy);
            n.Add(len < 1e-9 ? new Vector2(0, 0) : new Vector2(-dy / len, dx / len));
        }
        var r = new List<Point2>(path.Count);
        for (int i = 0; i < path.Count; i++)
        {
            var a = i > 0 ? n[i - 1] : new Vector2(0, 0);
            var b = i < n.Count ? n[i] : new Vector2(0, 0);
            Vector2 s = i == 0 ? b : i == path.Count - 1 ? a : new Vector2(a.X + b.X, a.Y + b.Y);
            r.Add(new Point2(path[i].X + s.X * distance, path[i].Y + s.Y * distance));
        }
        return r;
    }

    /// <summary>Conducteurs du jeu pour ce tracé (le premier suit le tracé, les suivants s'en écartent d'un pas de plus à chaque fois).</summary>
    public static IReadOnlyList<List<Point2>> Conductors(IReadOnlyList<Point2> path, MultiWirePreset preset, double pitch) =>
        Enumerable.Range(0, preset.Count).Select(i => Offset(path, i * pitch)).ToList();

    /// <summary>
    /// Crée les conducteurs en une transaction « Fils multiples (L1 L2 L3) » ; renvoie leurs identifiants, ou une liste vide avec le motif du refus.
    /// </summary>
    public static (IReadOnlyList<EntityId> Created, string? Refusal) Create(ProjectDocument doc, EntityId folio, IReadOnlyList<Point2> path, MultiWirePreset preset,
        double pitch, string layer, int firstZ)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(preset);
        if (!(double.IsFinite(pitch) && pitch >= MinPitch && pitch <= MaxPitch)) return (Array.Empty<EntityId>(), Text.Format("p23.mw.pitch", MinPitch, MaxPitch));
        if (path.Count < 2 || !Wire.IsOrthogonal(path)) return (Array.Empty<EntityId>(), Text.Get("p23.mw.path"));
        if (doc.InTransaction) return (Array.Empty<EntityId>(), Text.Get("p23.macro.busy"));
        var classes = WireClasses.Of(doc.Info);
        var created = new List<EntityId>();
        try
        {
            using var tx = doc.Begin(Text.Format("p23.tx.multiwire", preset.Summary));
            var all = Conductors(path, preset, pitch);
            for (int i = 0; i < all.Count; i++)
            {
                var cls = preset.Classes[i];
                var w = new Wire
                {
                    Id = EntityId.New(), FolioId = folio, ZOrder = firstZ + i, Layer = layer, Points = new ValueList<Point2>(all[i]),
                    Class = cls, Color = WireClasses.Find(classes, cls)?.ConductorColor ?? "",
                };
                tx.Add(w);
                created.Add(w.Id);
            }
            tx.Commit();
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException) { return (Array.Empty<EntityId>(), ex.Message); }
        return (created, null);
    }
}
