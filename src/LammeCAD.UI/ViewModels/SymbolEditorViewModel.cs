using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using LammeCAD.Application.Localization;
using LammeCAD.Application.SymbolEditing;
using LammeCAD.Domain;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Symbols;
using LammeCAD.Rendering;

namespace LammeCAD.UI.ViewModels;

public enum SymbolEditorTool { Select, Line, Polyline, Rect, Circle, Arc, Text, Pin, Origin }

/// <summary>Ligne de la liste des anomalies (clic = sélection de l'élément).</summary>
public sealed record SymbolIssueRow(SymbolIssue Issue)
{
    public string Severity => Text.Get(Issue.IsBlocking ? "symed.issue.error" : "symed.issue.warning");
    public string Message => Issue.Message;
    public bool IsBlocking => Issue.IsBlocking;
}

/// <summary>Propriété éditable de la primitive ou de la broche sélectionnée (texte saisi, analysé à l'application ; liste de choix facultative).</summary>
public sealed class SymbolPropertyRow : ObservableObject
{
    private readonly Func<string, bool> _apply;
    private string _value;

    public SymbolPropertyRow(string label, string value, Func<string, bool> apply, IReadOnlyList<string>? choices = null)
    {
        Label = label; _value = value; _apply = apply; Choices = choices;
    }

    public string Label { get; }
    public IReadOnlyList<string>? Choices { get; }

    /// <summary>Valeur affichée ; une saisie invalide est refusée (la valeur précédente est rétablie).</summary>
    public string Value
    {
        get => _value;
        set
        {
            if (value == _value) return;
            var old = _value;
            _value = value ?? "";
            if (!_apply(_value)) { _value = old; }
            OnPropertyChanged();
        }
    }
}

/// <summary>
/// Éditeur de symboles (spec 21) : outils de dessin, aimantation, sélection, propriétés, métadonnées, anomalies en direct et enregistrement.
/// La logique d'interaction est ici (testable sans fenêtre) ; la fenêtre ne fait que convertir les événements en coordonnées mm.
/// </summary>
public sealed class SymbolEditorViewModel : ObservableObject
{
    private readonly MainViewModel _main;
    private SymbolEditorTool _tool = SymbolEditorTool.Select;
    private double _snap = 1;
    private readonly List<Point2> _points = new();
    private Point2? _cursor;
    private Point2? _dragFrom;
    private Point2 _dragTo;
    private bool _dragging, _marquee;
    private string _status = "";
    private SymbolEditorContext _context;
    private bool _showPlacement = true;

    public SymbolEditorViewModel(MainViewModel main, SymbolEditorModel model, SymbolSaveTarget? target = null)
    {
        _target = target ?? new SymbolSaveTarget();
        _main = main ?? throw new ArgumentNullException(nameof(main));
        Model = model ?? throw new ArgumentNullException(nameof(model));
        _context = main.SymbolContext(model);
        Destinations = new[] { new SymbolBaseRef("", Text.Get("bases.dest.project")) }
            .Concat(main.UserBases.Where(b => b.IsAvailable).Select(b => new SymbolBaseRef(b.Id, b.Name))).ToList();
        if (!_target.ProjectOnly && Destinations.All(d => d.Id != _target.BaseId)) _target = _target with { BaseId = main.WorkingBase.Id };
        Model.Changed += OnModelChanged;
        Refresh();
    }

    private SymbolSaveTarget _target;

    /// <summary>Destinations d'enregistrement : ce projet seulement (identifiant vide), puis les bases de l'utilisateur.</summary>
    public IReadOnlyList<SymbolBaseRef> Destinations { get; }

    public SymbolBaseRef Destination
    {
        get => Destinations.First(d => d.Id == (_target.ProjectOnly ? "" : _target.BaseId));
        set
        {
            if (value == null || value == Destination) return;
            _target = _target with { ProjectOnly = value.Id.Length == 0, BaseId = value.Id.Length == 0 ? null : value.Id };
            OnPropertyChanged();
        }
    }

    /// <summary>Symboles identiques du projet que le nouveau dessin peut remplacer ; 0 : le dessin ne vient pas d'un symbole posé.</summary>
    public int SameOnFolios => _main.ReplacedBy(_target with { AllOccurrences = true }, "").Count;

    /// <summary>Remplacer toutes les occurrences du projet, et pas seulement le symbole sélectionné.</summary>
    public bool ReplaceAll
    {
        get => _target.AllOccurrences;
        set { if (value == _target.AllOccurrences) return; _target = _target with { AllOccurrences = value }; OnPropertyChanged(); }
    }

    public SymbolEditorModel Model { get; }
    internal MainViewModel Main => _main;
    public ObservableCollection<SymbolIssueRow> Issues { get; } = new();
    public ObservableCollection<SymbolPropertyRow> Properties { get; } = new();

    /// <summary>Redessin demandé (symbole, sélection, tracé en cours ou curseur modifié).</summary>
    public event Action? Redraw;

    public static IReadOnlyList<double> SnapChoices => SymbolEditorModel.SnapSteps;
    public static IReadOnlyList<SymbolStandard> Standards { get; } = Enum.GetValues<SymbolStandard>();
    public static IReadOnlyList<SymbolRole> Roles { get; } = Enum.GetValues<SymbolRole>();
    public static IReadOnlyList<PinType> PinTypes { get; } = Enum.GetValues<PinType>();

    public string Title => Text.Format("symed.window.title", Model.Symbol.Key) + (Model.IsDirty ? " *" : "");
    public string Status { get => _status; private set => SetProperty(ref _status, value); }
    public bool HasBlocking => Issues.Any(i => i.IsBlocking);
    public bool CanSave => !HasBlocking;

    public SymbolEditorTool Tool
    {
        get => _tool;
        set
        {
            if (!SetProperty(ref _tool, value)) return;
            _points.Clear();
            _dragging = _marquee = false;
            Status = Text.Get("symed.tool.hint." + value.ToString().ToLowerInvariant());
            Redraw?.Invoke();
        }
    }

    /// <summary>Pas d'aimantation (mm) parmi <see cref="SnapChoices"/> ; les broches restent à 5 mm.</summary>
    public double Snap
    {
        get => _snap;
        set { if (SymbolEditorModel.SnapSteps.Contains(value)) SetProperty(ref _snap, value); }
    }

    public bool ShowPlacement { get => _showPlacement; set { if (SetProperty(ref _showPlacement, value)) Redraw?.Invoke(); } }

    // ---------- métadonnées ----------

    public string Key { get => Model.Symbol.Key; set => Meta(s => s with { Key = (value ?? "").Trim() }); }
    public string NameFr { get => Model.Symbol.Name; set => Meta(s => s with { Name = value ?? "" }); }
    public string NameEn { get => Attr(SymbolEditorRules.NameEnAttribute); set => Meta(s => WithAttr(s, SymbolEditorRules.NameEnAttribute, value)); }
    public string Category { get => Model.Symbol.Category; set => Meta(s => s with { Category = value ?? "" }); }
    public SymbolStandard Standard { get => Model.Symbol.Standard; set => Meta(s => s with { Standard = value }); }
    public SymbolRole Role { get => Model.Symbol.Role; set => Meta(s => s with { Role = value }); }
    public string FunctionLetter { get => Model.Symbol.FunctionLetter; set => Meta(s => s with { FunctionLetter = (value ?? "").Trim().ToUpperInvariant() }); }
    public string Family { get => Attr(SymbolEditorRules.FamilyAttribute); set => Meta(s => WithAttr(s, SymbolEditorRules.FamilyAttribute, value)); }
    public string Associated { get => Attr(SymbolEditorRules.AssociatedAttribute); set => Meta(s => WithAttr(s, SymbolEditorRules.AssociatedAttribute, value)); }
    public string Keywords
    {
        get => string.Join(", ", Model.Symbol.Keywords);
        set => Meta(s => s with { Keywords = (value ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToValueList() });
    }
    public string SourceKey => Attr(SymbolEditorRules.SourceKeyAttribute);

    /// <summary>Position imposée du repère (« x;y », point bas-droite, repère local) ; vide = automatique ; texte illisible : refusé (valeur inchangée).</summary>
    public string TagTextPosition
    {
        get => Attr(DrawPlacement.TagTextKey);
        set
        {
            var v = (value ?? "").Trim();
            if (v.Length == 0) { Meta(s => WithAttr(s, DrawPlacement.TagTextKey, null)); return; }
            if (DrawPlacement.TextPoint(ValueMap.Empty.With("p", v), "p") is { } p) Meta(s => WithAttr(s, DrawPlacement.TagTextKey, DrawPlacement.TextPointText(p)));
            else OnPropertyChanged();
        }
    }

    private string Attr(string name) => Model.Symbol.Attributes.TryGetValue(name, out var v) ? v : "";

    private static SymbolDefinition WithAttr(SymbolDefinition s, string name, string? value) =>
        s with { Attributes = string.IsNullOrWhiteSpace(value) ? s.Attributes.Without(name) : s.Attributes.With(name, value.Trim()) };

    private void Meta(Func<SymbolDefinition, SymbolDefinition> change)
    {
        var next = change(Model.Symbol);
        if (next != Model.Symbol) Model.SetMetadata(_ => next);
    }

    // ---------- état ----------

    private void OnModelChanged() => Refresh();

    private void Refresh()
    {
        Issues.Clear();
        foreach (var i in SymbolEditorRules.Check(Model.Symbol, _context)) Issues.Add(new SymbolIssueRow(i));
        RebuildProperties();
        foreach (var n in new[] { nameof(Title), nameof(HasBlocking), nameof(CanSave), nameof(Key), nameof(NameFr), nameof(NameEn), nameof(Category), nameof(Standard),
                     nameof(Role), nameof(FunctionLetter), nameof(Family), nameof(Associated), nameof(Keywords), nameof(SourceKey) })
            OnPropertyChanged(n);
        Redraw?.Invoke();
    }

    /// <summary>Clic sur une anomalie : sélectionne l'élément concerné.</summary>
    public void FocusIssue(SymbolIssueRow? row)
    {
        if (row?.Issue.Item is { } item) Model.Select(new[] { item });
    }

    /// <summary>Scène à dessiner (symbole, sélection, anomalies, tracé en cours, aperçu du déplacement).</summary>
    public SymbolEditorScene Scene()
    {
        var symbol = Model.Symbol;
        if (_dragging && _dragFrom is { } from)
        {
            var probe = new SymbolEditorModel(symbol);
            probe.Select(Model.Selection);
            probe.MoveSelection(DragDelta(from, _dragTo));
            symbol = probe.Symbol;
        }
        return new SymbolEditorScene(symbol)
        {
            Selection = Model.Selection,
            Flagged = Issues.Where(i => i.IsBlocking && i.Issue.Item != null).Select(i => i.Issue.Item!.Value).ToList(),
            Ghost = Ghost(),
            GhostPin = _tool == SymbolEditorTool.Pin ? _cursor : null,
            Cursor = _tool == SymbolEditorTool.Select ? null : _cursor,
            Marquee = _marquee && _dragFrom is { } a ? Rect2.FromPoints(a, _dragTo) : null,
            ShowPlacement = _showPlacement,
        };
    }

    private Vector2 DragDelta(Point2 from, Point2 to)
    {
        double step = Model.EffectiveStep(_snap);
        return new Vector2(SymbolEditorModel.Snap(to.X - from.X, step), SymbolEditorModel.Snap(to.Y - from.Y, step));
    }

    // ---------- pointeur (coordonnées mm du symbole) ----------

    private Point2 Snapped(Point2 p) => _tool is SymbolEditorTool.Pin or SymbolEditorTool.Origin ? SymbolEditorModel.SnapPin(p) : SymbolEditorModel.Snap(p, _snap);

    public void PointerMove(Point2 world)
    {
        _cursor = Snapped(world);
        if (_dragFrom != null) _dragTo = world;
        Redraw?.Invoke();
    }

    /// <param name="world">Point sous le pointeur (mm).</param>
    /// <param name="shift">Maj : ajoute/retire de la sélection.</param>
    /// <param name="tolerance">Tolérance de sélection (mm, dépend du zoom).</param>
    public void PointerDown(Point2 world, bool shift, double tolerance = 1)
    {
        var p = Snapped(world);
        _cursor = p;
        switch (_tool)
        {
            case SymbolEditorTool.Select:
                var hit = Model.HitTest(world, tolerance);
                if (hit is { } h)
                {
                    if (shift) Model.Toggle(h);
                    else if (!Model.Selection.Contains(h)) Model.Select(new[] { h });
                    _dragFrom = world; _dragTo = world; _dragging = Model.Selection.Count > 0; _marquee = false;
                }
                else
                {
                    if (!shift) Model.ClearSelection();
                    _dragFrom = world; _dragTo = world; _marquee = true; _dragging = false;
                }
                break;
            case SymbolEditorTool.Line:
                if (_points.Count == 0) _points.Add(p);
                else { Add(new SymbolPrimitive { Kind = PrimitiveKind.Line, Points = ValueList.Of(_points[0], p) }); _points.Clear(); }
                break;
            case SymbolEditorTool.Polyline:
                if (_points.Count == 0 || !_points[^1].Near(p, 1e-9)) _points.Add(p);
                break;
            case SymbolEditorTool.Rect:
                if (_points.Count == 0) _points.Add(p);
                else { Add(new SymbolPrimitive { Kind = PrimitiveKind.Rect, Points = ValueList.Of(_points[0], p) }); _points.Clear(); }
                break;
            case SymbolEditorTool.Circle:
                if (_points.Count == 0) _points.Add(p);
                else
                {
                    var r = _points[0].DistanceTo(p);
                    if (r > 0) Add(new SymbolPrimitive { Kind = PrimitiveKind.Circle, Points = ValueList.Of(_points[0]), Radius = Math.Round(r, 3) });
                    _points.Clear();
                }
                break;
            case SymbolEditorTool.Arc:
                if (_points.Count < 2) { if (_points.Count == 0 || _points[0].DistanceTo(p) > 0) _points.Add(p); }
                else
                {
                    if (ArcFrom(_points[0], _points[1], p) is { } arc) Add(arc);
                    _points.Clear();
                }
                break;
            case SymbolEditorTool.Text:
                Add(new SymbolPrimitive { Kind = PrimitiveKind.Text, Points = ValueList.Of(p), Text = Text.Get("symed.text.default"), TextHeight = 2.5 });
                Tool = SymbolEditorTool.Select;
                break;
            case SymbolEditorTool.Pin:
                Model.AddPin(new ConnectionPoint { Id = "", Position = p, Type = PinType.Any });
                break;
            case SymbolEditorTool.Origin:
                Model.SetInsertionPoint(p);
                Tool = SymbolEditorTool.Select;
                break;
        }
        Redraw?.Invoke();
    }

    public void PointerUp(Point2 world)
    {
        if (_tool == SymbolEditorTool.Select && _dragFrom is { } from)
        {
            if (_dragging) Model.MoveSelection(DragDelta(from, world));
            else if (_marquee)
            {
                var area = Rect2.FromPoints(from, world);
                if (area.Width > 0.2 || area.Height > 0.2) Model.Select(Model.ItemsIn(area), add: true);
            }
        }
        _dragFrom = null;
        _dragging = _marquee = false;
        Redraw?.Invoke();
    }

    /// <summary>Double-clic ou Entrée : termine la polyligne en cours.</summary>
    public void Finish()
    {
        if (_tool == SymbolEditorTool.Polyline && _points.Count >= 2)
            Add(new SymbolPrimitive { Kind = PrimitiveKind.Polyline, Points = _points.ToValueList() });
        _points.Clear();
        Redraw?.Invoke();
    }

    private void Add(SymbolPrimitive p) => Model.AddPrimitive(p);

    /// <summary>Arc de centre <paramref name="c"/>, rayon et départ donnés par <paramref name="a"/>, fin en direction de <paramref name="b"/> (sens horaire à l'écran).</summary>
    internal static SymbolPrimitive? ArcFrom(Point2 c, Point2 a, Point2 b)
    {
        var r = c.DistanceTo(a);
        if (r <= 0 || c.DistanceTo(b) <= 0) return null;
        double start = Deg(Math.Atan2(a.Y - c.Y, a.X - c.X));
        double end = Deg(Math.Atan2(b.Y - c.Y, b.X - c.X));
        double sweep = ((end - start) % 360 + 360) % 360;
        if (sweep < 1e-6) sweep = 360;
        return new SymbolPrimitive { Kind = PrimitiveKind.Arc, Points = ValueList.Of(c), Radius = Math.Round(r, 3), Start = Math.Round(start, 3), Sweep = Math.Round(sweep, 3) };
    }

    private static double Deg(double rad) => ((rad * 180 / Math.PI) % 360 + 360) % 360;

    private SymbolPrimitive? Ghost()
    {
        if (_cursor is not { } cur || _points.Count == 0) return null;
        return _tool switch
        {
            SymbolEditorTool.Line => new SymbolPrimitive { Kind = PrimitiveKind.Line, Points = ValueList.Of(_points[0], cur) },
            SymbolEditorTool.Polyline => new SymbolPrimitive { Kind = PrimitiveKind.Polyline, Points = _points.Append(cur).ToValueList() },
            SymbolEditorTool.Rect => new SymbolPrimitive { Kind = PrimitiveKind.Rect, Points = ValueList.Of(_points[0], cur) },
            SymbolEditorTool.Circle when _points[0].DistanceTo(cur) > 0 => new SymbolPrimitive { Kind = PrimitiveKind.Circle, Points = ValueList.Of(_points[0]), Radius = _points[0].DistanceTo(cur) },
            SymbolEditorTool.Arc when _points.Count == 1 => new SymbolPrimitive { Kind = PrimitiveKind.Line, Points = ValueList.Of(_points[0], cur) },
            SymbolEditorTool.Arc => ArcFrom(_points[0], _points[1], cur),
            _ => null,
        };
    }

    // ---------- commandes de l'éditeur ----------

    /// <summary>Exécute une action de <see cref="SymbolEditorShortcuts"/> ; faux si inconnue.</summary>
    public bool Execute(string action)
    {
        switch (action)
        {
            case "edit.undo": Model.Undo(); break;
            case "edit.redo": Model.Redo(); break;
            case "edit.copy": Model.Copy(); break;
            case "edit.cut": Model.Cut(); break;
            case "edit.paste": Model.Paste(); break;
            case "edit.select.all": Model.SelectAll(); break;
            case "edit.delete": Model.DeleteSelection(); break;
            case "edit.rotate": Model.RotateSelection(); break;
            case "edit.mirror": Model.MirrorSelection(); break;
            case "draw.select":
                if (_points.Count > 0) { _points.Clear(); Redraw?.Invoke(); }
                else Tool = SymbolEditorTool.Select;
                break;
            case "file.save": Save(); break;
            default: return false;
        }
        return true;
    }

    /// <summary>Enregistre dans la bibliothèque utilisateur ; refus (anomalies, occurrences) affiché dans <see cref="Status"/> et signalé.</summary>
    public bool Save(bool confirmed = false)
    {
        var err = _main.SaveUserSymbol(Model, confirmed, _target);
        if (err != null)
        {
            Status = err;
            _main.Ui.Warn(err);
            return false;
        }
        _context = _main.SymbolContext(Model);
        Status = Text.Format("symed.save.done", Model.Symbol.Key);
        Refresh();
        return true;
    }

    // ---------- propriétés de la sélection ----------

    private static string F(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

    internal static bool TryNumber(string s, out double v) =>
        double.TryParse((s ?? "").Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out v) && double.IsFinite(v) && Math.Abs(v) <= 1000;

    private static string YesNo(bool b) => Text.Get(b ? "symed.yes" : "symed.no");

    private void RebuildProperties()
    {
        Properties.Clear();
        if (Model.Selection.Count != 1) return;
        var r = Model.Selection[0];
        if (r.Kind == SymbolItemKind.Pin)
        {
            int i = r.Index;
            var c = Model.Symbol.ConnectionPoints[i];
            void Pin(Func<ConnectionPoint, ConnectionPoint> f) => Model.ReplacePin(i, f(Model.Symbol.ConnectionPoints[i]));
            Properties.Add(new SymbolPropertyRow(Text.Get("symed.prop.pin.id"), c.Id, v =>
            {
                if (v.Trim().Length == 0) return false;
                // la position imposée du numéro suit la borne renommée
                var key = DrawPlacement.PinTextPrefix + c.Id;
                Pin(x => x with { Id = v.Trim() });
                if (Model.Symbol.Attributes.TryGetValue(key, out var pos))
                    Meta(s => s with { Attributes = s.Attributes.Without(key).With(DrawPlacement.PinTextPrefix + v.Trim(), pos) });
                return true;
            }));
            Properties.Add(new SymbolPropertyRow(Text.Get("symed.prop.pin.label"), c.Label, v => { Pin(x => x with { Label = v.Trim() }); return true; }));
            Properties.Add(new SymbolPropertyRow(Text.Get("symed.prop.pin.textpos"), Attr(DrawPlacement.PinTextPrefix + c.Id), v =>
            {
                var key = DrawPlacement.PinTextPrefix + c.Id;
                if (v.Trim().Length == 0) { Meta(s => WithAttr(s, key, null)); return true; }
                if (DrawPlacement.TextPoint(ValueMap.Empty.With("p", v), "p") is not { } p) return false;
                Meta(s => WithAttr(s, key, DrawPlacement.TextPointText(p)));
                return true;
            }));
            Properties.Add(Num("symed.prop.x", c.Position.X, v => Pin(x => x with { Position = new Point2(v, x.Position.Y) })));
            Properties.Add(Num("symed.prop.y", c.Position.Y, v => Pin(x => x with { Position = new Point2(x.Position.X, v) })));
            Properties.Add(new SymbolPropertyRow(Text.Get("symed.prop.pin.type"), c.Type.ToString(), v =>
            {
                if (!Enum.TryParse<PinType>(v, true, out var t)) return false;
                Pin(x => x with { Type = t });
                return true;
            }, PinTypes.Select(t => t.ToString()).ToList()));
            return;
        }
        int k = r.Index;
        var p = Model.Symbol.Primitives[k];
        void Set(Func<SymbolPrimitive, SymbolPrimitive> f) => Model.ReplacePrimitive(k, f(Model.Symbol.Primitives[k]));
        void Point(int idx, bool x, double v) => Set(q => q with { Points = q.Points.SetItem(idx, x ? new Point2(v, q.Points[idx].Y) : new Point2(q.Points[idx].X, v)) });
        Properties.Add(new SymbolPropertyRow(Text.Get("symed.prop.kind"), Text.Get("symed.kind." + p.Kind.ToString().ToLowerInvariant()), _ => false));
        switch (p.Kind)
        {
            case PrimitiveKind.Line or PrimitiveKind.Rect when p.Points.Count == 2:
                Properties.Add(Num("symed.prop.x1", p.Points[0].X, v => Point(0, true, v)));
                Properties.Add(Num("symed.prop.y1", p.Points[0].Y, v => Point(0, false, v)));
                Properties.Add(Num("symed.prop.x2", p.Points[1].X, v => Point(1, true, v)));
                Properties.Add(Num("symed.prop.y2", p.Points[1].Y, v => Point(1, false, v)));
                break;
            case PrimitiveKind.Polyline:
                Properties.Add(new SymbolPropertyRow(Text.Get("symed.prop.points"), string.Join("; ", p.Points.Select(q => F(q.X) + " " + F(q.Y))), v =>
                {
                    var pts = new List<Point2>();
                    foreach (var part in v.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    {
                        var xy = part.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                        if (xy.Length != 2 || !TryNumber(xy[0], out var x) || !TryNumber(xy[1], out var y)) return false;
                        pts.Add(new Point2(x, y));
                    }
                    if (pts.Count < 2) return false;
                    Set(q => q with { Points = pts.ToValueList() });
                    return true;
                }));
                break;
            case PrimitiveKind.Circle or PrimitiveKind.Arc when p.Points.Count == 1:
                Properties.Add(Num("symed.prop.cx", p.Points[0].X, v => Point(0, true, v)));
                Properties.Add(Num("symed.prop.cy", p.Points[0].Y, v => Point(0, false, v)));
                Properties.Add(Num("symed.prop.r", p.Radius, v => Set(q => q with { Radius = v }), positive: true));
                if (p.Kind == PrimitiveKind.Arc)
                {
                    Properties.Add(Num("symed.prop.start", p.Start, v => Set(q => q with { Start = v })));
                    Properties.Add(Num("symed.prop.sweep", p.Sweep, v => Set(q => q with { Sweep = v }), nonZero: true));
                }
                break;
            case PrimitiveKind.Text when p.Points.Count == 1:
                Properties.Add(Num("symed.prop.x", p.Points[0].X, v => Point(0, true, v)));
                Properties.Add(Num("symed.prop.y", p.Points[0].Y, v => Point(0, false, v)));
                Properties.Add(new SymbolPropertyRow(Text.Get("symed.prop.text"), p.Text ?? "", v => { if (v.Trim().Length == 0) return false; Set(q => q with { Text = v }); return true; }));
                Properties.Add(Num("symed.prop.height", p.TextHeight, v => Set(q => q with { TextHeight = v }), positive: true));
                break;
        }
        if (p.Kind is PrimitiveKind.Rect or PrimitiveKind.Circle or PrimitiveKind.Polyline)
            Properties.Add(new SymbolPropertyRow(Text.Get("symed.prop.filled"), YesNo(p.Filled), v => { Set(q => q with { Filled = v == YesNo(true) }); return true; },
                new[] { YesNo(true), YesNo(false) }));
        if (p.Kind != PrimitiveKind.Text)
            Properties.Add(Num("symed.prop.width", p.StrokeWidth, v => Set(q => q with { StrokeWidth = v }), allowZero: true));
    }

    private static SymbolPropertyRow Num(string key, double value, Action<double> apply, bool positive = false, bool nonZero = false, bool allowZero = false) =>
        new(Text.Get(key), F(value), s =>
        {
            if (!TryNumber(s, out var v)) return false;
            if (positive && v <= 0) return false;
            if (nonZero && v == 0) return false;
            if (allowZero && v < 0) return false;
            apply(v);
            return true;
        });
}
