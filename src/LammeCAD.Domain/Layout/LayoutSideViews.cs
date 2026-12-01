using System.Globalization;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;

namespace LammeCAD.Domain.Layout;

/// <summary>
/// Vues de côté (gauche, droite, dessus) et plan de perçage de porte (<see cref="LayoutProjection"/>), projetés comme les vues de face : primitives transitoires,
/// jamais stockées. Les profondeurs viennent de l'encombrement résolu (<see cref="LayoutSizes"/>) : un appareil de profondeur inconnue n'est <b>pas dessiné</b>,
/// il est repéré par « ? » et compté dans la légende. Convention : la plaque de montage est au fond (z = 0), la porte à l'avant (z = profondeur) ; vue de gauche :
/// fond à gauche, avant à droite ; vue de droite : avant à gauche ; vue de dessus : fond en haut, avant en bas. Position de la plaque dans l'armoire : attribut
/// <see cref="PlateOffsetKey"/> (« x;y » en mm depuis le coin haut-gauche de l'armoire) ; sans lui, plaque alignée en haut à gauche (indiqué dans la légende).
/// Cotes (générées, jamais persistées, même tracé que les cotes de la vue de face) : hors-tout de l'armoire en haut et à gauche ; pour chaque appareil dessiné,
/// profondeur occupée (sous la vue de côté, à droite de la vue de dessus) et position depuis le bord haut (vue de côté) ou gauche (vue de dessus), sans doublon.
/// </summary>
public static partial class LayoutProjector
{
    /// <summary>Attribut de l'armoire : décalage de la plaque de montage dans l'armoire (« x;y » mm), pour les vues de côté.</summary>
    public const string PlateOffsetKey = "plate.offset";

    /// <summary>Nombre maximal de cotes de profondeur, et de cotes de position, générées par vue de côté (au-delà : légende explicite).</summary>
    public const int MaxSideDims = 12;

    /// <summary>Longueur (mm papier) des repères d'extrémité du contour d'une porte placée dans les vues de côté et de dessus.</summary>
    private const double DoorTick = 2;

    /// <summary>Largeur et hauteur de la vue en mm réels (avant mise à l'échelle) selon sa projection.</summary>
    public static (double Width, double Height) ViewExtent(LayoutView view, Enclosure enc)
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(enc);
        return view.Projection switch
        {
            LayoutProjection.Left or LayoutProjection.Right => (enc.Depth, enc.Height),
            LayoutProjection.Top => (enc.Width, enc.Depth),
            _ => (enc.FaceWidth(view.Face, view.Sheet), enc.FaceHeight(view.Face, view.Sheet)),
        };
    }

    /// <summary>Décalage de la plaque dans l'armoire ; nul si l'attribut est absent ou illisible.</summary>
    public static Point2? PlateOffset(Enclosure enc)
    {
        ArgumentNullException.ThrowIfNull(enc);
        if (!enc.Attributes.TryGetValue(PlateOffsetKey, out var raw) || raw.Length > 64) return null;
        var p = raw.Split(';');
        return p.Length == 2 && double.TryParse(p[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var x)
            && double.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var y)
            && double.IsFinite(x) && double.IsFinite(y) && x >= 0 && y >= 0 && x <= enc.Width && y <= enc.Height ? new Point2(x, y) : null;
    }

    /// <summary>Légende « Porte n en (x ; y) mm dans l'armoire » d'une porte à position propre (« door.pos.N ») ; nulle sans attribut (dessin antérieur inchangé).</summary>
    public static string? DoorPositionLegend(Enclosure enc, int door)
    {
        ArgumentNullException.ThrowIfNull(enc);
        if (!enc.HasOwnDoorPosition(door)) return null;
        var p = enc.DoorPosition(door);
        return $"Porte {door.ToString(CultureInfo.InvariantCulture)} en ({LayoutText.Num(p.X, 1)} ; {LayoutText.Num(p.Y, 1)}) mm depuis le coin haut-gauche de l'armoire";
    }

    /// <summary>Titre de la vue (hors vue de face).</summary>
    public static string ProjectionLabel(LayoutProjection p, int sheet = 1) => p switch
    {
        LayoutProjection.Left => "Vue de gauche",
        LayoutProjection.Right => "Vue de droite",
        LayoutProjection.Top => "Vue de dessus",
        LayoutProjection.Drilling => "Perçage de la porte " + sheet.ToString(CultureInfo.InvariantCulture),
        _ => "",
    };

    private static LayoutScene ProjectSpecial(LayoutView view, LayoutContext ctx, Enclosure enc)
    {
        var prims = new List<FolioEntity>();
        var hits = new List<LayoutHit>();
        var b = new Builder(view, prims);
        double n = view.ScaleDenominator;
        var (w, h) = ViewExtent(view, enc);
        var origin = ToPaper(view, new Point2(0, 0));
        var corner = ToPaper(view, new Point2(w, h));
        b.Rect(view.Id, "face", origin, corner, FaceStroke, Ink);
        b.Text(view.Id, "title", new Point2(origin.X, origin.Y - 1), ProjectionLabel(view.Projection, view.Sheet), MaxTextHeight, Ink, TextAnchor.BottomLeft);
        hits.Add(new LayoutHit(view.Id, Rect2.FromPoints(origin, corner)));
        b.Dimension(view.Id, "width", new Point2(0, 0), new Point2(w, 0), -8 * n, Ink);
        b.Dimension(view.Id, "height", new Point2(0, 0), new Point2(0, h), 8 * n, Ink);
        if (view.Projection == LayoutProjection.Drilling) DrillingPlan(view, ctx, enc, b, origin, h, n);
        else SideContent(view, ctx, enc, b, origin, n);
        return new LayoutScene(prims.ToValueList(), hits.ToValueList());
    }

    private static void SideContent(LayoutView view, LayoutContext ctx, Enclosure enc, Builder b, Point2 origin, double n)
    {
        var proj = view.Projection;
        double depth = enc.Depth;
        var offset = PlateOffset(enc);
        var off = offset ?? new Point2(0, 0);
        // z = distance au fond de l'armoire ; axe de profondeur selon la vue
        double Axis(double z) => proj switch { LayoutProjection.Left => z, LayoutProjection.Right => depth - z, _ => depth - z };
        Rect2 Box(double z0, double z1, double a0, double a1)        // a = coordonnée de face portée par l'autre axe (hauteur, ou largeur en vue de dessus)
        {
            double d0 = Axis(z0), d1 = Axis(z1);
            double lo = Math.Min(d0, d1), hi = Math.Max(d0, d1);
            return proj == LayoutProjection.Top ? new Rect2(a0, lo, a1 - a0, hi - lo) : new Rect2(lo, a0, hi - lo, a1 - a0);
        }
        Point2 PaperOf(double x, double y) => ToPaper(view, new Point2(x, y));

        // profondeur utile : trait interrompu à z = profondeur utile
        if (enc.UsableDepth > 0)
        {
            double d = Axis(enc.UsableDepth);
            var (p0, p1) = proj == LayoutProjection.Top
                ? (PaperOf(0, d), PaperOf(enc.Width, d))
                : (PaperOf(d, 0), PaperOf(d, enc.Height));
            b.Rect(view.Id, "usable", p0, p1, ThinStroke, Ink, DashStyle.Dash);
            b.Text(view.Id, "usable/text", new Point2(p1.X, p1.Y + (proj == LayoutProjection.Top ? 0.5 : 0)), "P utile", MinTextHeight, Ink, proj == LayoutProjection.Top ? TextAnchor.TopLeft : TextAnchor.BottomLeft);
        }

        // contour des portes placées (position ou dimensions propres) : trait à la face avant, de l'emprise de la porte ; une porte sans attribut (face pleine) n'ajoute rien
        for (int dn = 1; dn <= enc.Doors; dn++)
        {
            if (!enc.IsDoorPlaced(dn)) continue;
            var dp = enc.DoorPosition(dn);
            var (dw, dh) = enc.DoorSize(dn);
            double front = Axis(depth);
            var (c0, c1) = proj == LayoutProjection.Top
                ? (PaperOf(dp.X, front), PaperOf(dp.X + dw, front))
                : (PaperOf(front, dp.Y), PaperOf(front, dp.Y + dh));
            b.Line(view.Id, $"door/{dn.ToString(CultureInfo.InvariantCulture)}", c0, c1, FaceStroke, Ink);
            // repères d'extrémité de la porte (vers l'intérieur de l'armoire) : l'emprise reste lisible même quand le trait recouvre le contour de la vue
            double tick = DoorTick * (proj == LayoutProjection.Left ? -1 : 1);
            foreach (var (c, part) in new[] { (c0, "a"), (c1, "b") })
                b.Line(view.Id, $"door/{dn.ToString(CultureInfo.InvariantCulture)}/end{part}", c, proj == LayoutProjection.Top ? new Point2(c.X, c.Y + tick) : new Point2(c.X + tick, c.Y), ItemStroke, Ink);
            if (enc.Doors > 1) b.Text(view.Id, $"door/{dn.ToString(CultureInfo.InvariantCulture)}/text", c1, "P" + dn.ToString(CultureInfo.InvariantCulture), MinTextHeight, Ink, proj == LayoutProjection.Top ? TextAnchor.TopLeft : TextAnchor.BottomLeft);
        }

        int unknown = 0, drawn = 0;
        var depths = new SortedDictionary<(double Lo, double Hi), (double Lo, double Hi)>();   // cotes de profondeur (axe de profondeur de la vue), sans doublon
        var starts = new SortedSet<double>();                                                  // cotes de position (depuis le bord de l'armoire), sans doublon
        var items = ctx.Items.Where(i => i.EnclosureId == enc.Id && i.Kind != LayoutItemKind.Zone && i.Error() == null).ToList();
        foreach (var kind in new[] { LayoutItemKind.Duct, LayoutItemKind.Rail, LayoutItemKind.Device, LayoutItemKind.TerminalStrip, LayoutItemKind.Plc, LayoutItemKind.Accessory })
            foreach (var it in items.Where(i => i.Kind == kind))
            {
                bool door = it.Face == LayoutFace.Front;
                var size = LayoutSizes.Resolve(it, ctx);
                string label = it.IsOwn ? it.Label.Trim() : ctx.Target(it).Tag.Trim();
                // porte : position propre dans l'armoire (« door.pos.N », (0 ; 0) par défaut) ; plaque : décalage « plate.offset »
                var at0 = door ? enc.DoorPosition(it.Sheet) : off;
                double ox = at0.X, oy = at0.Y;
                if (!size.IsKnown || !(size.Depth > 0))
                {
                    // profondeur inconnue : jamais de valeur inventée, repère « ? » sur la face de pose
                    unknown++;
                    double zEdge = door ? depth : 0;
                    var at = proj == LayoutProjection.Top ? PaperOf(ox + it.Position.X, Axis(zEdge)) : PaperOf(Axis(zEdge), oy + it.Position.Y);
                    b.Text(it.Id, "mark", at, "?", MaxTextHeight, IssueColor, TextAnchor.Center);
                    if (label.Length > 0) b.Text(it.Id, "tag", new Point2(at.X, at.Y + 2.2), label, MinTextHeight, IssueColor, TextAnchor.TopCenter);
                    continue;
                }
                var f = LayoutSizes.Footprint(it, size);
                double z0 = door ? Math.Max(0, depth - size.Depth) : 0, z1 = door ? depth : Math.Min(depth, size.Depth);
                var box = proj == LayoutProjection.Top ? Box(z0, z1, ox + f.X, ox + f.Right) : Box(z0, z1, oy + f.Y, oy + f.Bottom);
                var q0 = PaperOf(box.X, box.Y);
                var q1 = PaperOf(box.Right, box.Bottom);
                b.Rect(it.Id, "box", q0, q1, ItemStroke, Ink);
                var paper = Rect2.FromPoints(q0, q1);
                if (kind == LayoutItemKind.Rail) b.Hatch(it.Id, paper, Ink);
                if (label.Length > 0 && FitText(label, paper) is { } th) b.Text(it.Id, "tag", paper.Center, label, th, Ink, TextAnchor.Center);
                drawn++;
                if (it.IsOwn) continue;
                // appareils (hors rails, goulottes, accessoires) : cote de profondeur et cote de position depuis le bord haut (côté) ou gauche (dessus)
                var (lo, hi, start) = proj == LayoutProjection.Top ? (box.Y, box.Bottom, box.X) : (box.X, box.Right, box.Y);
                depths.TryAdd((Math.Round(lo, 1), Math.Round(hi, 1)), (lo, hi));
                if (start > LayoutLimits.MinLength) starts.Add(Math.Round(start, 1));
            }

        // cotes des appareils : profondeurs sous la vue (côté) ou à droite (dessus), positions à droite (côté) ou sous la vue (dessus), au plus MaxSideDims chacune
        bool top = proj == LayoutProjection.Top;
        double right = top ? enc.Width : enc.Depth, bottom = top ? enc.Depth : enc.Height;
        int k = 0;
        foreach (var (lo, hi) in depths.Values.Take(MaxSideDims))
        {
            double gap = (6 + (5 * k)) * n;
            if (top) b.Dimension(view.Id, $"dim/depth/{k}", new Point2(right, lo), new Point2(right, hi), -gap, Ink);
            else b.Dimension(view.Id, $"dim/depth/{k}", new Point2(lo, bottom), new Point2(hi, bottom), gap, Ink);
            k++;
        }
        int belowDims = top ? 0 : k;
        k = 0;
        foreach (var s in starts.Take(MaxSideDims))
        {
            double gap = (6 + (5 * k)) * n;
            if (top) b.Dimension(view.Id, $"dim/pos/{k}", new Point2(0, bottom), new Point2(s, bottom), gap, Ink);
            else b.Dimension(view.Id, $"dim/pos/{k}", new Point2(right, 0), new Point2(right, s), -gap, Ink);
            k++;
        }
        if (top) belowDims = k;

        var below = ToPaper(view, new Point2(0, bottom));
        double y = below.Y + 4 + (belowDims > 0 ? (5 * belowDims) + 3 : 0);
        if (depths.Count > MaxSideDims || starts.Count > MaxSideDims)
        {
            b.Text(view.Id, "legend/dims", new Point2(origin.X, y), $"Cotes limitées aux {MaxSideDims} premières profondeurs et positions ({depths.Count} profondeur(s), {starts.Count} position(s) distinctes)", MinTextHeight, Ink, TextAnchor.TopLeft);
            y += 2.6;
        }
        if (offset == null) b.Text(view.Id, "legend/offset", new Point2(origin.X, y), "Plaque alignée en haut à gauche : position réelle dans l'armoire non connue (attribut plate.offset)", MinTextHeight, Ink, TextAnchor.TopLeft);
        if (unknown > 0)
            b.Text(view.Id, "legend/unknown", new Point2(origin.X, y + 2.6), $"{unknown} élément(s) de profondeur inconnue non dessiné(s) : repérés par « ? »", MinTextHeight, IssueColor, TextAnchor.TopLeft);
        if (drawn == 0 && unknown == 0)
            b.Text(view.Id, "legend/none", new Point2(origin.X, y + 5.2), "Aucun élément posé", MinTextHeight, Ink, TextAnchor.TopLeft);
    }

    private static void DrillingPlan(LayoutView view, LayoutContext ctx, Enclosure enc, Builder b, Point2 origin, double height, double n)
    {
        var report = DoorDrilling.Compute(ctx, enc.Id);
        int unknown = 0, outside = 0;
        foreach (var r in report.Rows.Where(r => r.Door == view.Sheet))
        {
            var c = ToPaper(view, r.Center);
            if (r.Status != DrillingStatus.Known)
            {
                unknown++;
                var p1 = ToPaper(view, new Point2(r.Center.X + (MarkerSize / 2), r.Center.Y + (MarkerSize / 2)));
                var p0 = ToPaper(view, new Point2(r.Center.X - (MarkerSize / 2), r.Center.Y - (MarkerSize / 2)));
                b.Rect(r.Item, "box", p0, p1, ItemStroke, IssueColor, DashStyle.Dash);
                b.Text(r.Item, "mark", c, "?", Math.Min(MaxTextHeight, Math.Max(Math.Abs(p1.Y - p0.Y) * 0.8, 0.5)), IssueColor, TextAnchor.Center);
                if (r.Tag.Length > 0) b.Text(r.Item, "tag", new Point2(c.X, Math.Max(p0.Y, p1.Y) + 0.5), r.Tag, MinTextHeight, IssueColor, TextAnchor.TopCenter);
                continue;
            }
            // découpe dans les axes de la porte : largeur et hauteur échangées après un quart de tour (rotation de l'appareil)
            double hw = r.PlacedWidth / 2 / n, hh = r.PlacedHeight / 2 / n;
            uint color = r.OutsideDoor ? IssueColor : Ink;
            if (r.OutsideDoor) outside++;
            if (r.Shape == CutoutShape.Round) b.Circle(r.Item, "cut", c, hw, color);
            else b.Rect(r.Item, "cut", new Point2(c.X - hw, c.Y - hh), new Point2(c.X + hw, c.Y + hh), ItemStroke, color);
            double cross = Math.Max(hw, hh) + (2 / n);
            b.Line(r.Item, "cross/h", new Point2(c.X - cross, c.Y), new Point2(c.X + cross, c.Y), ThinStroke, color);
            b.Line(r.Item, "cross/v", new Point2(c.X, c.Y - cross), new Point2(c.X, c.Y + cross), ThinStroke, color);
            string turned = r.Shape == CutoutShape.Rectangular && r.Rotation != Rotation90.R0 ? " (" + r.RotationDegrees.ToString(CultureInfo.InvariantCulture) + "°)" : "";
            b.Text(r.Item, "tag", new Point2(c.X, c.Y + Math.Max(hh, hw) + 0.6), (r.Tag + " " + r.PlacedText + turned).Trim(), MinTextHeight, color, TextAnchor.TopCenter);
        }
        var below = ToPaper(view, new Point2(0, height));
        double y = below.Y + 4;
        if (DoorPositionLegend(enc, view.Sheet) is { } at)
        {
            b.Text(view.Id, "legend/doorpos", new Point2(origin.X, y), at, MinTextHeight, Ink, TextAnchor.TopLeft);
            y += 2.6;
        }
        if (unknown > 0)
        {
            b.Text(view.Id, "legend/unknown", new Point2(origin.X, y), $"{unknown} appareil(s) sans découpe connue (caractéristique « Perçage » ou « Découpe » absente) : repérés par « ? »", MinTextHeight, IssueColor, TextAnchor.TopLeft);
            y += 2.6;
        }
        if (outside > 0)
            b.Text(view.Id, "legend/outside", new Point2(origin.X, y), $"{outside} découpe(s) dépassant de la porte : à vérifier", MinTextHeight, IssueColor, TextAnchor.TopLeft);
    }
}
