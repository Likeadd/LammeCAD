using VoltCAD.Domain.Entities;
using VoltCAD.Domain.Geometry;
using VoltCAD.Domain.Terminals;

namespace VoltCAD.Domain.Layout;

/// <summary>Zone sélectionnable d'une vue : <see cref="Source"/> = <see cref="LayoutItem"/>, <see cref="LayoutDimension"/> ou <see cref="LayoutView"/>.</summary>
public sealed record LayoutHit(EntityId Source, Rect2 PaperBounds);

/// <summary>Primitives transitoires (jamais ajoutées au document) et zones de sélection d'une vue.</summary>
public sealed record LayoutScene(ValueList<FolioEntity> Primitives, ValueList<LayoutHit> Hits);

/// <summary>
/// Projection d'une face d'armoire sur un folio (ADR-0010 § 6). Fonction pure : le repère, l'encombrement et l'article sont lus à
/// chaque projection sur les cibles, rien n'est recopié. Primitives : <see cref="GraphicShape"/> et <see cref="TextItem"/> à Id dérivés
/// de (vue, source, partie), calque <see cref="Layer"/>. Les éléments en anomalie portent <see cref="IssueColor"/> (le rendu y substitue la couleur « Pin » du thème).
/// </summary>
public static class LayoutProjector
{
    public const string Layer = "layout.view";

    /// <summary>Couleur-témoin des éléments en anomalie (ARGB) ; le rendu la remplace par la couleur « Pin » de son thème.</summary>
    public const uint IssueColor = 0xFFE61E1E;

    private const uint Ink = 0xFF000000;
    private const double MarkerSize = 20, FaceStroke = 0.5, ThinStroke = 0.18, ItemStroke = 0.35, MaxTextHeight = 3.5, MinTextHeight = 1.8;

    public static Point2 ToPaper(LayoutView v, Point2 face) => new(v.Origin.X + (face.X / v.ScaleDenominator), v.Origin.Y + (face.Y / v.ScaleDenominator));

    public static Point2 ToFace(LayoutView v, Point2 paper) => new((paper.X - v.Origin.X) * v.ScaleDenominator, (paper.Y - v.Origin.Y) * v.ScaleDenominator);

    public static LayoutScene Project(LayoutView view, LayoutContext ctx, LayoutReport? report = null)
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(ctx);
        var prims = new List<FolioEntity>();
        var hits = new List<LayoutHit>();
        if (view.Error() != null || ctx.Entities.GetValueOrDefault(view.EnclosureId) is not Enclosure enc || enc.Error() != null)
            return new LayoutScene(prims.ToValueList(), hits.ToValueList());

        var b = new Builder(view, prims);
        double fw = view.Face == LayoutFace.Front ? enc.Width : enc.PlateWidth, fh = view.Face == LayoutFace.Front ? enc.Height : enc.PlateHeight;
        double n = view.ScaleDenominator;

        // contour de la face + cotes hors-tout (générées, jamais persistées)
        var origin = ToPaper(view, new Point2(0, 0));
        var corner = ToPaper(view, new Point2(fw, fh));
        b.Rect(view.Id, "face", origin, corner, FaceStroke, Ink);
        hits.Add(new LayoutHit(view.Id, Rect2.FromPoints(origin, corner)));
        b.Dimension(view.Id, "width", new Point2(0, 0), new Point2(fw, 0), -8 * n, Ink);
        b.Dimension(view.Id, "height", new Point2(0, 0), new Point2(0, fh), 8 * n, Ink);

        var faulty = new HashSet<EntityId>();
        if (report != null)
            foreach (var i in report.Issues)
            {
                faulty.Add(i.Subject);
                if (i.Other is { } o && i.Kind is LayoutIssueKind.Overlap or LayoutIssueKind.GapViolation) faulty.Add(o);
            }

        // éléments : goulottes, rails, puis les autres ; à égalité, Id (le contexte est déjà trié par Id)
        var items = ctx.Items.Where(i => i.EnclosureId == view.EnclosureId && i.Face == view.Face && i.Error() == null).ToList();
        foreach (var kind in new[] { LayoutItemKind.Duct, LayoutItemKind.Rail, LayoutItemKind.Device, LayoutItemKind.TerminalStrip, LayoutItemKind.Plc, LayoutItemKind.Accessory })
            foreach (var it in items.Where(i => i.Kind == kind))
            {
                var size = LayoutSizes.Resolve(it, ctx);
                uint color = faulty.Contains(it.Id) ? IssueColor : Ink;
                string label = it.IsOwn ? it.Label.Trim() : ctx.Target(it).Tag.Trim();
                Rect2 paper;
                if (!size.IsKnown)
                {
                    var p0 = ToPaper(view, it.Position);
                    var p1 = ToPaper(view, new Point2(it.Position.X + MarkerSize, it.Position.Y + MarkerSize));
                    paper = Rect2.FromPoints(p0, p1);
                    b.Rect(it.Id, "box", p0, p1, ItemStroke, color, DashStyle.Dash);
                    b.Text(it.Id, "mark", paper.Center, "?", Math.Min(MaxTextHeight, Math.Max(paper.Height * 0.8, 0.5)), color, TextAnchor.Center);
                }
                else
                {
                    var f = LayoutSizes.Footprint(it, size);
                    var p0 = ToPaper(view, new Point2(f.X, f.Y));
                    var p1 = ToPaper(view, new Point2(f.Right, f.Bottom));
                    paper = Rect2.FromPoints(p0, p1);
                    b.Rect(it.Id, "box", p0, p1, ItemStroke, color);
                    if (kind == LayoutItemKind.Rail) b.Hatch(it.Id, paper, color);
                    else if (kind == LayoutItemKind.Duct) b.Comb(it.Id, paper, f, n, color);
                    if (label.Length > 0 && FitText(label, paper) is { } th)
                        b.Text(it.Id, "tag", paper.Center, label, th, color, TextAnchor.Center);
                }
                hits.Add(new LayoutHit(it.Id, paper));
            }

        foreach (var d in ctx.Dimensions.Where(d => d.EnclosureId == view.EnclosureId && d.Face == view.Face && d.Error() == null))
        {
            int first = prims.Count;
            b.Dimension(d.Id, "dim", d.Start, d.End, d.Offset, Ink);
            var bounds = Rect2.Bounding(prims.Skip(first).SelectMany(PointsOf));
            if (!bounds.IsEmpty) hits.Add(new LayoutHit(d.Id, bounds));
        }
        return new LayoutScene(prims.ToValueList(), hits.ToValueList());
    }

    private static IEnumerable<Point2> PointsOf(FolioEntity e) => e switch
    {
        GraphicShape s => s.Points,
        TextItem t => new[] { t.Position },
        _ => Array.Empty<Point2>(),
    };

    /// <summary>Plus grande hauteur de texte dans [1,8 ; 3,5] mm papier qui tient dans l'emprise ; nul si le repère ne tient pas.</summary>
    private static double? FitText(string text, Rect2 paper)
    {
        for (double h = MaxTextHeight; h >= MinTextHeight - 1e-9; h -= 0.1)
            if (text.Length * h * 0.6 <= paper.Width && h <= paper.Height) return Math.Round(h, 1);
        return null;
    }

    private sealed class Builder
    {
        private readonly LayoutView _view;
        private readonly List<FolioEntity> _out;

        public Builder(LayoutView view, List<FolioEntity> output) { _view = view; _out = output; }

        private EntityId Id(EntityId source, string part) => DerivedId.Of(_view.Id, $"layout/{source}/{part}");

        private void Shape(EntityId src, string part, ShapeKind kind, double width, uint color, DashStyle dash, params Point2[] pts) =>
            _out.Add(new GraphicShape
            {
                Id = Id(src, part), FolioId = _view.FolioId, Layer = Layer, ZOrder = _out.Count, Kind = kind, Points = pts.ToValueList(),
                Stroke = new Stroke(width, color, dash),
            });

        public void Rect(EntityId src, string part, Point2 a, Point2 c, double width, uint color, DashStyle dash = DashStyle.Solid) =>
            Shape(src, part, ShapeKind.Rect, width, color, dash, new Point2(Math.Min(a.X, c.X), Math.Min(a.Y, c.Y)), new Point2(Math.Max(a.X, c.X), Math.Max(a.Y, c.Y)));

        public void Line(EntityId src, string part, Point2 a, Point2 c, double width, uint color) => Shape(src, part, ShapeKind.Line, width, color, DashStyle.Solid, a, c);

        public void Text(EntityId src, string part, Point2 at, string text, double height, uint color, TextAnchor anchor, double angle = 0) =>
            _out.Add(new TextItem
            {
                Id = Id(src, part), FolioId = _view.FolioId, Layer = Layer, ZOrder = _out.Count, Position = at, Text = text, Height = height,
                Anchor = anchor, Color = color, Angle = angle,
            });

        /// <summary>Hachure à 45° (au plus ~100 traits) clippée au rectangle.</summary>
        public void Hatch(EntityId src, Rect2 r, uint color)
        {
            if (r.Width <= 0 || r.Height <= 0) return;
            double step = Math.Max(2, (r.Width + r.Height) / 100);
            int k = 0;
            for (double c = r.X - r.Bottom + step; c < r.Right - r.Y; c += step, k++)
            {
                double xa = Math.Max(r.X, r.Y + c), xb = Math.Min(r.Right, r.Bottom + c);
                if (xb - xa > 1e-9) Line(src, $"hatch/{k}", new Point2(xa, xa - c), new Point2(xb, xb - c), ThinStroke, color);
            }
        }

        /// <summary>Peigne : une dent tous les 10 mm de face le long de l'axe long (au plus ~400 dents).</summary>
        public void Comb(EntityId src, Rect2 paper, Rect2 face, double scale, uint color)
        {
            bool horizontal = face.Width >= face.Height;
            double length = horizontal ? face.Width : face.Height;
            double pitch = Math.Max(10, length / 400);
            int k = 0;
            for (double t = pitch; t < length - 1e-9; t += pitch, k++)
            {
                double d = t / scale;
                if (horizontal) Line(src, $"tooth/{k}", new Point2(paper.X + d, paper.Y), new Point2(paper.X + d, paper.Bottom), ThinStroke, color);
                else Line(src, $"tooth/{k}", new Point2(paper.X, paper.Y + d), new Point2(paper.Right, paper.Y + d), ThinStroke, color);
            }
        }

        /// <summary>Ligne de cote décalée de <paramref name="offset"/> (mm de face, signé, perpendiculaire à Start→End), flèches, valeur recalculée.</summary>
        public void Dimension(EntityId src, string part, Point2 start, Point2 end, double offset, uint color)
        {
            double dx = end.X - start.X, dy = end.Y - start.Y, len = Math.Sqrt((dx * dx) + (dy * dy));
            if (!(len > LayoutLimits.MinLength)) return;
            var ps = ToPaper(_view, start);
            var pe = ToPaper(_view, end);
            double ux = (pe.X - ps.X), uy = (pe.Y - ps.Y), ul = Math.Sqrt((ux * ux) + (uy * uy));
            ux /= ul; uy /= ul;
            double nx = -uy, ny = ux;                                 // perpendiculaire : rotation de +90° (Y vers le bas)
            double off = offset / _view.ScaleDenominator;
            var d1 = new Point2(ps.X + (nx * off), ps.Y + (ny * off));
            var d2 = new Point2(pe.X + (nx * off), pe.Y + (ny * off));
            double over = off < 0 ? -1 : 1;
            Line(src, part + "/ext1", ps, new Point2(d1.X + (nx * over), d1.Y + (ny * over)), ThinStroke, color);
            Line(src, part + "/ext2", pe, new Point2(d2.X + (nx * over), d2.Y + (ny * over)), ThinStroke, color);
            Line(src, part + "/line", d1, d2, ThinStroke, color);
            Arrow(src, part + "/arrow1", d1, ux, uy, color);
            Arrow(src, part + "/arrow2", d2, -ux, -uy, color);
            double angle = Math.Atan2(uy, ux) * 180 / Math.PI;
            if (angle > 90 || angle <= -90) angle += angle > 0 ? -180 : 180;
            var mid = new Point2((d1.X + d2.X) / 2, (d1.Y + d2.Y) / 2);
            Text(src, part + "/value", mid, LayoutText.Dimension(len), 2.5, color, TextAnchor.BottomCenter, angle);
        }

        private void Arrow(EntityId src, string part, Point2 tip, double dirX, double dirY, uint color)
        {
            const double l = 2, w = 0.6;
            var back = new Point2(tip.X + (dirX * l), tip.Y + (dirY * l));
            Shape(src, part, ShapeKind.Polyline, ThinStroke, color, DashStyle.Solid,
                new Point2(back.X - (dirY * w), back.Y + (dirX * w)), tip, new Point2(back.X + (dirY * w), back.Y - (dirX * w)));
        }
    }
}
