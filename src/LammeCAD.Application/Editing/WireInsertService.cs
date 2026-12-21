using LammeCAD.Application.Documents;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Layers;
using LammeCAD.Domain.Reports;
using LammeCAD.Domain.Symbols;

namespace LammeCAD.Application.Editing;

/// <summary>Position et rotation proposées pour un symbole posé sur un fil (broches de traversée alignées sur le fil).</summary>
public readonly record struct InsertFit(Point2 Position, Rotation90 Rotation, EntityId Wire);

/// <summary>
/// Pose d'un symbole sur un fil (P23) : le symbole prend l'orientation du fil, puis le fil est coupé sous le symbole et ses deux moitiés sont
/// raccordées aux broches de traversée (contact, bobine, borne, fusible…). Un symbole à plusieurs pôles coupe un fil par pôle traversé. La coupe
/// s'écrit dans la transaction de pose : une seule étape d'annulation. Le potentiel est calculé par le moteur (extrémité de fil sur broche).
/// </summary>
public sealed class WireInsertService
{
    private readonly ProjectDocument _doc;
    private readonly ISymbolCatalog _catalog;

    public WireInsertService(ProjectDocument doc, ISymbolCatalog catalog) { _doc = doc; _catalog = catalog; }

    /// <summary>
    /// Couples de broches de traversée (coordonnées locales) : broches alignées sur un même axe, extrêmes de chaque ligne. L'axe vertical est
    /// préféré à égalité ; un symbole sans couple (moins de deux broches alignées) ne se pose pas sur un fil.
    /// </summary>
    public static IReadOnlyList<(Point2 A, Point2 B)> ThroughPairs(SymbolDefinition def)
    {
        ArgumentNullException.ThrowIfNull(def);
        var pins = def.ConnectionPoints.Select(p => p.Position).ToList();
        List<(Point2, Point2)> Group(Func<Point2, double> across, Func<Point2, double> along) =>
            pins.GroupBy(p => Math.Round(across(p) / Point2.Tolerance))
                .Where(g => g.Count() >= 2)
                .Select(g => (Lo: g.MinBy(along), Hi: g.MaxBy(along)))
                .Where(x => Math.Abs(along(x.Hi) - along(x.Lo)) > 1e-6)
                .OrderBy(x => across(x.Lo)).ThenBy(x => along(x.Lo))
                .Select(x => (x.Lo, x.Hi)).ToList();
        var vertical = Group(p => p.X, p => p.Y);
        var horizontal = Group(p => p.Y, p => p.X);
        return horizontal.Count > vertical.Count ? horizontal : vertical;
    }

    /// <summary>Fils que la pose peut couper : calque visible et déverrouillé, contenu non généré (un fil caché ou verrouillé reste intact).</summary>
    private IEnumerable<Wire> Editable(EntityId folio)
    {
        var layers = LayerTable.Build(_doc.Entities);
        return _doc.EntitiesOf(folio).OfType<Wire>().Where(w => (!layers.HasEffect || layers.IsPickable(w)) && !GeneratedContent.IsGenerated(w));
    }

    private static bool IsVertical(Point2 a, Point2 b) => Math.Abs(a.X - b.X) < Point2.Tolerance;

    private static bool IsHorizontal(Point2 a, Point2 b) => Math.Abs(a.Y - b.Y) < Point2.Tolerance;

    private static bool OnSegment(Point2 p, Point2 s, Point2 e) =>
        p.X >= Math.Min(s.X, e.X) - Point2.Tolerance && p.X <= Math.Max(s.X, e.X) + Point2.Tolerance
        && p.Y >= Math.Min(s.Y, e.Y) - Point2.Tolerance && p.Y <= Math.Max(s.Y, e.Y) + Point2.Tolerance
        && (IsVertical(s, e) && Math.Abs(p.X - s.X) < Point2.Tolerance || IsHorizontal(s, e) && Math.Abs(p.Y - s.Y) < Point2.Tolerance);

    /// <summary>
    /// Pose proposée d'un symbole dont le curseur survole un fil (à moins de <paramref name="tolerance"/> mm) : rotation conservée si elle convient,
    /// sinon la première des quatre qui aligne le couple de broches sur le fil ; broche de référence (pôle central) sur la grille le long du fil, origine du symbole sous le curseur. Nul si
    /// le symbole n'a pas de couple de traversée, si aucun fil n'est survolé ou si le couple déborde du segment.
    /// </summary>
    public InsertFit? Fit(string symbolKey, EntityId folio, Point2 raw, bool mirror, Rotation90 preferred, double tolerance, double grid)
    {
        if (_catalog.Find(symbolKey) is not { } def || ThroughPairs(def) is not { Count: > 0 } pairs) return null;
        var (la, lb) = pairs[pairs.Count / 2];   // pôle central : le symbole reste centré sur le curseur
        Wire? bestWire = null;
        Point2 s0 = default, s1 = default;
        double best = tolerance;
        foreach (var w in Editable(folio))
            for (int i = 1; i < w.Points.Count; i++)
            {
                double d = EntityGeometry.SegDistance(raw, w.Points[i - 1], w.Points[i]);
                if (d <= best) { best = d; bestWire = w; s0 = w.Points[i - 1]; s1 = w.Points[i]; }
            }
        if (bestWire == null) return null;
        bool vertical = IsVertical(s0, s1);
        if (!vertical && !IsHorizontal(s0, s1)) return null;
        var order = new[] { preferred }.Concat(new[] { Rotation90.R0, Rotation90.R90, Rotation90.R180, Rotation90.R270 }.Where(r => r != preferred));
        foreach (var rot in order)
        {
            var t = new Transform2(Point2.Origin, rot, mirror);
            var a = t.Apply(la);
            var b = t.Apply(lb);
            if (vertical ? !IsVertical(a, b) : !IsHorizontal(a, b)) continue;
            // origine du symbole sous le curseur (comme hors fil), broche de référence sur la grille le long du fil
            double offAlong = vertical ? a.Y : a.X, pinAlong = (vertical ? raw.Y : raw.X) + offAlong;
            if (grid > 0) pinAlong = Math.Round(pinAlong / grid) * grid;
            double along = pinAlong - offAlong;
            var pos = vertical ? new Point2(s0.X - a.X, along) : new Point2(along, s0.Y - a.Y);
            var pa = new Point2(pos.X + a.X, pos.Y + a.Y);
            var pb = new Point2(pos.X + b.X, pos.Y + b.Y);
            if (!OnSegment(pa, s0, s1) || !OnSegment(pb, s0, s1)) return null;
            return new InsertFit(pos, rot, bestWire.Id);
        }
        return null;
    }

    /// <summary>
    /// Coupe, dans la transaction <paramref name="tx"/>, chaque fil dont un segment contient un couple de broches de traversée du symbole déjà
    /// ajouté : la partie située entre les broches disparaît, les deux moitiés se terminent exactement sur les broches (une moitié nulle est
    /// supprimée). La seconde moitié perd un numéro de fil saisi (il décrit l'ancien potentiel, désormais coupé en deux). Renvoie le nombre de fils coupés.
    /// </summary>
    public int Split(Transaction tx, SymbolInstance symbol)
    {
        ArgumentNullException.ThrowIfNull(tx);
        ArgumentNullException.ThrowIfNull(symbol);
        if (_catalog.Find(symbol.SymbolKey) is not { } def) return 0;
        int cut = 0;
        foreach (var (la, lb) in ThroughPairs(def))
        {
            var pa = symbol.Transform.Apply(la);
            var pb = symbol.Transform.Apply(lb);
            foreach (var w in Editable(symbol.FolioId).ToList())
            {
                int seg = -1;
                for (int i = 1; i < w.Points.Count && seg < 0; i++)
                    if (OnSegment(pa, w.Points[i - 1], w.Points[i]) && OnSegment(pb, w.Points[i - 1], w.Points[i])) seg = i;
                if (seg < 0) continue;
                var start = w.Points[seg - 1];
                bool aFirst = start.DistanceTo(pa) <= start.DistanceTo(pb);
                var first = aFirst ? pa : pb;
                var second = aFirst ? pb : pa;
                var head = Clean(w.Points.Take(seg).Append(first));
                var tail = Clean(new[] { second }.Concat(w.Points.Skip(seg)));
                if (head != null) tx.Update(w with { Points = new ValueList<Point2>(head) });
                else tx.Remove(w.Id);
                if (tail != null)
                    tx.Add(w with { Id = EntityId.New(), Points = new ValueList<Point2>(tail), Number = null, NumberLocked = false });
                cut++;
                break;
            }
        }
        return cut;
    }

    /// <summary>Points sans doublon consécutif ni sommet colinéaire ; nul si le fil est de longueur nulle.</summary>
    private static List<Point2>? Clean(IEnumerable<Point2> pts)
    {
        var r = new List<Point2>();
        foreach (var p in pts)
        {
            if (r.Count > 0 && r[^1].Near(p)) continue;
            while (r.Count >= 2 && ((IsVertical(r[^2], r[^1]) && IsVertical(r[^1], p)) || (IsHorizontal(r[^2], r[^1]) && IsHorizontal(r[^1], p)))) r.RemoveAt(r.Count - 1);
            r.Add(p);
        }
        return r.Count >= 2 ? r : null;
    }
}
