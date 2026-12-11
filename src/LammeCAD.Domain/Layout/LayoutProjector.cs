using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Terminals;

namespace LammeCAD.Domain.Layout;

/// <summary>Zone sélectionnable d'une vue : <see cref="Source"/> = <see cref="LayoutItem"/>, <see cref="LayoutDimension"/> ou <see cref="LayoutView"/>.</summary>
public sealed record LayoutHit(EntityId Source, Rect2 PaperBounds);

/// <summary>Primitives transitoires (jamais ajoutées au document) et zones de sélection d'une vue.</summary>
public sealed record LayoutScene(ValueList<FolioEntity> Primitives, ValueList<LayoutHit> Hits);

/// <summary>
/// Projection d'une face d'armoire sur un folio (ADR-0010 § 6). Fonction pure : le repère, l'encombrement et l'article sont lus à
/// chaque projection sur les cibles, rien n'est recopié. Primitives : <see cref="GraphicShape"/> et <see cref="TextItem"/> à Id dérivés
/// de (vue, source, partie), calque <see cref="Layer"/>. Les éléments en anomalie portent <see cref="IssueColor"/> (le rendu y substitue la couleur « Pin » du thème).
/// </summary>
public static partial class LayoutProjector
{
    public const string Layer = "layout.view";

    /// <summary>Couleur-témoin des éléments en anomalie (ARGB) ; le rendu la remplace par la couleur « Pin » de son thème.</summary>
    public const uint IssueColor = 0xFFE61E1E;

    private const uint Ink = 0xFF000000;
    private const double MarkerSize = 20, FaceStroke = 0.5, ThinStroke = 0.18, ItemStroke = 0.35, MaxTextHeight = 3.5, MinTextHeight = 1.8;

    public static Point2 ToPaper(LayoutView v, Point2 face) => new(v.Origin.X + (face.X / v.ScaleDenominator), v.Origin.Y + (face.Y / v.ScaleDenominator));

    public static Point2 ToFace(LayoutView v, Point2 paper) => new((paper.X - v.Origin.X) * v.ScaleDenominator, (paper.Y - v.Origin.Y) * v.ScaleDenominator);

    /// <summary>Couleur des tracés de fils (routage dans les goulottes) ; trajet direct faute de réseau : <see cref="IssueColor"/>.</summary>
    public const uint RouteColor = 0xFF1E78E6;

    /// <summary>
    /// Projette une vue. <paramref name="fill"/> : taux de remplissage des goulottes (<see cref="DuctFill.Compute"/>), affiché sous chaque goulotte ; nul = non affiché.
    /// <paramref name="routes"/> : tracés de fils à superposer (<see cref="Cables.WireRouting"/>), nul = non affichés.
    /// </summary>
    public static LayoutScene Project(LayoutView view, LayoutContext ctx, LayoutReport? report = null, DuctFillReport? fill = null, Cables.WireRouteReport? routes = null)
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(ctx);
        var prims = new List<FolioEntity>();
        var hits = new List<LayoutHit>();
        if (view.Error() != null || ctx.Entities.GetValueOrDefault(view.EnclosureId) is not Enclosure enc || enc.Error() != null)
            return new LayoutScene(prims.ToValueList(), hits.ToValueList());

        if (view.Projection != LayoutProjection.Face) return ProjectSpecial(view, ctx, enc);

        var b = new Builder(view, prims);
        double fw = enc.FaceWidth(view.Face, view.Sheet), fh = enc.FaceHeight(view.Face, view.Sheet);
        double n = view.ScaleDenominator;

        // contour de la face + cotes hors-tout (générées, jamais persistées)
        var origin = ToPaper(view, new Point2(0, 0));
        var corner = ToPaper(view, new Point2(fw, fh));
        b.Rect(view.Id, "face", origin, corner, FaceStroke, Ink);
        // plusieurs plaques ou portes : le titre de la vue dit laquelle (une armoire à une seule plaque et une seule porte garde le dessin historique)
        if (enc.SheetCount(view.Face) > 1)
            b.Text(view.Id, "sheet", new Point2(origin.X, origin.Y - 1), LayoutTable.FaceLabel(view.Face, view.Sheet), MaxTextHeight, Ink, TextAnchor.BottomLeft);
        hits.Add(new LayoutHit(view.Id, Rect2.FromPoints(origin, corner)));
        b.Dimension(view.Id, "width", new Point2(0, 0), new Point2(fw, 0), -8 * n, Ink);
        b.Dimension(view.Id, "height", new Point2(0, 0), new Point2(0, fh), 8 * n, Ink);
        // porte à position propre (« door.pos.N ») : légende sous la vue ; sans attribut, dessin antérieur inchangé
        if (view.Face == LayoutFace.Front && DoorPositionLegend(enc, view.Sheet) is { } doorAt)
            b.Text(view.Id, "legend/doorpos", new Point2(origin.X, corner.Y + 4), doorAt, MinTextHeight, Ink, TextAnchor.TopLeft);

        var faulty = new HashSet<EntityId>();
        if (report != null)
            foreach (var i in report.Issues)
            {
                faulty.Add(i.Subject);
                if (i.Other is { } o && i.Kind is LayoutIssueKind.Overlap or LayoutIssueKind.GapViolation) faulty.Add(o);
            }

        // éléments : goulottes, rails, puis les autres ; à égalité, Id (le contexte est déjà trié par Id)
        var items = ctx.Items.Where(i => i.EnclosureId == view.EnclosureId && i.Face == view.Face && i.Sheet == view.Sheet && i.Error() == null).ToList();
        foreach (var kind in new[] { LayoutItemKind.Zone, LayoutItemKind.Duct, LayoutItemKind.Rail, LayoutItemKind.Device, LayoutItemKind.TerminalStrip, LayoutItemKind.Plc, LayoutItemKind.Accessory })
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
                    // Encombrement inconnu (jamais de valeur inventée) : repère sous le marqueur pour retrouver l'appareil.
                    if (label.Length > 0) b.Text(it.Id, "tag", new Point2(paper.Center.X, paper.Bottom + 0.5), label, MinTextHeight, color, TextAnchor.TopCenter);
                }
                else if (kind == LayoutItemKind.Zone)
                {
                    var f = LayoutSizes.Footprint(it, size);
                    var p0 = ToPaper(view, new Point2(f.X, f.Y));
                    var p1 = ToPaper(view, new Point2(f.Right, f.Bottom));
                    paper = Rect2.FromPoints(p0, p1);
                    b.Rect(it.Id, "box", p0, p1, ItemStroke, color, DashStyle.DashDot);
                    // Seule la bande du titre est sélectionnable : les appareils posés dans la zone restent atteignables.
                    var strip = new Rect2(paper.X, paper.Y, paper.Width, Math.Min(paper.Height, MaxTextHeight + 1));
                    if (label.Length > 0) b.Text(it.Id, "tag", new Point2(paper.X + 1, paper.Y + 0.6), label, Math.Min(MaxTextHeight, Math.Max(MinTextHeight, strip.Height - 1.2)), color, TextAnchor.TopLeft);
                    hits.Add(new LayoutHit(it.Id, strip));
                    continue;
                }
                else
                {
                    var f = LayoutSizes.Footprint(it, size);
                    var p0 = ToPaper(view, new Point2(f.X, f.Y));
                    var p1 = ToPaper(view, new Point2(f.Right, f.Bottom));
                    paper = Rect2.FromPoints(p0, p1);
                    b.Rect(it.Id, "box", p0, p1, ItemStroke, color);
                    if (kind == LayoutItemKind.Rail) b.Hatch(it.Id, paper, color);
                    else if (kind == LayoutItemKind.Duct)
                    {
                        b.Comb(it.Id, paper, f, n, color);
                        // taux de remplissage sous la goulotte (calculé, jamais stocké)
                        if (fill?.Of(it.Id) is { } row)
                            b.Text(it.Id, "fill", new Point2(paper.Center.X, paper.Bottom + 0.4), LayoutText.Fixed(row.Ratio * 100, 1) + " %", MinTextHeight, row.Exceeded ? IssueColor : color, TextAnchor.TopCenter);
                    }
                    else if (!it.IsOwn || kind == LayoutItemKind.Accessory) b.Glyph(it.Id, LayoutGlyphs.FamilyOf(it, ctx), paper, color);
                    if (label.Length > 0 && FitText(label, paper) is { } th)
                        b.Text(it.Id, "tag", paper.Center, label, th, color, TextAnchor.Center);
                }
                hits.Add(new LayoutHit(it.Id, paper));
            }

        foreach (var d in ctx.Dimensions.Where(d => d.EnclosureId == view.EnclosureId && d.Face == view.Face && d.Sheet == view.Sheet && d.Error() == null))
        {
            int first = prims.Count;
            b.Dimension(d.Id, "dim", d.Start, d.End, d.Offset, Ink);
            var bounds = Rect2.Bounding(prims.Skip(first).SelectMany(PointsOf));
            if (!bounds.IsEmpty) hits.Add(new LayoutHit(d.Id, bounds));
        }
        if (routes != null)
        {
            int k = 0;
            foreach (var r in routes.On(view.EnclosureId, view.Face, view.Sheet).OrderBy(r => r.WireKey, StringComparer.Ordinal))
                b.Path(view.Id, $"route/{k++}", r.Path.Select(p => ToPaper(view, p)).ToArray(), r.Status == Cables.WireRouteStatus.Disconnected ? IssueColor : RouteColor);
        }
        return new LayoutScene(prims.ToValueList(), hits.ToValueList());
    }

    // ---------- nomenclature d'implantation du folio ----------

    private const double ListRowHeight = 4, ListTextHeight = 2.2, ListGap = 6, ListReserve = 32, ListMargin = 12;
    private static readonly double[] ListColumns = { 22, 20, 44, 34 };
    private static readonly string[] ListHeaders = { "Repère", "Type", "Article", "L × H × P (mm)" };

    /// <summary>
    /// Nomenclature d'implantation d'un folio : un tableau des éléments (repère, type, article, encombrement) des faces affichées par
    /// <paramref name="views"/>, posé à droite des vues ou, à défaut, dessous, dans la zone libre du cadre (au-dessus du cartouche).
    /// Un tableau qui ne tient pas est tronqué par une ligne qui le dit ; faute de place pour au moins deux lignes, rien n'est dessiné.
    /// Lecture seule : repère, article et encombrement sont lus à chaque projection, aucune vérité n'est stockée sur le folio.
    /// </summary>
    public static ValueList<FolioEntity> ProjectList(Folio folio, IReadOnlyList<LayoutView> views, LayoutContext ctx)
    {
        ArgumentNullException.ThrowIfNull(folio);
        ArgumentNullException.ThrowIfNull(views);
        ArgumentNullException.ThrowIfNull(ctx);
        var empty = new List<FolioEntity>().ToValueList();
        var shown = views.Where(v => v.FolioId == folio.Id && v.Error() == null && ctx.Entities.GetValueOrDefault(v.EnclosureId) is Enclosure { } e && e.Error() == null).OrderBy(v => v.Id.Value).ToList();
        if (shown.Count == 0) return empty;

        var faces = shown.Where(v => v.Projection == LayoutProjection.Face).Select(v => (v.EnclosureId, v.Face, v.Sheet)).ToHashSet();
        var items = ctx.Items.ToDictionary(i => i.Id);
        var table = LayoutTable.Build(ctx, new LayoutReport(ValueList<LayoutIssue>.Empty));
        var lines = new List<(bool Heading, string[] Cells)>();
        foreach (var encId in shown.Select(v => v.EnclosureId).Distinct())
        {
            var rows = table.Rows.Where(r => items.TryGetValue(r.Item, out var it) && it.EnclosureId == encId && it.Kind != LayoutItemKind.Zone && faces.Contains((encId, it.Face, it.Sheet))).ToList();
            if (rows.Count == 0) continue;
            lines.Add((true, new[] { rows[0].Enclosure.Length > 0 ? rows[0].Enclosure : "—" }));
            foreach (var r in rows) lines.Add((false, new[] { r.Tag, r.Kind, r.Article, r.Size }));
        }
        if (lines.Count == 0) return empty;

        // zone libre : à droite des vues (cotes hors-tout comprises), sinon dessous
        var inner = FolioFrame.Of(folio).Inner;
        double totalW = ListColumns.Sum(), viewsRight = double.MinValue, viewsBottom = double.MinValue;
        foreach (var v in shown)
        {
            var enc = (Enclosure)ctx.Entities[v.EnclosureId];
            var (w, h) = ViewExtent(v, enc);
            viewsRight = Math.Max(viewsRight, v.Origin.X + (w / v.ScaleDenominator) + 14);
            viewsBottom = Math.Max(viewsBottom, v.Origin.Y + (h / v.ScaleDenominator));
        }
        double bottom = inner.Bottom - ListReserve;
        Point2 at;
        if (viewsRight + ListGap + totalW <= inner.Right) at = new Point2(viewsRight + ListGap, inner.Y + ListMargin);
        else if (inner.X + ListMargin + totalW <= inner.Right) at = new Point2(inner.X + ListMargin, viewsBottom + ListGap + 6);
        else return empty;
        int capacity = (int)Math.Floor((bottom - at.Y) / ListRowHeight) - 2;       // titre + en-tête
        if (capacity < 2) return empty;
        int hidden = 0;
        if (lines.Count > capacity)
        {
            hidden = lines.Count - (capacity - 1);
            lines = lines.Take(capacity - 1).ToList();
        }

        var prims = new List<FolioEntity>();
        var b = new Builder(shown[0], prims);
        var src = shown[0].Id;
        double top = at.Y + ListRowHeight;                                         // sous le titre
        b.Text(src, "list/title", new Point2(at.X, at.Y + (ListRowHeight / 2)), "Nomenclature d'implantation", 3, Ink, TextAnchor.MiddleLeft);
        int rowCount = lines.Count + 1 + (hidden > 0 ? 1 : 0);
        double height = rowCount * ListRowHeight;
        b.Rect(src, "list/frame", new Point2(at.X, top), new Point2(at.X + totalW, top + height), ItemStroke, Ink);
        double x = at.X;
        for (int c = 0; c < ListColumns.Length; c++)
        {
            if (c > 0) b.Line(src, $"list/col{c}", new Point2(x, top), new Point2(x, top + height), ThinStroke, Ink);
            b.Text(src, $"list/h{c}", new Point2(x + 1, top + (ListRowHeight / 2)), Clip(ListHeaders[c], ListColumns[c]), ListTextHeight, Ink, TextAnchor.MiddleLeft);
            x += ListColumns[c];
        }
        b.Line(src, "list/hline", new Point2(at.X, top + ListRowHeight), new Point2(at.X + totalW, top + ListRowHeight), ItemStroke, Ink);
        for (int i = 0; i < lines.Count; i++)
        {
            double y = top + ((i + 1) * ListRowHeight);
            var (heading, cells) = lines[i];
            if (heading)
            {
                b.Line(src, $"list/r{i}", new Point2(at.X, y), new Point2(at.X + totalW, y), ThinStroke, Ink);
                b.Text(src, $"list/c{i}/0", new Point2(at.X + 1, y + (ListRowHeight / 2)), Clip(cells[0], totalW), ListTextHeight, Ink, TextAnchor.MiddleLeft);
                continue;
            }
            x = at.X;
            for (int c = 0; c < ListColumns.Length; c++)
            {
                b.Text(src, $"list/c{i}/{c}", new Point2(x + 1, y + (ListRowHeight / 2)), Clip(cells[c], ListColumns[c]), ListTextHeight, Ink, TextAnchor.MiddleLeft);
                x += ListColumns[c];
            }
        }
        if (hidden > 0)
            b.Text(src, "list/more", new Point2(at.X + 1, top + ((lines.Count + 1.5) * ListRowHeight)), $"… + {hidden} ligne(s) non imprimée(s) : voir l'export de la liste d'implantation", ListTextHeight, Ink, TextAnchor.MiddleLeft);
        return prims.ToValueList();
    }

    /// <summary>Texte tronqué (avec « … ») pour tenir dans une colonne de <paramref name="width"/> mm.</summary>
    private static string Clip(string text, double width)
    {
        int max = Math.Max(1, (int)Math.Floor((width - 2) / (ListTextHeight * 0.6)));
        return text.Length <= max ? text : text[..Math.Max(0, max - 1)] + "…";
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

        /// <summary>Tracé de fil (polyligne fine) ; ignoré à moins de deux points.</summary>
        public void Path(EntityId src, string part, Point2[] pts, uint color)
        {
            if (pts.Length >= 2) Shape(src, part, ShapeKind.Polyline, ThinStroke, color, DashStyle.Solid, pts);
        }

        public void Text(EntityId src, string part, Point2 at, string text, double height, uint color, TextAnchor anchor, double angle = 0) =>
            _out.Add(new TextItem
            {
                Id = Id(src, part), FolioId = _view.FolioId, Layer = Layer, ZOrder = _out.Count, Position = at, Text = text, Height = height,
                Anchor = anchor, Color = color, Angle = angle,
            });

        public void Circle(EntityId src, string part, Point2 center, double radius, uint color) =>
            _out.Add(new GraphicShape
            {
                Id = Id(src, part), FolioId = _view.FolioId, Layer = Layer, ZOrder = _out.Count, Kind = ShapeKind.Circle, Points = new[] { center }.ToValueList(),
                Radius = radius, Stroke = new Stroke(ThinStroke, color, DashStyle.Solid),
            });

        /// <summary>
        /// Graphisme générique d'une famille d'appareil dans l'emprise <paramref name="r"/> (mm papier) : primitives simples placées en bandes haute
        /// et basse, le repère reste libre au centre. Omis si l'emprise est trop petite pour rester lisible. Aucun graphisme de constructeur.
        /// </summary>
        public void Glyph(EntityId src, LayoutFamily family, Rect2 r, uint color)
        {
            if (family == LayoutFamily.Generic) return;
            if (family == LayoutFamily.EarthBar)
            {
                // barrette : une vis par point de raccordement le long de la plus grande dimension (la barrette est basse, pas de seuil de hauteur)
                bool horizontal = r.Width >= r.Height;
                double length = horizontal ? r.Width : r.Height, across = horizontal ? r.Height : r.Width;
                if (length < 2 || across < 0.4) return;
                int holes = (int)Math.Clamp(Math.Floor(length / Math.Max(across, 1)), 1, 60);
                double step = length / holes;
                for (int i = 0; i < holes; i++)
                {
                    double a = (horizontal ? r.X : r.Y) + ((i + 0.5) * step);
                    Circle(src, $"glyph/pe{i}", horizontal ? new Point2(a, r.Y + (r.Height / 2)) : new Point2(r.X + (r.Width / 2), a), Math.Min(step, across) * 0.25, color);
                }
                return;
            }
            if (r.Width < 4 || r.Height < 4 || (r.Height < 10 && family != LayoutFamily.Handle)) return;
            double screw = Math.Min(Math.Max(r.Width * 0.08, 0.4), 0.9);
            Point2 At(double fx, double fy) => new(r.X + (r.Width * fx), r.Y + (r.Height * fy));
            switch (family)
            {
                case LayoutFamily.Disconnector:
                    for (int k = 0; k < 3; k++)
                    {
                        double fx = 0.2 + (0.3 * k);
                        Circle(src, $"glyph/t{k}", At(fx, 0.07), screw, color);
                        Circle(src, $"glyph/b{k}", At(fx, 0.93), screw, color);
                    }
                    // axe de commande au centre (reporté en porte par la poignée)
                    Circle(src, "glyph/shaft", At(0.5, 0.5), Math.Min(r.Width, r.Height) * 0.12, color);
                    Line(src, "glyph/shaft.h", At(0.38, 0.5), At(0.62, 0.5), ThinStroke, color);
                    break;
                case LayoutFamily.Handle:
                    Circle(src, "glyph/ring", At(0.5, 0.5), Math.Min(r.Width, r.Height) * 0.42, color);
                    Rect(src, "glyph/grip", At(0.42, 0.12), At(0.58, 0.88), ThinStroke, color);
                    break;
                case LayoutFamily.Breaker:
                    Circle(src, "glyph/s0", At(0.5, 0.07), screw, color);
                    Circle(src, "glyph/s1", At(0.5, 0.93), screw, color);
                    Rect(src, "glyph/lever", At(0.3, 0.15), At(0.7, 0.27), ThinStroke, color);
                    Line(src, "glyph/toggle", At(0.5, 0.15), At(0.5, 0.27), ThinStroke, color);
                    break;
                case LayoutFamily.Contactor:
                    for (int k = 0; k < 3; k++)
                    {
                        double fx = 0.2 + (0.3 * k);
                        Circle(src, $"glyph/t{k}", At(fx, 0.07), screw, color);
                        Circle(src, $"glyph/b{k}", At(fx, 0.93), screw, color);
                    }
                    Rect(src, "glyph/coil", At(0.2, 0.15), At(0.8, 0.25), ThinStroke, color);
                    Line(src, "glyph/bar", At(0, 0.83), At(1, 0.83), ThinStroke, color);
                    break;
                case LayoutFamily.Relay:
                    Rect(src, "glyph/coil", At(0.3, 0.1), At(0.7, 0.22), ThinStroke, color);
                    Line(src, "glyph/diag", At(0.3, 0.22), At(0.7, 0.1), ThinStroke, color);
                    Circle(src, "glyph/b0", At(0.3, 0.93), screw, color);
                    Circle(src, "glyph/b1", At(0.7, 0.93), screw, color);
                    break;
                case LayoutFamily.TerminalBlock:
                {
                    bool horizontal = r.Width >= r.Height;
                    double length = horizontal ? r.Width : r.Height;
                    int cells = (int)Math.Clamp(Math.Floor(length / 2.5), 1, 40);
                    double step = length / cells;
                    for (int i = 0; i < cells; i++)
                    {
                        double a = (horizontal ? r.X : r.Y) + (i * step);
                        if (i > 0)
                            Line(src, $"glyph/sep{i}", horizontal ? new Point2(a, r.Y) : new Point2(r.X, a), horizontal ? new Point2(a, r.Bottom) : new Point2(r.Right, a), ThinStroke, color);
                        Circle(src, $"glyph/screw{i}", horizontal ? new Point2(a + (step / 2), r.Y + (r.Height * 0.12)) : new Point2(r.X + (r.Width * 0.12), a + (step / 2)),
                            Math.Min(step * 0.22, 0.9), color);
                    }
                    break;
                }
                case LayoutFamily.PowerSupply:
                    Line(src, "glyph/sep", At(0, 0.26), At(1, 0.26), ThinStroke, color);
                    Text(src, "glyph/ac", At(0.25, 0.13), "~", Math.Min(MaxTextHeight, r.Height * 0.14), color, TextAnchor.Center);
                    Text(src, "glyph/dc", At(0.75, 0.13), "=", Math.Min(MaxTextHeight, r.Height * 0.14), color, TextAnchor.Center);
                    break;
                case LayoutFamily.Pushbutton:
                case LayoutFamily.Pilot:
                    Circle(src, "glyph/ring", At(0.5, 0.5), Math.Min(r.Width, r.Height) * 0.3, color);
                    if (family == LayoutFamily.Pilot)
                    {
                        Line(src, "glyph/x1", At(0.35, 0.35), At(0.65, 0.65), ThinStroke, color);
                        Line(src, "glyph/x2", At(0.65, 0.35), At(0.35, 0.65), ThinStroke, color);
                    }
                    break;
                case LayoutFamily.Hmi:
                    Rect(src, "glyph/screen", At(0.12, 0.12), At(0.88, 0.75), ThinStroke, color);
                    break;
                case LayoutFamily.Plc:
                {
                    int leds = (int)Math.Clamp(Math.Floor(r.Width / 3), 1, 8);
                    double side = Math.Min(1.2, r.Width / (leds * 2));
                    for (int i = 0; i < leds; i++)
                    {
                        double x = r.X + (r.Width * (i + 0.5) / leds), y = r.Y + (r.Height * 0.06);
                        Rect(src, $"glyph/led{i}", new Point2(x - (side / 2), y), new Point2(x + (side / 2), y + side), ThinStroke, color);
                    }
                    Rect(src, "glyph/port", At(0.15, 0.8), At(0.85, 0.92), ThinStroke, color);
                    break;
                }
            }
        }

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
