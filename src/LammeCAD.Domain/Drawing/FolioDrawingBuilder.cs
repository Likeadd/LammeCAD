using LammeCAD.Domain.CrossRef;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Layers;
using LammeCAD.Domain.Layout;
using LammeCAD.Domain.Symbols;

namespace LammeCAD.Domain.Drawing;

/// <summary>
/// Projection papier unique d'un folio (PDF, DXF, impression, aperçu) : cadre, entités dans l'ordre (ZOrder, Id), corps de symboles transformés, repères,
/// étiquettes de broches, fils, numéros de fil, renvois croisés, jonctions, vues d'implantation, cartouche. Exclus : papier, ombre, grille, sélection,
/// outils, croix de broches non connectées, toute aide d'écran. Fonction pure : aucune entité modifiée ; résultats calculés fournis, jamais recalculés.
/// </summary>
public static class FolioDrawingBuilder
{
    public static FolioDrawing Build(Folio folio, IReadOnlyList<Entity> entities, ISymbolCatalog symbols, DrawingInputs inputs)
    {
        ArgumentNullException.ThrowIfNull(folio);
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(symbols);
        ArgumentNullException.ThrowIfNull(inputs);
        var info = entities.OfType<ProjectInfo>().MinBy(p => p.Id.Value);
        var components = entities.OfType<Component>().ToDictionary(c => c.Id);
        var terminalLabels = DrawPlacement.TerminalLabels(entities);
        var onFolio = entities.OfType<FolioEntity>().Where(e => e.FolioId == folio.Id && e is not LayoutView).OrderBy(e => e.ZOrder).ThenBy(e => e.Id.Value).ToList();
        var items = new List<DrawItem>();
        items.AddRange(DrawPlacement.Frame(folio, info));

        // calques (P14 L4-e) : masqué = absent des sorties ; couleur de calque = remplace le noir par défaut des formes et textes. Cadre et cartouche : jamais filtrés.
        var layers = LayerTable.Build(entities);
        var layerFx = layers.HasEffect;
        var numbered = new List<Wire>();
        var wireClasses = LammeCAD.Domain.Wiring.WireClasses.Of(info);
        var sizes = TextSizes.Of(info);
        // langue de sortie : textes libres, titre du folio et description du projet traduits par le glossaire (sorties seulement)
        var tr = Projects.ProjectTranslation.Translator(entities, info);
        Dictionary<EntityId, ImageAsset>? images = null;
        foreach (var e in onFolio)
        {
            if (layerFx && !layers.IsVisible(e)) continue;
            switch (e)
            {
                case GraphicShape s: Shape(items, s, DrawPlacement.UserLayer(s.Layer), layerFx ? layers.ColorOf(s) : null); break;
                case TextItem t: Text(items, t with { Text = tr(t.Text) }, DrawPlacement.UserLayer(t.Layer), layerFx ? layers.ColorOf(t) : null); break;
                case Wire w:
                    if (w.Points.Count >= 2)
                    {
                        var wc = LammeCAD.Domain.Wiring.WireClasses.Find(wireClasses, w.Class);
                        items.Add(new DrawPolyline(DrawPlacement.UserLayer(w.Layer), wc?.DisplayColor ?? DrawPlacement.WireColor, wc?.Width ?? DrawPlacement.WireWidth,
                            wc?.Dash ?? DashStyle.Solid, w.Points, false, false));
                    }
                    if (!string.IsNullOrWhiteSpace(w.Number)) numbered.Add(w);
                    break;
                case SymbolInstance i: Symbol(items, i, symbols, components, terminalLabels, inputs, sizes); break;
                case FolioImage im:
                    images ??= entities.OfType<ImageAsset>().GroupBy(a => a.Id).ToDictionary(g => g.Key, g => g.First());
                    if (images.TryGetValue(im.ImageId, out var asset)) items.Add(new DrawImage(DrawPlacement.UserLayer(im.Layer), 0, 0, DashStyle.Solid, im.Box, asset));
                    break;
            }
        }
        var nodes = numbered.Count == 0 ? null : new WireNodes(onFolio.OfType<Wire>())
            .WithZones(inputs.CrossRefs is { } xrefs ? DrawPlacement.CoilXrefZones(onFolio.OfType<SymbolInstance>(), symbols, xrefs) : Enumerable.Empty<Rect2>());
        foreach (var w in numbered)
            if (DrawPlacement.WireNumber(w, nodes) is { } n)
                items.Add(new DrawText(DrawPlacement.LayerWireNumber, DrawPlacement.WireColor, 0, DashStyle.Solid, n.Position, DrawPlacement.OneLine(w.Number!.Trim()),
                    sizes.WireNumber, 0, n.Horizontal ? TextAnchor.BottomCenter : TextAnchor.BottomLeft, false));

        if (inputs.Layout is { } ctx)
        {
            var layoutViews = entities.OfType<LayoutView>().Where(v => v.FolioId == folio.Id).OrderBy(v => v.Id.Value).ToList();
            foreach (var p in layoutViews.SelectMany(v => LayoutProjector.Project(v, ctx, null, inputs.DuctFill).Primitives).Concat(LayoutProjector.ProjectList(folio, layoutViews, ctx)))
                switch (p)
                {
                    case GraphicShape s: Shape(items, s, DrawPlacement.LayerLayout); break;
                    case TextItem t: Text(items, t, DrawPlacement.LayerLayout); break;
                }
        }

        if (inputs.Potentials is { } pr)
            foreach (var j in pr.JunctionsOf(folio.Id))
                items.Add(new DrawCircle(DrawPlacement.LayerJunction, DrawPlacement.WireColor, 0, DashStyle.Solid, j, DrawPlacement.JunctionRadius, true));

        items.AddRange(TitleBlocks.Draw(inputs.TitleBlock, TranslatedFields(TitleBlocks.Fields(info, folio, inputs.FolioCount), folio, tr), folio.Width, folio.Height, TitleBlocks.Logo(entities.OfType<ImageAsset>(), info), entities.OfType<ImageAsset>().ToList(), DrawingThemes.Of(info)));
        return new FolioDrawing(folio.Id, folio.Width, folio.Height, items.ToValueList());
    }

    private static ValueMap TranslatedFields(ValueMap m, Folio folio, Func<string, string> tr)
    {
        foreach (var k in new[] { "folio.title", "project.description" })
            if (m.TryGetValue(k, out var v)) m = m.With(k, tr(v));
        return m;
    }

    /// <summary>Primitives transitoires (formes et textes, ex. vue d'implantation) converties en éléments de dessin sur <paramref name="layer"/>.</summary>
    public static ValueList<DrawItem> Primitives(IEnumerable<FolioEntity> primitives, string layer)
    {
        ArgumentNullException.ThrowIfNull(primitives);
        var items = new List<DrawItem>();
        foreach (var p in primitives)
            switch (p)
            {
                case GraphicShape s: Shape(items, s, layer); break;
                case TextItem t: Text(items, t, layer); break;
            }
        return items.ToValueList();
    }

    private static uint Fill(uint color) => (color & 0x00FFFFFFu) | (90u << 24);

    private static uint ShapeColor(uint c) => c == 0xFF000000 ? DrawPlacement.InkColor : c;

    private static void Shape(List<DrawItem> items, GraphicShape s, string layer, uint? layerColor = null)
    {
        var col = s.Stroke.Color == 0xFF000000 && layerColor is { } lc ? lc : ShapeColor(s.Stroke.Color);
        var pts = s.Points;
        double w = s.Stroke.Width;
        var dash = s.Stroke.Dash;
        switch (s.Kind)
        {
            case ShapeKind.Line when pts.Count == 2:
                items.Add(new DrawLine(layer, col, w, dash, pts[0], pts[1])); break;
            case ShapeKind.Polyline when pts.Count >= 2:
                items.Add(new DrawPolyline(layer, col, w, dash, pts, false, false)); break;
            case ShapeKind.Rect when pts.Count == 2:
                var r = Rect2.FromPoints(pts[0], pts[1]);
                var corners = ValueList.Of(new Point2(r.X, r.Y), new Point2(r.Right, r.Y), new Point2(r.Right, r.Bottom), new Point2(r.X, r.Bottom));
                if (s.Filled) items.Add(new DrawPolyline(layer, Fill(col), 0, DashStyle.Solid, corners, true, true));
                items.Add(new DrawPolyline(layer, col, w, dash, corners, true, false)); break;
            case ShapeKind.Circle when pts.Count == 1:
                if (s.Filled) items.Add(new DrawCircle(layer, Fill(col), 0, DashStyle.Solid, pts[0], s.Radius, true));
                items.Add(new DrawCircle(layer, col, w, dash, pts[0], s.Radius, false)); break;
            case ShapeKind.Arc when pts.Count == 1:
                items.Add(new DrawArc(layer, col, w, dash, pts[0], s.Radius, s.StartAngle, s.SweepAngle)); break;
        }
    }

    private static void Text(List<DrawItem> items, TextItem t, string layer, uint? layerColor = null)
    {
        var col = t.Color == 0xFF000000 ? layerColor ?? DrawPlacement.InkColor : t.Color;
        var lines = DrawPlacement.SplitLines(t.Text);
        for (int k = 0; k < lines.Count; k++)
            if (lines[k].Length > 0)
                items.Add(new DrawText(layer, col, 0, DashStyle.Solid, DrawPlacement.TextLinePoint(t, k), lines[k], t.Height, t.Angle, TextAnchor.BottomLeft, false));
    }

    private static void Symbol(List<DrawItem> items, SymbolInstance i, ISymbolCatalog symbols, Dictionary<EntityId, Component> components,
        Dictionary<EntityId, string> terminalLabels, DrawingInputs inputs, TextSizes sizes)
    {
        var def = symbols.Find(i.SymbolKey);
        if (def == null) return;
        def = PinLabelOverrides.Apply(def, i);   // libellés de broches propres à l'instance (contacts successifs d'une bobine)
        var tr = i.Transform;
        int deg = ((int)i.Rotation % 360 + 360) % 360;
        const uint ink = DrawPlacement.InkColor;
        var layer = DrawPlacement.UserLayer(i.Layer);
        foreach (var pr in def.Primitives)
        {
            var pts = pr.Points;
            double w = Math.Max(pr.StrokeWidth, DrawPlacement.SymbolWidth);
            Point2 T(Point2 p) => tr.Apply(p);
            switch (pr.Kind)
            {
                case PrimitiveKind.Line when pts.Count == 2:
                    items.Add(new DrawLine(layer, ink, w, DashStyle.Solid, T(pts[0]), T(pts[1]))); break;
                case PrimitiveKind.Polyline when pts.Count >= 2:
                    var path = pts.Select(T).ToValueList();
                    if (pr.Filled) items.Add(new DrawPolyline(layer, ink, 0, DashStyle.Solid, path, true, true));
                    items.Add(new DrawPolyline(layer, ink, w, DashStyle.Solid, path, false, false)); break;
                case PrimitiveKind.Rect when pts.Count == 2:
                    var r = Rect2.FromPoints(pts[0], pts[1]);
                    var corners = new[] { new Point2(r.X, r.Y), new Point2(r.Right, r.Y), new Point2(r.Right, r.Bottom), new Point2(r.X, r.Bottom) }.Select(T).ToValueList();
                    if (pr.Filled) items.Add(new DrawPolyline(layer, ink, 0, DashStyle.Solid, corners, true, true));
                    items.Add(new DrawPolyline(layer, ink, w, DashStyle.Solid, corners, true, false)); break;
                case PrimitiveKind.Circle when pts.Count == 1:
                    if (pr.Filled) items.Add(new DrawCircle(layer, ink, 0, DashStyle.Solid, T(pts[0]), pr.Radius, true));
                    items.Add(new DrawCircle(layer, ink, w, DashStyle.Solid, T(pts[0]), pr.Radius, false)); break;
                case PrimitiveKind.Arc when pts.Count == 1:
                    items.Add(new DrawArc(layer, ink, w, DashStyle.Solid, T(pts[0]), pr.Radius, (i.Mirror ? 180 - pr.Start : pr.Start) + deg, i.Mirror ? -pr.Sweep : pr.Sweep)); break;
                case PrimitiveKind.Text when pts.Count == 1 && !string.IsNullOrEmpty(pr.Text):
                    var txt = DrawPlacement.OneLine(pr.Text);
                    if (txt.Length > 0) items.Add(new DrawText(layer, ink, 0, DashStyle.Solid, T(pts[0]), txt, pr.TextHeight, deg, TextAnchor.BottomLeft, false));
                    break;
            }
        }
        var local = def.Bounds();
        foreach (var pin in def.ConnectionPoints)
            if (pin.Label.Length > 0 && DrawPlacement.OneLine(pin.Label) is { Length: > 0 } label)
                items.Add(new DrawText(layer, ink, 0, DashStyle.Solid, tr.Apply(DrawPlacement.PinLabelAnchor(local, pin.Position, label, i.Mirror, sizes.PinLabel)), label,
                    sizes.PinLabel, deg, TextAnchor.BottomLeft, false));

        var b = EntityGeometry.SymbolBounds(i, symbols);
        var tag = i.ComponentId is { } cid && components.TryGetValue(cid, out var comp) && comp.Tag.Trim().Length > 0 ? comp.Tag.Trim()
            : terminalLabels.TryGetValue(i.Id, out var term) ? term : i.Tag;
        if (DrawPlacement.TagHidden(i)) tag = "";
        if (DrawPlacement.OneLine(tag) is { Length: > 0 } tagText)
            items.Add(new DrawText(layer, ink, 0, DashStyle.Solid, DrawPlacement.TagPosition(b, sizes.Tag), tagText, sizes.Tag, 0, TextAnchor.BottomRight, true));
        if (inputs.CrossRefs is { } xr) CrossRef(items, i, def.Role, xr, b);
    }

    private static void CrossRef(List<DrawItem> items, SymbolInstance i, SymbolRole role, CrossReferences xr, Rect2 b)
    {
        DrawItem T(string text, Point2 p, bool right = false) => new DrawText(DrawPlacement.LayerXref, DrawPlacement.MutedColor, 0, DashStyle.Solid, p, DrawPlacement.OneLine(text),
            DrawPlacement.SmallHeight, 0, right ? TextAnchor.BottomRight : TextAnchor.BottomLeft, false);
        switch (role)
        {
            case SymbolRole.Coil:
                if (xr.ForSymbol(i.Id) is not { } e || e.Coil != i.Id) return;
                var table = DrawPlacement.CoilXrefs(e, b, xr.Format, xr.Labels);
                foreach (var (a, z) in table.Lines)
                    items.Add(new DrawLine(DrawPlacement.LayerXref, DrawPlacement.MutedColor, DrawPlacement.XrefGlyphWidth, DashStyle.Solid, a, z));
                foreach (var cell in table.Texts) items.Add(T(cell.Text, cell.Position, cell.AlignRight));
                break;
            case SymbolRole.ContactNo or SymbolRole.ContactNc or SymbolRole.ContactCo or SymbolRole.PowerContact:
                if (xr.ForSymbol(i.Id) is { } coil) items.Add(T(CrossRefText.Location(coil.Location, xr.Format, xr.Labels), DrawPlacement.ContactXrefPosition(b), true));
                break;
            case SymbolRole.OffPageIn or SymbolRole.OffPageOut:
                var ends = xr.OppositeEnds(i.Id);
                if (ends.Count > 0) items.Add(T(CrossRefText.Ends(ends, xr.Format, xr.Labels), DrawPlacement.SideXrefPosition(b)));
                break;
        }
    }
}
