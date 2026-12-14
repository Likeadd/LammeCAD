using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;

namespace LammeCAD.Domain.Layout;

/// <summary>Cote proposée (mm de face) : mêmes conventions que <see cref="LayoutDimension"/>.</summary>
public sealed record AutoDimension(Point2 Start, Point2 End, double Offset);

/// <summary>
/// Cotation automatique du matériel d'une face : pour chaque rangée d'appareils (appareils d'un même rail, ou d'une même ligne sur une porte),
/// une chaîne de cotes depuis le bord gauche de la face jusqu'au bord droit, par le bord gauche de chaque appareil et le bord droit du dernier
/// (pas des appareils), au-dessus de la rangée ; et une chaîne verticale des axes des rails (ou des rangées) depuis le haut, à l'extérieur du bord droit.
/// Rails verticaux : même chose transposée. Deux arrêts plus proches que <see cref="MinPaperStep"/> mm sur le papier sont fusionnés (bornes jointives
/// cotées ensemble), pour que les valeurs restent lisibles. Les décalages sont exprimés en mm de face pour une vue à l'échelle 1:<c>scale</c>. Fonction pure.
/// </summary>
public static class LayoutAutoDimensions
{
    /// <summary>Cotes proposées au plus par face (au-delà, les rangées suivantes ne sont pas cotées).</summary>
    public const int MaxDimensions = 200;

    /// <summary>Plus petit intervalle coté, en mm sur le papier.</summary>
    public const double MinPaperStep = 4;

    public static IReadOnlyList<AutoDimension> Plan(LayoutContext ctx, Enclosure enc, LayoutFace face, int sheet, int scale)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(enc);
        double n = Math.Max(1, scale), fw = enc.FaceWidth(face, sheet), fh = enc.FaceHeight(face, sheet);
        var items = ctx.Items.Where(i => i.EnclosureId == enc.Id && i.Face == face && i.Sheet == sheet && i.Error() == null && i.Kind != LayoutItemKind.Zone)
            .Select(i => (Item: i, Size: LayoutSizes.Resolve(i, ctx))).Where(x => x.Size.IsKnown)
            .Select(x => (x.Item, Rect: LayoutSizes.Footprint(x.Item, x.Size))).ToList();
        var devices = items.Where(x => x.Item.Kind is not (LayoutItemKind.Rail or LayoutItemKind.Duct)).ToList();
        var rails = items.Where(x => x.Item.Kind == LayoutItemKind.Rail).ToList();
        var result = new List<AutoDimension>();

        // rangées : appareils posés sur un même rail ; sans rail (porte, appareil libre), appareils dont l'axe est à la même hauteur
        var rows = new List<(bool Vertical, double Axis, List<Rect2> Members)>();
        foreach (var r in rails.OrderBy(r => r.Rect.Y).ThenBy(r => r.Rect.X).ThenBy(r => r.Item.Id.Value))
        {
            bool vertical = r.Item.Rotation is Rotation90.R90 or Rotation90.R270;
            var on = devices.Where(d => d.Item.MountedOn == r.Item.Id).Select(d => d.Rect).ToList();
            rows.Add((vertical, vertical ? r.Rect.Center.X : r.Rect.Center.Y, on));
        }
        foreach (var g in devices.Where(d => d.Item.MountedOn == null || !rails.Any(r => r.Item.Id == d.Item.MountedOn))
                     .GroupBy(d => Math.Round(d.Rect.Center.Y)).OrderBy(g => g.Key))
            rows.Add((false, g.Key, g.Select(d => d.Rect).ToList()));

        foreach (var (vertical, _, members) in rows.Where(r => r.Members.Count > 0))
        {
            if (vertical)
            {
                double x = members.Min(m => m.X);
                var stops = Stops(members.Select(m => m.Y).Append(members.Max(m => m.Bottom)), fh, n);
                for (int i = 0; i + 1 < stops.Count; i++) result.Add(new AutoDimension(new Point2(x, stops[i]), new Point2(x, stops[i + 1]), 3 * n));   // à gauche
            }
            else
            {
                double y = members.Min(m => m.Y);
                var stops = Stops(members.Select(m => m.X).Append(members.Max(m => m.Right)), fw, n);
                for (int i = 0; i + 1 < stops.Count; i++) result.Add(new AutoDimension(new Point2(stops[i], y), new Point2(stops[i + 1], y), -3 * n));   // au-dessus
            }
        }

        // axes des rangées horizontales depuis le haut (intérieur du bord droit), axes des rangées verticales depuis la gauche (intérieur du bord haut)
        var axesY = Stops(rows.Where(r => !r.Vertical).Select(r => r.Axis), fh, n);
        if (axesY.Count > 2)
            for (int i = 0; i + 1 < axesY.Count; i++) result.Add(new AutoDimension(new Point2(fw, axesY[i]), new Point2(fw, axesY[i + 1]), -6 * n));   // à droite, hors de la face
        var axesX = Stops(rows.Where(r => r.Vertical).Select(r => r.Axis), fw, n);
        if (axesX.Count > 2)
            for (int i = 0; i + 1 < axesX.Count; i++) result.Add(new AutoDimension(new Point2(axesX[i], fh), new Point2(axesX[i + 1], fh), 6 * n));   // sous la face

        return result.Where(d => d.Start.DistanceTo(d.End) > LayoutLimits.MinLength).Take(MaxDimensions).ToList();
    }

    /// <summary>0, les valeurs triées, puis <paramref name="end"/> ; un arrêt à moins de <see cref="MinPaperStep"/> mm papier du précédent est omis (la fin est toujours gardée).</summary>
    private static List<double> Stops(IEnumerable<double> values, double end, double scale)
    {
        double min = MinPaperStep * scale;
        var list = new List<double> { 0 };
        foreach (var v in values.Where(v => v > 0 && v < end).Order())
            if (v - list[^1] >= min) list.Add(Math.Round(v, 3));
        if (end - list[^1] < min && list.Count > 1) list.RemoveAt(list.Count - 1);
        list.Add(end);
        return list;
    }
}
