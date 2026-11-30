using VoltCAD.Application.Layout;
using VoltCAD.Domain;
using VoltCAD.Domain.Articles;
using VoltCAD.Domain.Entities;
using VoltCAD.Domain.Geometry;
using VoltCAD.Domain.Layout;

namespace VoltCAD.Application.Tools;

/// <summary>Ce que l'outil place : un objet existant (appareil, bornier, automate) ou un élément propre (rail, goulotte, accessoire) de dimensions imposées.</summary>
public sealed record LayoutPlaceRequest(LayoutItemKind Kind, EntityId? Target = null, Dimensions? Size = null, string? Article = null, string Label = "")
{
    public bool IsOwn => Kind is LayoutItemKind.Rail or LayoutItemKind.Duct or LayoutItemKind.Accessory;
}

/// <summary>
/// Placement en armoire. Aperçu de l'emprise sous le curseur (centrée sur le curseur) ; accrochage dans l'ordre : axe du rail survolé
/// (centre de l'emprise sur l'axe, rail affecté), bords des éléments voisins (2 mm papier), grille de face de 5 mm. Un clic = une
/// transaction ; Échap annule sans rien écrire. Rotation par quart de tour. Un objet existant n'est placé qu'une fois (l'outil se termine) ;
/// un rail, une goulotte ou un accessoire peuvent être posés à la suite.
/// </summary>
public sealed class LayoutPlaceTool : Tool
{
    /// <summary>Pas de la grille de face (mm).</summary>
    public const double FaceGrid = 5;
    /// <summary>Tolérance d'accrochage aux bords voisins (mm papier).</summary>
    public const double EdgeTolerancePaper = 2;
    /// <summary>Côté du marqueur d'un encombrement inconnu (mm de face) : aperçu seulement.</summary>
    public const double UnknownMarker = 20;

    private readonly LayoutPlaceRequest _req;
    private Rotation90 _rot;
    private bool _hasPos;
    private Point2 _raw;
    private LayoutView? _view;
    private Enclosure? _enclosure;
    private Point2 _pos;
    private double _w, _h;
    private EntityId? _rail;

    public LayoutPlaceTool(ToolContext c, LayoutPlaceRequest request) : base(c) { _req = request ?? throw new ArgumentNullException(nameof(request)); }

    public override string Id => "layout.place";
    public override string Name => "Placer en armoire";
    public LayoutPlaceRequest Request => _req;

    /// <summary>Vue survolée (nul hors de toute face).</summary>
    public LayoutView? View => _view;
    /// <summary>Position (coin haut-gauche de l'emprise, mm de face) que prendrait l'élément.</summary>
    public Point2 FacePosition => _pos;
    /// <summary>Rail qui serait affecté à l'élément.</summary>
    public EntityId? RailTarget => _rail;
    public Rotation90 Rotation => _rot;
    /// <summary>Dernier refus (message en français) ; vide si le dernier clic a placé l'élément.</summary>
    public string LastError { get; private set; } = "";
    /// <summary>Dernier élément créé.</summary>
    public LayoutItem? Placed { get; private set; }

    public override IReadOnlyList<PreviewShape> Preview
    {
        get
        {
            if (!_hasPos || _view == null) return Array.Empty<PreviewShape>();
            var a = LayoutProjector.ToPaper(_view, _pos);
            var b = LayoutProjector.ToPaper(_view, new Point2(_pos.X + _w, _pos.Y + _h));
            return new[] { new PreviewShape(ShapeKind.Rect, ValueList.Of(a, b), Dashed: true) };
        }
    }

    public override void PointerMove(PointerInfo p)
    {
        _raw = p.World;
        _hasPos = true;
        Update();
        C.Invalidate();
    }

    public override void PointerDown(PointerInfo p)
    {
        PointerMove(p);
        if (_view == null || C.Layout == null)
        {
            LastError = C.Layout == null ? "implantation indisponible" : "pointer à l'intérieur d'une face d'armoire";
            return;
        }
        try
        {
            Placed = _req.Kind switch
            {
                LayoutItemKind.Rail => C.Layout.AddRail(_view.EnclosureId, _view.Face, _pos, Own(), _req.Article, _req.Label, _rot, _view.Sheet),
                LayoutItemKind.Duct => C.Layout.AddDuct(_view.EnclosureId, _view.Face, _pos, Own(), _req.Article, _req.Label, _rot, _view.Sheet),
                LayoutItemKind.Accessory => C.Layout.AddAccessory(_view.EnclosureId, _view.Face, _pos, Own(), _req.Article, _req.Label, _rot, _view.Sheet),
                _ => C.Layout.PlaceItem(_view.EnclosureId, _view.Face, _req.Kind, _req.Target ?? throw new InvalidOperationException("objet à placer non précisé"),
                    _pos, _rot, _rail, _req.Size, _view.Sheet),
            };
            LastError = "";
            C.Selection.Set(new[] { Placed.Id });
            if (!_req.IsOwn) Completed = true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            LastError = ex.Message;
        }
        C.Invalidate();
    }

    private Dimensions Own() => _req.Size ?? throw new InvalidOperationException("dimensions requises");

    public override void KeyDown(ToolKey key)
    {
        if (key == ToolKey.Rotate) { _rot = (Rotation90)(((int)_rot + 90) % 360); if (_hasPos) Update(); C.Invalidate(); return; }
        if (key == ToolKey.Escape) Cancel();
    }

    public override void Cancel() { _hasPos = false; _view = null; Completed = true; C.Invalidate(); }

    // ---------- accrochage ----------

    private void Update()
    {
        _rail = null;
        _view = null;
        _enclosure = null;
        CurrentSnap = null;
        foreach (var v in C.Doc.EntitiesOf(C.FolioId).OfType<LayoutView>().OrderBy(v => v.Id.Value))
        {
            if (v.Error() != null || C.Doc.Get<Enclosure>(v.EnclosureId) is not { } enc || enc.Error() != null) continue;
            double fw = v.Face == LayoutFace.Front ? enc.Width : enc.PlateWidth, fh = v.Face == LayoutFace.Front ? enc.Height : enc.PlateHeight;
            var a = LayoutProjector.ToPaper(v, new Point2(0, 0));
            var b = LayoutProjector.ToPaper(v, new Point2(fw, fh));
            if (!Rect2.FromPoints(a, b).Contains(_raw)) continue;
            _view = v; _enclosure = enc;
            break;
        }
        if (_view == null) return;

        var ctx = C.Layout?.Service.Context;
        (_w, _h) = Extent(ctx);
        var face = LayoutProjector.ToFace(_view, _raw);
        double n = _view.ScaleDenominator, tol = EdgeTolerancePaper * n;
        double left = face.X - (_w / 2), top = face.Y - (_h / 2);

        var others = new List<(LayoutItem Item, Rect2 Rect)>();
        if (ctx != null)
            foreach (var it in ctx.Items)
            {
                if (it.EnclosureId != _view.EnclosureId || it.Face != _view.Face || it.Sheet != _view.Sheet || it.Error() != null) continue;
                var size = LayoutSizes.Resolve(it, ctx);
                if (size.IsKnown) others.Add((it, LayoutSizes.Footprint(it, size)));
            }

        // 1. axe d'un rail survolé (appareils, borniers, automates seulement)
        if (!_req.IsOwn)
        {
            var railHit = others.Where(o => o.Item.Kind == LayoutItemKind.Rail && o.Rect.Inflate(tol).Contains(face))
                .OrderBy(o => AxisDistance(o, face)).ThenBy(o => o.Item.Id.Value).Cast<(LayoutItem Item, Rect2 Rect)?>().FirstOrDefault();
            if (railHit is { } rh)
            {
                bool horizontal = rh.Item.Rotation is Rotation90.R0 or Rotation90.R180;
                var r = rh.Rect;
                if (horizontal)
                {
                    top = r.Y + (r.Height / 2) - (_h / 2);
                    left = Along(left, _w, r.X, r.Right);
                }
                else
                {
                    left = r.X + (r.Width / 2) - (_w / 2);
                    top = Along(top, _h, r.Y, r.Bottom);
                }
                _rail = rh.Item.Id;
                _pos = new Point2(left, top);
                CurrentSnap = new SnapResult(new Point2(LayoutProjector.ToPaper(_view, new Point2(left + (_w / 2), top + (_h / 2))).X, LayoutProjector.ToPaper(_view, new Point2(left + (_w / 2), top + (_h / 2))).Y), SnapKind.Center);
                return;
            }
        }

        // 2. bords des éléments voisins, puis 3. grille de face
        var neighbours = others.Where(o => o.Item.Kind != LayoutItemKind.Rail || _req.IsOwn).Select(o => o.Rect).ToList();
        bool edge = false;
        double bestX = tol, bestY = tol, nx = double.NaN, ny = double.NaN;
        foreach (var o in neighbours)
        {
            foreach (var cx in new[] { o.Right, o.X, o.X - _w, o.Right - _w })
                if (Math.Abs(cx - left) <= bestX) { bestX = Math.Abs(cx - left); nx = cx; }
            foreach (var cy in new[] { o.Bottom, o.Y, o.Y - _h, o.Bottom - _h })
                if (Math.Abs(cy - top) <= bestY) { bestY = Math.Abs(cy - top); ny = cy; }
        }
        bool grid = C.Layout?.FaceGridEnabled != false;
        if (!double.IsNaN(nx)) { left = nx; edge = true; } else if (grid) left = Math.Round(left / FaceGrid) * FaceGrid;
        if (!double.IsNaN(ny)) { top = ny; edge = true; } else if (grid) top = Math.Round(top / FaceGrid) * FaceGrid;
        _pos = new Point2(left, top);
        CurrentSnap = new SnapResult(LayoutProjector.ToPaper(_view, _pos), edge ? SnapKind.Endpoint : grid ? SnapKind.Grid : SnapKind.None);
    }

    /// <summary>Position du coin le long du rail : bornée pour que l'emprise reste sur le rail (centrée si elle est plus longue), alignée sur la grille quand c'est possible.</summary>
    private static double Along(double start, double length, double railStart, double railEnd)
    {
        if (length >= railEnd - railStart) return railStart + (((railEnd - railStart) - length) / 2);
        double g = Math.Round(start / FaceGrid) * FaceGrid;
        if (g >= railStart && g + length <= railEnd) return g;
        return Math.Clamp(start, railStart, railEnd - length);
    }

    private static double AxisDistance((LayoutItem Item, Rect2 Rect) rail, Point2 p) =>
        rail.Item.Rotation is Rotation90.R0 or Rotation90.R180 ? Math.Abs(rail.Rect.Y + (rail.Rect.Height / 2) - p.Y) : Math.Abs(rail.Rect.X + (rail.Rect.Width / 2) - p.X);

    /// <summary>Largeur × hauteur de l'emprise (mm de face), rotation comprise ; marqueur de 20 mm si l'encombrement est inconnu.</summary>
    private (double W, double H) Extent(LayoutContext? ctx)
    {
        double w, h;
        if (_req.Size is { } s) (w, h) = (s.Width, s.Height);
        else if (ctx != null && _view != null && _req.Target is { } t)
        {
            var temp = new LayoutItem { Id = default, EnclosureId = _view.EnclosureId, Face = _view.Face, Kind = _req.Kind, Target = t };
            var size = LayoutSizes.Resolve(temp, ctx);
            (w, h) = size.IsKnown ? (size.Width, size.Height) : (UnknownMarker, UnknownMarker);
        }
        else (w, h) = (UnknownMarker, UnknownMarker);
        return _rot is Rotation90.R90 or Rotation90.R270 ? (h, w) : (w, h);
    }
}
