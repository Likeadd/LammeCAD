using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;

namespace LammeCAD.Application.Tools;

/// <summary>Ligne : clics successifs, chaque segment est une forme ; Échap ou clic droit termine. Maj = orthogonal.</summary>
public sealed class LineTool : Tool
{
    private Point2? _start;
    private Point2 _cur;

    public LineTool(ToolContext c) : base(c) { }
    public override string Id => "draw.line";
    public override string Name => "Ligne";

    public override void PointerDown(PointerInfo p)
    {
        var s = Snap(p).Point;
        if (_start == null) { _start = s; _cur = s; return; }
        var end = Ortho(_start.Value, s, p.Shift);
        if (end.Near(_start.Value)) return;
        Commit("Ligne", NewShape(ShapeKind.Line, new[] { _start.Value, end }));
        _start = end;
        _cur = end;
        C.Invalidate();
    }

    public override void PointerMove(PointerInfo p)
    {
        _cur = Ortho(_start ?? p.World, Snap(p).Point, p.Shift && _start != null);
        if (_start != null) C.Invalidate();
    }

    public override void Cancel() { _start = null; C.Invalidate(); }

    public override IReadOnlyList<PreviewShape> Preview =>
        _start == null ? Array.Empty<PreviewShape>() : new[] { new PreviewShape(ShapeKind.Line, ValueList.Of(_start.Value, _cur), Dashed: true) };
}

public sealed class RectTool : Tool
{
    private Point2? _a;
    private Point2 _cur;

    public RectTool(ToolContext c) : base(c) { }
    public override string Id => "draw.rect";
    public override string Name => "Rectangle";

    public override void PointerDown(PointerInfo p)
    {
        var s = Snap(p).Point;
        if (_a == null) { _a = s; _cur = s; return; }
        if (Math.Abs(s.X - _a.Value.X) < Point2.Tolerance || Math.Abs(s.Y - _a.Value.Y) < Point2.Tolerance) return;
        Commit("Rectangle", NewShape(ShapeKind.Rect, new[] { _a.Value, s }));
        _a = null;
        C.Invalidate();
    }

    public override void PointerMove(PointerInfo p) { _cur = Snap(p).Point; if (_a != null) C.Invalidate(); }
    public override void Cancel() { _a = null; C.Invalidate(); }

    public override IReadOnlyList<PreviewShape> Preview =>
        _a == null ? Array.Empty<PreviewShape>() : new[] { new PreviewShape(ShapeKind.Rect, ValueList.Of(_a.Value, _cur), Dashed: true) };
}

/// <summary>Cercle : centre puis point du rayon.</summary>
public sealed class CircleTool : Tool
{
    private Point2? _c;
    private Point2 _cur;

    public CircleTool(ToolContext c) : base(c) { }
    public override string Id => "draw.circle";
    public override string Name => "Cercle";

    public override void PointerDown(PointerInfo p)
    {
        var s = Snap(p).Point;
        if (_c == null) { _c = s; _cur = s; return; }
        double r = _c.Value.DistanceTo(s);
        if (r < Point2.Tolerance) return;
        Commit("Cercle", NewShape(ShapeKind.Circle, new[] { _c.Value }, radius: r));
        _c = null;
        C.Invalidate();
    }

    public override void PointerMove(PointerInfo p) { _cur = Snap(p).Point; if (_c != null) C.Invalidate(); }
    public override void Cancel() { _c = null; C.Invalidate(); }

    public override IReadOnlyList<PreviewShape> Preview =>
        _c == null ? Array.Empty<PreviewShape>()
            : new[] { new PreviewShape(ShapeKind.Circle, ValueList.Of(_c.Value), Radius: Math.Max(_c.Value.DistanceTo(_cur), 0.01), Dashed: true) };
}

/// <summary>Arc : centre, point de départ (rayon + angle initial), point d'arrivée. Le balayage s'accumule pendant le mouvement (arcs &gt; 180° possibles).</summary>
public sealed class ArcTool : Tool
{
    private Point2? _center;
    private Point2? _startPt;
    private double _startAngle, _sweep, _lastAngle, _radius;
    private Point2 _cur;

    public ArcTool(ToolContext c) : base(c) { }
    public override string Id => "draw.arc";
    public override string Name => "Arc";

    private static double AngleOf(Point2 c, Point2 p) => Math.Atan2(p.Y - c.Y, p.X - c.X) * 180 / Math.PI;

    public override void PointerDown(PointerInfo p)
    {
        var s = Snap(p).Point;
        if (_center == null) { _center = s; _cur = s; return; }
        if (_startPt == null)
        {
            _radius = _center.Value.DistanceTo(s);
            if (_radius < Point2.Tolerance) return;
            _startPt = s; _startAngle = _lastAngle = AngleOf(_center.Value, s); _sweep = 0; _cur = s;
            return;
        }
        if (Math.Abs(_sweep) < 0.5) return;
        Commit("Arc", NewShape(ShapeKind.Arc, new[] { _center.Value }, radius: _radius, start: _startAngle, sweep: _sweep));
        Cancel();
    }

    public override void PointerMove(PointerInfo p)
    {
        _cur = Snap(p).Point;
        if (_center != null && _startPt != null)
        {
            double a = AngleOf(_center.Value, _cur), d = a - _lastAngle;
            while (d > 180) d -= 360;
            while (d < -180) d += 360;
            _sweep = Math.Clamp(_sweep + d, -359.9, 359.9);
            _lastAngle = a;
        }
        if (_center != null) C.Invalidate();
    }

    public override void Cancel() { _center = null; _startPt = null; _sweep = 0; C.Invalidate(); }

    public override IReadOnlyList<PreviewShape> Preview
    {
        get
        {
            if (_center == null) return Array.Empty<PreviewShape>();
            if (_startPt == null) return new[] { new PreviewShape(ShapeKind.Line, ValueList.Of(_center.Value, _cur), Dashed: true) };
            var list = new List<PreviewShape> { new(ShapeKind.Line, ValueList.Of(_center.Value, _startPt.Value), Dashed: true) };
            if (Math.Abs(_sweep) >= 0.5) list.Add(new PreviewShape(ShapeKind.Arc, ValueList.Of(_center.Value), Radius: _radius, Start: _startAngle, Sweep: _sweep));
            return list;
        }
    }
}

/// <summary>Polyligne : clics, Entrée (ou <see cref="Finish"/>) valide, Échap annule. Maj = orthogonal.</summary>
public sealed class PolylineTool : Tool
{
    private readonly List<Point2> _pts = new();
    private Point2 _cur;

    public PolylineTool(ToolContext c) : base(c) { }
    public override string Id => "draw.polyline";
    public override string Name => "Polyligne";

    public override void PointerDown(PointerInfo p)
    {
        var s = Ortho(_pts.Count > 0 ? _pts[^1] : p.World, Snap(p).Point, p.Shift && _pts.Count > 0);
        if (_pts.Count > 0 && s.Near(_pts[^1])) { Finish(); return; }   // clic sur le dernier point = fin
        _pts.Add(s);
        _cur = s;
        C.Invalidate();
    }

    public override void PointerMove(PointerInfo p)
    {
        _cur = Ortho(_pts.Count > 0 ? _pts[^1] : p.World, Snap(p).Point, p.Shift && _pts.Count > 0);
        if (_pts.Count > 0) C.Invalidate();
    }

    public override void KeyDown(ToolKey key)
    {
        if (key == ToolKey.Enter) Finish(); else base.KeyDown(key);
    }

    public void Finish()
    {
        if (_pts.Count >= 2) Commit("Polyligne", NewShape(ShapeKind.Polyline, _pts.ToList()));
        Cancel();
    }

    public override void Cancel() { _pts.Clear(); C.Invalidate(); }

    public override IReadOnlyList<PreviewShape> Preview =>
        _pts.Count == 0 ? Array.Empty<PreviewShape>()
            : new[] { new PreviewShape(ShapeKind.Polyline, new ValueList<Point2>(_pts.Append(_cur)), Dashed: true) };
}

/// <summary>
/// Bus : tracé épais (polyligne, <see cref="Width"/> mm) qui représente un faisceau de conducteurs, avec son nom posé au premier point.
/// Graphique seulement : il ne relie aucun potentiel ; les conducteurs qui le quittent sont joints par des renvois de même label.
/// Clic par point, clic sur le dernier point ou Entrée pour finir ; une étape d'annulation (tracé + nom).
/// </summary>
public sealed class BusTool : Tool
{
    /// <summary>Épaisseur du bus (mm).</summary>
    public const double Width = 1.0;
    private readonly List<Point2> _pts = new();
    private Point2 _cur;

    public BusTool(ToolContext c) : base(c) { }
    public override string Id => "draw.bus";
    public override string Name => "Bus";

    public override void PointerDown(PointerInfo p)
    {
        var s = Ortho(_pts.Count > 0 ? _pts[^1] : p.World, Snap(p).Point, _pts.Count > 0);   // bus orthogonal
        if (_pts.Count > 0 && s.Near(_pts[^1])) { Finish(); return; }
        _pts.Add(s);
        _cur = s;
        C.Invalidate();
    }

    public override void PointerMove(PointerInfo p)
    {
        _cur = Ortho(_pts.Count > 0 ? _pts[^1] : p.World, Snap(p).Point, _pts.Count > 0);
        if (_pts.Count > 0) C.Invalidate();
    }

    public override void KeyDown(ToolKey key)
    {
        if (key == ToolKey.Enter) Finish(); else base.KeyDown(key);
    }

    public void Finish()
    {
        if (_pts.Count >= 2)
        {
            var shape = NewShape(ShapeKind.Polyline, _pts.ToList()) with { Stroke = C.Style.Stroke with { Width = Width } };
            var name = C.PromptText?.Invoke("")?.Trim();
            if (string.IsNullOrEmpty(name)) Commit("Bus", shape);
            else
            {
                var at = _pts[0];
                Commit("Bus", shape, new TextItem
                {
                    Id = EntityId.New(), FolioId = C.FolioId, ZOrder = C.NextZ(), Layer = C.CurrentLayer,
                    Position = new Point2(at.X, at.Y - (C.Style.TextHeight + Width)), Text = name, Height = C.Style.TextHeight, Color = C.Style.TextColor,
                });
            }
        }
        Cancel();
    }

    public override void Cancel() { _pts.Clear(); C.Invalidate(); }

    public override IReadOnlyList<PreviewShape> Preview =>
        _pts.Count == 0 ? Array.Empty<PreviewShape>()
            : new[] { new PreviewShape(ShapeKind.Polyline, new ValueList<Point2>(_pts.Append(_cur)), Dashed: true) };
}

/// <summary>Texte : un clic pose le texte saisi via <see cref="ToolContext.PromptText"/>.</summary>
public sealed class TextTool : Tool
{
    public TextTool(ToolContext c) : base(c) { }
    public override string Id => "draw.text";
    public override string Name => "Texte";

    public override void PointerDown(PointerInfo p)
    {
        var s = Snap(p, null, SnapFor.Text).Point;
        var text = C.PromptText?.Invoke("");
        if (string.IsNullOrWhiteSpace(text)) return;
        Commit("Texte", new TextItem
        {
            Id = EntityId.New(), FolioId = C.FolioId, ZOrder = C.NextZ(), Layer = C.CurrentLayer, Position = s, Text = text,
            Height = C.Style.TextHeight, Color = C.Style.TextColor,
        });
        C.Invalidate();
    }
}
