using System.Globalization;
using VoltCAD.Domain.Entities;
using VoltCAD.Domain.Geometry;
using VoltCAD.Domain.Layers;
using VoltCAD.Domain.Projects;
using VoltCAD.Domain.Terminals;

namespace VoltCAD.Domain.Exchange.Dxf;

public enum DxfPlacement { Fit, Scale }

public enum DxfLayerMode { Keep, Prefix, Single }

/// <summary>
/// Options d'import. <see cref="TargetFolio"/> nul = nouveau folio (<see cref="FolioKind.Other"/>, nommé <see cref="FolioName"/>).
/// <see cref="Scale"/> : multiplicateur appliqué APRÈS la conversion d'unités ($INSUNITS ou <see cref="UnitlessMillimeters"/>), mode <see cref="DxfPlacement.Scale"/> ;
/// <see cref="Origin"/> : point du folio où tombe (0, 0) DXF (axe Y retourné).
/// </summary>
public sealed record DxfImportOptions(EntityId? TargetFolio, DxfPlacement Placement = DxfPlacement.Fit, double Scale = 1, Point2 Origin = default,
    double UnitlessMillimeters = 1, DxfLayerMode Layers = DxfLayerMode.Keep, string SingleLayer = "DXF", string Prefix = "DXF-")
{
    /// <summary>Nom du nouveau folio (le service y met le nom du fichier assaini).</summary>
    public string FolioName { get; init; } = "DXF";
}

/// <summary>Plan pur d'import (aucune écriture) : <see cref="Revision"/> = révision du document au calcul (plan périmé si elle change). Refusé = <see cref="Added"/> vide.</summary>
public sealed record DxfImportPlan(ValueList<Entity> Added, ValueList<string> Refusals, ValueList<string> Warnings, ValueMap IgnoredCounts, int ShapeCount, int TextCount, int NewLayerCount, Rect2 BoundsMm)
{
    public long Revision { get; init; }

    public bool IsRefused => Refusals.Count > 0;

    /// <summary>Millimètres par unité DXF détectés ($INSUNITS ou valeur sans unité).</summary>
    public double UnitMillimeters { get; init; } = 1;

    /// <summary>Folio qui reçoit les entités ; <see cref="NewFolio"/> : il est créé par ce plan (premier élément de <see cref="Added"/>).</summary>
    public EntityId FolioId { get; init; }

    public bool NewFolio { get; init; }
}

/// <summary>
/// Planificateur d'import DXF (spec P15 § 5.3), PUR : modèle lu + document → entités à ajouter. Ne crée que des <see cref="GraphicShape"/>, des <see cref="TextItem"/>,
/// au plus un <see cref="Folio"/> et des <see cref="LayerDefinition"/> (I20) ; jamais de fil, de symbole ni de composant. Identifiants dérivés de la graine.
/// Un calque existant n'est jamais modifié ; calques réservés (<c>VC_</c>, <c>gen.</c>) jamais ciblés.
/// </summary>
public static class DxfImportPlanner
{
    private const double Tolerance = 0.05, MinTextHeight = 0.5, MaxTextHeight = 100, MinWidth = 0.05, MaxWidth = 2, DefaultWidth = 0.25, MaxScale = 1e6;
    private const int MaxSegmentsPerBulge = 64, SegmentsPerTurn = 72;

    // ---------- transformation affine : x' = A x + C y + E ; y' = B x + D y + F ----------

    private readonly record struct Aff(double A, double B, double C, double D, double E, double F)
    {
        public static readonly Aff Identity = new(1, 0, 0, 1, 0, 0);
        public static readonly Aff MirrorX = new(-1, 0, 0, 1, 0, 0);
        public double Det => (A * D) - (B * C);
        public (double X, double Y) Apply(double x, double y) => ((A * x) + (C * y) + E, (B * x) + (D * y) + F);
        public (double X, double Y) Linear(double x, double y) => ((A * x) + (C * y), (B * x) + (D * y));
        public double Col1 => Math.Sqrt((A * A) + (B * B));
        public double Col2 => Math.Sqrt((C * C) + (D * D));

        /// <summary>Similitude (rotation + échelle uniforme, éventuellement miroir) : cercles et arcs restent des cercles et des arcs.</summary>
        public bool IsSimilarity
        {
            get
            {
                double k1 = Col1, k2 = Col2;
                if (!(k1 > 0) || !(k2 > 0)) return false;
                return Math.Abs(k1 - k2) <= 1e-9 * Math.Max(k1, k2) && Math.Abs((A * C) + (B * D)) <= 1e-9 * k1 * k2;
            }
        }

        /// <summary>Applique <paramref name="c"/> d'abord, puis <paramref name="p"/>.</summary>
        public static Aff Mul(Aff p, Aff c) => new(
            (p.A * c.A) + (p.C * c.B), (p.B * c.A) + (p.D * c.B),
            (p.A * c.C) + (p.C * c.D), (p.B * c.C) + (p.D * c.D),
            (p.A * c.E) + (p.C * c.F) + p.E, (p.B * c.E) + (p.D * c.F) + p.F);

        public static Aff Rotation(double deg)
        {
            double r = deg * Math.PI / 180, c = Math.Cos(r), s = Math.Sin(r);
            return new Aff(c, s, -s, c, 0, 0);
        }

        public static Aff Translation(double x, double y) => new(1, 0, 0, 1, x, y);

        public static Aff Scaling(double x, double y) => new(x, 0, 0, y, 0, 0);
    }

    private readonly record struct Style(string Layer, int Aci, uint? True, string LineType, int Weight);

    private abstract record Prim(Style S);

    private sealed record PLine(Style S, double X1, double Y1, double X2, double Y2) : Prim(S);

    private sealed record PPoly(Style S, List<(double X, double Y, double Bulge)> V, bool Closed) : Prim(S);

    private sealed record PCircle(Style S, double X, double Y, double R) : Prim(S);

    /// <summary>Arc antihoraire (repère Y vers le haut) de <paramref name="Start"/> sur <paramref name="Sweep"/> ∈ (0, 360[ degrés.</summary>
    private sealed record PArc(Style S, double X, double Y, double R, double Start, double Sweep) : Prim(S);

    private sealed record PText(Style S, double X, double Y, double Angle, double Height, TextAnchor Anchor, string Text) : Prim(S);

    private sealed class Target
    {
        public string Name = "";
        public bool Exists;
        public DxfLayer? Source;
        public int Count;
    }

    private sealed class Ctx
    {
        public readonly List<Prim> Prims = new();
        public readonly Dictionary<string, long> Ignored = new(StringComparer.Ordinal);
        public readonly List<string> Warnings = new();
    }

    public static DxfImportPlan Plan(DxfModel model, IReadOnlyList<Entity> document, DxfImportOptions o, Guid seed)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(o);
        var refusals = new List<string>();
        var warnings = new List<string>(model.Warnings);
        var ctx = new Ctx();
        var plan = Build(model, document, o, seed, refusals, warnings, ctx);
        return refusals.Count > 0
            ? new DxfImportPlan(ValueList<Entity>.Empty, refusals.ToValueList(), warnings.ToValueList(), IgnoredMap(ctx.Ignored), 0, 0, 0, Rect2.Empty)
            : plan;
    }

    private static DxfImportPlan Build(DxfModel model, IReadOnlyList<Entity> document, DxfImportOptions o, Guid seed, List<string> refusals, List<string> warnings, Ctx ctx)
    {
        // ----- options -----
        if (!double.IsFinite(o.Scale) || o.Scale <= 0 || o.Scale > MaxScale) refusals.Add($"échelle invalide : {o.Scale.ToString(CultureInfo.InvariantCulture)} (0 < échelle ≤ {MaxScale:0e0})");
        if (!double.IsFinite(o.UnitlessMillimeters) || o.UnitlessMillimeters <= 0 || o.UnitlessMillimeters > MaxScale) refusals.Add($"unité par défaut invalide : {o.UnitlessMillimeters.ToString(CultureInfo.InvariantCulture)}");
        if (!double.IsFinite(o.Origin.X) || !double.IsFinite(o.Origin.Y) || Math.Abs(o.Origin.X) > DxfLimits.MaxCoordinate || Math.Abs(o.Origin.Y) > DxfLimits.MaxCoordinate) refusals.Add("origine invalide");
        if (!Enum.IsDefined(o.Placement) || !Enum.IsDefined(o.Layers)) refusals.Add("option de placement ou de calques inconnue");
        if (o.Prefix == null || o.SingleLayer == null) refusals.Add("préfixe ou calque unique non renseigné");
        else if (o.Layers == DxfLayerMode.Single && LayerTable.CheckName(o.SingleLayer) is { } badSingle) refusals.Add($"calque unique refusé : {badSingle}");
        if (refusals.Count > 0) return null!;
        if (DxfExpansion.Check(model) is { } expansion) { refusals.Add(expansion); return null!; }

        var seedId = new EntityId(seed);

        // ----- folio cible -----
        var folios = document.OfType<Folio>().ToList();
        Folio folio;
        bool newFolio = o.TargetFolio == null;
        if (!newFolio)
        {
            folio = folios.FirstOrDefault(f => f.Id == o.TargetFolio!.Value)!;
            if (folio == null) { refusals.Add("folio cible introuvable"); return null!; }
        }
        else
        {
            var name = DxfStrings.Name(o.FolioName ?? "", 64);
            folio = ProjectDefaults.NewFolio(document.OfType<ProjectInfo>().FirstOrDefault(), DerivedId.Of(seedId, "folio"), name.Length > 0 ? name : "DXF", folios.Count == 0 ? 1 : folios.Max(f => f.Number) + 1) with { Kind = FolioKind.Other };
        }

        // ----- unités -----
        double unit;
        switch (model.InsUnits)
        {
            case 1: unit = 25.4; break;
            case 2: unit = 304.8; break;
            case 4: unit = 1; break;
            case 5: unit = 10; break;
            case 6: unit = 1000; break;
            default:
                unit = o.UnitlessMillimeters;
                warnings.Add(model.InsUnits is null or 0
                    ? $"unités du dessin non renseignées : 1 unité DXF = {DxfStrings.Invariant(unit)} mm"
                    : $"unités $INSUNITS = {model.InsUnits} non prises en charge : 1 unité DXF = {DxfStrings.Invariant(unit)} mm");
                break;
        }

        // ----- développement (unités DXF, repère Y vers le haut) -----
        Walk(model, model.Entities, Aff.Identity, null, 1, ctx);
        long colorIgnored = 0;

        // ----- calques -----
        var table = LayerTable.Build(document);
        var bySource = new Dictionary<string, Target>(StringComparer.OrdinalIgnoreCase);
        var byTarget = new Dictionary<string, Target>(StringComparer.OrdinalIgnoreCase);
        var order = new List<Target>();
        int fallback = 0;
        var merges = new List<string>();
        Target MapLayer(string source, DxfLayer? def)
        {
            if (bySource.TryGetValue(source, out var hit))
            {
                if (def != null && hit.Source != null && !ReferenceEquals(def, hit.Source) && !string.Equals(def.Name, hit.Source.Name, StringComparison.Ordinal))
                    merges.Add($"calques DXF « {DxfStrings.Name(hit.Source.Name, 40)} » et « {DxfStrings.Name(def.Name, 40)} » fusionnés sur « {hit.Name} »");
                return hit;
            }
            string name = TargetName(source, o, ref fallback);
            if (byTarget.TryGetValue(name, out var t))
            {
                if (def != null && t.Source != null && !string.Equals(def.Name, t.Source.Name, StringComparison.Ordinal))
                    merges.Add($"calques DXF « {DxfStrings.Name(t.Source.Name, 40)} » et « {DxfStrings.Name(def.Name, 40)} » fusionnés sur « {t.Name} »");
                if (t.Source == null && def != null && !t.Exists) t.Source = def;
            }
            else
            {
                bool exists = table.Contains(name);
                t = new Target { Name = exists ? table.Get(name).Name : name, Exists = exists, Source = def };
                byTarget[name] = t;
                order.Add(t);
            }
            bySource[source] = t;
            return t;
        }
        foreach (var l in model.Layers) MapLayer(l.Name, o.Layers == DxfLayerMode.Single ? null : l);
        foreach (var p in ctx.Prims) MapLayer(p.S.Layer, null);
        warnings.AddRange(merges.Take(10));
        if (merges.Count > 10) warnings.Add($"… et {merges.Count - 10} autre(s) fusion(s) de calques");

        // ----- placement -----
        double fw = folio.Width, fh = folio.Height;
        var bounds = new Bounds();
        foreach (var p in ctx.Prims) Extend(p, bounds);
        if (ctx.Prims.Count == 0 || bounds.Empty)
        {
            refusals.Add("aucune entité importable dans ce fichier");
            return null!;
        }
        double s, ex, fy;
        if (o.Placement == DxfPlacement.Scale)
        {
            s = unit * o.Scale; ex = o.Origin.X; fy = o.Origin.Y;
        }
        else
        {
            double m = FolioFrame.InnerMargin, iw = Math.Max(1, fw - (2 * m)), ih = Math.Max(1, fh - (2 * m));
            double bw = bounds.MaxX - bounds.MinX, bh = bounds.MaxY - bounds.MinY;
            double sw = bw > 1e-12 ? iw / bw : double.PositiveInfinity, sh = bh > 1e-12 ? ih / bh : double.PositiveInfinity;
            s = Math.Min(sw, sh);
            if (double.IsInfinity(s)) s = unit;   // un point : unité détectée
            double bcx = (bounds.MinX + bounds.MaxX) / 2, bcy = (bounds.MinY + bounds.MaxY) / 2;
            ex = (fw / 2) - (s * bcx);
            fy = (fh / 2) + (s * bcy);
        }
        if (!(s > 0) || !double.IsFinite(s) || !double.IsFinite(ex) || !double.IsFinite(fy)) { refusals.Add("placement impossible (échelle ou position non finie)"); return null!; }
        var F = new Aff(s, 0, 0, -s, ex, fy);

        // ----- production des entités (mm) -----
        var shapes = new List<(Prim P, GraphicShape? Shape, TextItem? Text, Target L)>();
        var produced = new List<FolioEntity>();
        int zBase = newFolio ? 0 : document.OfType<FolioEntity>().Where(e => e.FolioId == folio.Id).Select(e => e.ZOrder).DefaultIfEmpty(-1).Max() + 1;
        int k = 0, clamped = 0, outside = 0;
        double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
        bool overflow = false;
        void Track(double x, double y)
        {
            if (!double.IsFinite(x) || !double.IsFinite(y) || Math.Abs(x) > DxfLimits.MaxCoordinate || Math.Abs(y) > DxfLimits.MaxCoordinate) overflow = true;
            minX = Math.Min(minX, x); minY = Math.Min(minY, y); maxX = Math.Max(maxX, x); maxY = Math.Max(maxY, y);
        }
        bool Outside(double x, double y) => x < 0 || y < 0 || x > fw || y > fh;
        void Degenerate(string type) => ctx.Ignored[type] = ctx.Ignored.GetValueOrDefault(type) + 1;

        foreach (var p in ctx.Prims)
        {
            var target = bySource[p.S.Layer];
            uint col = ColorOf(p.S, ref colorIgnored);
            var stroke = new Stroke(WidthOf(p.S), col, DashOf(p.S.LineType));
            var id = DerivedId.Of(seedId, "e/" + k.ToString(CultureInfo.InvariantCulture));
            switch (p)
            {
                case PLine l:
                    {
                        var a = F.Apply(l.X1, l.Y1); var b = F.Apply(l.X2, l.Y2);
                        Track(a.X, a.Y); Track(b.X, b.Y);
                        if (Outside(a.X, a.Y) || Outside(b.X, b.Y)) outside++;
                        produced.Add(new GraphicShape { Id = id, FolioId = folio.Id, Layer = target.Name, ZOrder = zBase + k, Kind = ShapeKind.Line, Points = ValueList.Of(new Point2(a.X, a.Y), new Point2(b.X, b.Y)), Stroke = stroke });
                        target.Count++; k++;
                        break;
                    }
                case PPoly poly:
                    {
                        var pts = Tessellate(poly, F, s);
                        if (pts.Count < 2) { Degenerate("POLYLINE"); break; }
                        bool any = false;
                        foreach (var pt in pts) { Track(pt.X, pt.Y); any |= Outside(pt.X, pt.Y); }
                        if (any) outside++;
                        produced.Add(new GraphicShape { Id = id, FolioId = folio.Id, Layer = target.Name, ZOrder = zBase + k, Kind = ShapeKind.Polyline, Points = pts.Select(q => new Point2(q.X, q.Y)).ToValueList(), Stroke = stroke });
                        target.Count++; k++;
                        break;
                    }
                case PCircle c:
                    {
                        var m = F.Apply(c.X, c.Y); double r = c.R * s;
                        if (!(r > 0)) { Degenerate("CIRCLE"); break; }
                        Track(m.X - r, m.Y - r); Track(m.X + r, m.Y + r);
                        if (Outside(m.X - r, m.Y - r) || Outside(m.X + r, m.Y + r)) outside++;
                        produced.Add(new GraphicShape { Id = id, FolioId = folio.Id, Layer = target.Name, ZOrder = zBase + k, Kind = ShapeKind.Circle, Points = ValueList.Of(new Point2(m.X, m.Y)), Radius = r, Stroke = stroke });
                        target.Count++; k++;
                        break;
                    }
                case PArc a:
                    {
                        double r = a.R * s;
                        if (!(r > 0)) { Degenerate("ARC"); break; }
                        var (cx, cy, start, sweep) = MapArc(F, a.X, a.Y, a.Start, a.Sweep);
                        Track(cx - r, cy - r); Track(cx + r, cy + r);
                        if (Outside(cx - r, cy - r) || Outside(cx + r, cy + r)) outside++;
                        produced.Add(new GraphicShape { Id = id, FolioId = folio.Id, Layer = target.Name, ZOrder = zBase + k, Kind = ShapeKind.Arc, Points = ValueList.Of(new Point2(cx, cy)), Radius = r, StartAngle = Norm360(start), SweepAngle = sweep, Stroke = stroke });
                        target.Count++; k++;
                        break;
                    }
                case PText t:
                    {
                        var pos = F.Apply(t.X, t.Y);
                        var dir = F.Linear(Math.Cos(t.Angle * Math.PI / 180), Math.Sin(t.Angle * Math.PI / 180));
                        double angle = Norm360(Math.Atan2(dir.Y, dir.X) * 180 / Math.PI);
                        double h = t.Height * s / DxfLimits.CapHeightRatio;
                        double hc = Math.Clamp(double.IsFinite(h) ? h : MinTextHeight, MinTextHeight, MaxTextHeight);
                        if (hc != h) clamped++;
                        Track(pos.X, pos.Y);
                        if (Outside(pos.X, pos.Y)) outside++;
                        produced.Add(new TextItem { Id = id, FolioId = folio.Id, Layer = target.Name, ZOrder = zBase + k, Position = new Point2(pos.X, pos.Y), Text = t.Text, Height = hc, Angle = angle, Anchor = t.Anchor, Color = col });
                        target.Count++; k++;
                        break;
                    }
            }
        }
        if (overflow) { refusals.Add($"des coordonnées dépassent {DxfLimits.MaxCoordinate:0e0} mm après placement : réduisez l'échelle ou utilisez « ajuster à la feuille »"); return null!; }
        if (produced.Count == 0) { refusals.Add("aucune entité importable dans ce fichier"); return null!; }
        if (produced.Count > DxfLimits.MaxEntities) { refusals.Add($"plus de {DxfLimits.MaxEntities} entités à produire : fichier refusé en entier"); return null!; }
        if (clamped > 0) warnings.Add($"hauteur de texte bornée à [{DxfStrings.Invariant(MinTextHeight)} ; {DxfStrings.Invariant(MaxTextHeight)}] mm pour {clamped} texte(s)");
        if (outside > 0) warnings.Add($"{outside} entité(s) importée(s) hors de la feuille");

        // ----- calques à définir -----
        var taken = new HashSet<EntityId>(document.Select(e => e.Id));
        var defs = new List<LayerDefinition>();
        var newTargets = order.Where(t => !t.Exists && t.Count > 0).ToList();
        if (table.All.Count + newTargets.Count > LayerTable.MaxLayers) { refusals.Add($"plus de {LayerTable.MaxLayers} calques après import : fichier refusé en entier"); return null!; }
        foreach (var t in newTargets.OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase).ThenBy(t => t.Name, StringComparer.Ordinal))
        {
            if (t.Source == null) continue;   // calque implicite (nom utilisé sans définition)
            uint? color = null;
            if (t.Source.TrueColor != null) color = t.Source.TrueColor;
            else if (DxfColors.TryAci(t.Source.Color, out var argb)) color = argb;
            else if (Math.Abs((long)t.Source.Color) >= 10) colorIgnored++;
            defs.Add(new LayerDefinition { Id = DerivedId.Of(seedId, "layer/" + t.Name.ToLowerInvariant()), Name = t.Name, Visible = !(t.Source.Color < 0 || (t.Source.Flags & 1) != 0), Locked = false, Color = color });
        }

        var added = new List<Entity>();
        if (newFolio) added.Add(folio);
        added.AddRange(defs);
        added.AddRange(produced);
        foreach (var e in added) if (!taken.Add(e.Id)) { refusals.Add("collision d'identifiant : relancez l'aperçu"); return null!; }

        if (colorIgnored > 0) ctx.Ignored["COLOR"] = colorIgnored;
        return new DxfImportPlan(added.ToValueList(), ValueList<string>.Empty, warnings.ToValueList(), IgnoredMap(ctx.Ignored),
            produced.Count(e => e is GraphicShape), produced.Count(e => e is TextItem), defs.Count,
            new Rect2(minX, minY, maxX - minX, maxY - minY))
        { UnitMillimeters = unit, FolioId = folio.Id, NewFolio = newFolio };
    }

    private static ValueMap IgnoredMap(Dictionary<string, long> d) =>
        new(d.Where(kv => kv.Value > 0).Select(kv => new KeyValuePair<string, string>(kv.Key, Math.Min(kv.Value, int.MaxValue).ToString(CultureInfo.InvariantCulture))));

    // ---------- calques ----------

    private static string TargetName(string source, DxfImportOptions o, ref int fallback)
    {
        var n = DxfStrings.Name(source, LayerTable.MaxName);
        if (o.Layers == DxfLayerMode.Single) return o.SingleLayer;
        if (o.Layers == DxfLayerMode.Prefix) n = DxfStrings.Name(DxfStrings.Name(o.Prefix, LayerTable.MaxName) + n, LayerTable.MaxName);
        else if (n == LayerTable.Default) return n;
        if (n.StartsWith(LayerTable.ReservedPrefix, StringComparison.OrdinalIgnoreCase) || n.StartsWith(VoltCAD.Domain.Reports.GeneratedContent.LayerPrefix, StringComparison.OrdinalIgnoreCase))
            n = DxfStrings.Name("DXF-" + n, LayerTable.MaxName);
        if (LayerTable.CheckName(n) is not null) n = "DXF-" + (++fallback).ToString(CultureInfo.InvariantCulture);
        return n;
    }

    // ---------- style ----------

    private static Style Resolve(DxfEntity e, Style? parent)
    {
        string layer = e.Layer == "0" && parent != null ? parent.Value.Layer : e.Layer;
        int aci; uint? tc = null;
        if (e.TrueColor != null) { aci = 256; tc = e.TrueColor; }
        else if (e.Color == 0) { aci = parent?.Aci ?? 256; tc = parent?.True; }
        else aci = e.Color;
        string lt = e.LineType.Equals("BYBLOCK", StringComparison.OrdinalIgnoreCase) ? parent?.LineType ?? "" : e.LineType.Equals("BYLAYER", StringComparison.OrdinalIgnoreCase) ? "" : e.LineType;
        int w = e.Weight == -2 ? parent?.Weight ?? -1 : e.Weight;
        return new Style(layer, aci, tc, lt, w);
    }

    private static double WidthOf(Style s) => s.Weight >= 0 ? Math.Clamp(s.Weight / 100.0, MinWidth, MaxWidth) : DefaultWidth;

    private static uint ColorOf(Style s, ref long ignored)
    {
        if (s.True != null) return s.True.Value;
        if (s.Aci is 256 or 0 or 7) return DxfColors.Black;
        if (DxfColors.TryAci(s.Aci, out var argb)) return argb;
        if (s.Aci >= 10) ignored++;
        return DxfColors.Black;
    }

    private static DashStyle DashOf(string name)
    {
        var u = name.ToUpperInvariant();
        if (u.Contains("CENTER", StringComparison.Ordinal) || u.Contains("DASHDOT", StringComparison.Ordinal)) return DashStyle.DashDot;
        if (u.Contains("DASH", StringComparison.Ordinal) || u.Contains("HIDDEN", StringComparison.Ordinal)) return DashStyle.Dash;
        if (u.Contains("DOT", StringComparison.Ordinal)) return DashStyle.Dot;
        return DashStyle.Solid;
    }

    private static double Norm360(double deg)
    {
        double r = Math.Round(deg % 360, 9);
        if (r < 0) r += 360;
        return r >= 360 ? 0 : r + 0.0;
    }

    // ---------- développement ----------

    private static void AddIgnored(Ctx ctx, IReadOnlyDictionary<string, int> counts, long mult)
    {
        foreach (var (k, v) in counts) AddIgnored(ctx, k, v * mult);
    }

    private static void AddIgnored(Ctx ctx, string key, long n) => ctx.Ignored[key] = Math.Min(int.MaxValue, ctx.Ignored.GetValueOrDefault(key) + n);

    private static void Walk(DxfModel model, IReadOnlyList<DxfEntity> entities, Aff m, Style? parent, long mult, Ctx ctx)
    {
        if (parent == null) AddIgnored(ctx, model.Ignored, 1);
        foreach (var e in entities)
        {
            var st = Resolve(e, parent);
            var mo = e.FlipX ? Aff.Mul(m, Aff.MirrorX) : m;   // repère objet (extrusion -Z)
            switch (e)
            {
                case DxfLine l:
                    {
                        var a = m.Apply(l.A.X, l.A.Y); var b = m.Apply(l.B.X, l.B.Y);
                        ctx.Prims.Add(new PLine(st, a.X, a.Y, b.X, b.Y));
                        break;
                    }
                case DxfPolyline pl:
                    {
                        bool sim = mo.IsSimilarity, flip = mo.Det < 0;
                        var v = new List<(double X, double Y, double Bulge)>(pl.Vertices.Count);
                        var pts = pl.Vertices;
                        if (sim)
                        {
                            foreach (var q in pts) { var t = mo.Apply(q.P.X, q.P.Y); v.Add((t.X, t.Y, flip ? -q.Bulge : q.Bulge)); }
                        }
                        else
                        {
                            for (int i = 0; i < pts.Count; i++)
                            {
                                var a = pts[i]; var b = pts[(i + 1) % pts.Count];
                                var t = mo.Apply(a.P.X, a.P.Y); v.Add((t.X, t.Y, 0));
                                if (a.Bulge != 0 && (i + 1 < pts.Count || pl.Closed))
                                    foreach (var inner in BulgePoints(a.P.X, a.P.Y, b.P.X, b.P.Y, a.Bulge, Math.Min(MaxSegmentsPerBulge, SegmentsPerTurn)))
                                    { var u = mo.Apply(inner.X, inner.Y); v.Add((u.X, u.Y, 0)); }
                            }
                        }
                        ctx.Prims.Add(new PPoly(st, v, pl.Closed));
                        break;
                    }
                case DxfCircle c:
                    {
                        if (!(c.R > 0)) { AddIgnored(ctx, "CIRCLE", 1); break; }
                        if (mo.IsSimilarity) { var t = mo.Apply(c.C.X, c.C.Y); ctx.Prims.Add(new PCircle(st, t.X, t.Y, c.R * mo.Col1)); }
                        else ctx.Prims.Add(new PPoly(st, Sample(mo, c.C.X, c.C.Y, c.R, 0, 360, SegmentsPerTurn), true));
                        break;
                    }
                case DxfArc a:
                    {
                        if (!(a.R > 0)) { AddIgnored(ctx, "ARC", 1); break; }
                        double sweep = (((a.EndDeg - a.StartDeg) % 360) + 360) % 360;
                        bool full = sweep < 1e-9;
                        if (full) sweep = 360;
                        if (mo.IsSimilarity)
                        {
                            if (full) { var t = mo.Apply(a.C.X, a.C.Y); ctx.Prims.Add(new PCircle(st, t.X, t.Y, a.R * mo.Col1)); }
                            else
                            {
                                var (cx, cy, st0, sw) = MapArc(mo, a.C.X, a.C.Y, a.StartDeg, sweep);
                                ctx.Prims.Add(new PArc(st, cx, cy, a.R * mo.Col1, st0, sw));
                            }
                        }
                        else ctx.Prims.Add(new PPoly(st, Sample(mo, a.C.X, a.C.Y, a.R, a.StartDeg, sweep, Math.Max(1, (int)Math.Ceiling(SegmentsPerTurn * sweep / 360))), false));
                        break;
                    }
                case DxfEllipse el:
                    {
                        double mj = Math.Sqrt((el.Major.X * el.Major.X) + (el.Major.Y * el.Major.Y));
                        if (!(mj > 0) || !(el.Ratio > 0) || el.Ratio > 1) { AddIgnored(ctx, "ELLIPSE", 1); break; }
                        double sweep = el.EndRad - el.StartRad;
                        sweep = ((sweep % (2 * Math.PI)) + (2 * Math.PI)) % (2 * Math.PI);
                        if (sweep < 1e-12) sweep = 2 * Math.PI;
                        int n = Math.Max(1, (int)Math.Ceiling(SegmentsPerTurn * sweep / (2 * Math.PI)));
                        double minx = -el.Major.Y * el.Ratio, miny = el.Major.X * el.Ratio;
                        var v = new List<(double X, double Y, double Bulge)>(n + 1);
                        for (int i = 0; i <= n; i++)
                        {
                            double t = el.StartRad + (sweep * i / n), ct = Math.Cos(t), stt = Math.Sin(t);
                            var p = m.Apply(el.C.X + (ct * el.Major.X) + (stt * minx), el.C.Y + (ct * el.Major.Y) + (stt * miny));
                            v.Add((p.X, p.Y, 0));
                        }
                        ctx.Prims.Add(new PPoly(st, v, false));
                        break;
                    }
                case DxfText t:
                    AddText(ctx, st, mo, t);
                    break;
                case DxfMText mt:
                    {
                        double r = mt.RotationDeg * Math.PI / 180;
                        var anchor = MTextAnchor(mt.Attachment);
                        for (int i = 0; i < mt.Paragraphs.Count; i++)
                        {
                            if (mt.Paragraphs[i].Length == 0) continue;
                            double off = i * 1.5 * mt.Height;
                            var p = m.Apply(mt.P.X + (off * Math.Sin(r)), mt.P.Y - (off * Math.Cos(r)));
                            ctx.Prims.Add(MakeText(st, m, p.X, p.Y, mt.RotationDeg, mt.Height, anchor, mt.Paragraphs[i]));
                        }
                        break;
                    }
                case DxfInsert ins:
                    {
                        foreach (var at in ins.Attributes) AddText(ctx, Resolve(at, parent), at.FlipX ? Aff.Mul(m, Aff.MirrorX) : m, at);
                        if (!model.Blocks.TryGetValue(ins.Block, out var block)) { AddIgnored(ctx, "INSERT", mult); break; }
                        long cols = Math.Max(1, ins.Columns), rows = Math.Max(1, ins.Rows);
                        long cells = cols * rows;
                        AddIgnored(ctx, block.Ignored, Math.Min(cells * mult, int.MaxValue));
                        for (int j = 0; j < rows; j++)
                            for (int i = 0; i < cols; i++)
                            {
                                var cell = Aff.Mul(mo, Aff.Mul(Aff.Translation(ins.P.X, ins.P.Y), Aff.Mul(Aff.Rotation(ins.RotationDeg),
                                    Aff.Mul(Aff.Translation(i * ins.ColumnSpacing, j * ins.RowSpacing), Aff.Mul(Aff.Scaling(ins.ScaleX, ins.ScaleY), Aff.Translation(-block.Base.X, -block.Base.Y))))));
                                Walk2(model, block, cell, st, Math.Min(cells * mult, int.MaxValue), ctx);
                            }
                        break;
                    }
            }
        }
    }

    private static void Walk2(DxfModel model, DxfBlock block, Aff m, Style parent, long mult, Ctx ctx) => Walk(model, block.Entities, m, parent, mult, ctx);

    private static void AddText(Ctx ctx, Style st, Aff mo, DxfText t)
    {
        if (t.Text.Length == 0) return;
        var p = mo.Apply(t.P.X, t.P.Y);
        ctx.Prims.Add(MakeText(st, mo, p.X, p.Y, t.RotationDeg, t.Height, TextAnchorOf(t.HAlign, t.VAlign), t.Text));
    }

    private static PText MakeText(Style st, Aff m, double x, double y, double rotDeg, double height, TextAnchor anchor, string text)
    {
        var d = m.Linear(Math.Cos(rotDeg * Math.PI / 180), Math.Sin(rotDeg * Math.PI / 180));
        double angle = (d.X == 0 && d.Y == 0) ? rotDeg : Math.Atan2(d.Y, d.X) * 180 / Math.PI;
        return new PText(st, x, y, angle, height * m.Col2, anchor, text);
    }

    private static TextAnchor TextAnchorOf(int h, int v)
    {
        int hh = h switch { 1 or 4 => 1, 2 => 2, _ => 0 };
        int vv = h == 4 ? 2 : v switch { 2 => 2, 3 => 3, _ => 1 };
        return (vv, hh) switch
        {
            (1, 0) => TextAnchor.BottomLeft, (1, 1) => TextAnchor.BottomCenter, (1, _) => TextAnchor.BottomRight,
            (2, 0) => TextAnchor.MiddleLeft, (2, 1) => TextAnchor.Center, (2, _) => TextAnchor.MiddleRight,
            (_, 0) => TextAnchor.TopLeft, (_, 1) => TextAnchor.TopCenter, _ => TextAnchor.TopRight,
        };
    }

    private static TextAnchor MTextAnchor(int a) => a switch
    {
        1 => TextAnchor.TopLeft, 2 => TextAnchor.TopCenter, 3 => TextAnchor.TopRight,
        4 => TextAnchor.MiddleLeft, 5 => TextAnchor.Center, 6 => TextAnchor.MiddleRight,
        7 => TextAnchor.BottomLeft, 8 => TextAnchor.BottomCenter, 9 => TextAnchor.BottomRight,
        _ => TextAnchor.TopLeft,
    };

    /// <summary>Points d'un arc échantillonné (repère local) puis transformés ; <paramref name="n"/> segments.</summary>
    private static List<(double X, double Y, double Bulge)> Sample(Aff m, double cx, double cy, double r, double startDeg, double sweepDeg, int n)
    {
        var v = new List<(double X, double Y, double Bulge)>(n + 1);
        for (int i = 0; i <= n; i++)
        {
            double a = (startDeg + (sweepDeg * i / n)) * Math.PI / 180;
            var p = m.Apply(cx + (r * Math.Cos(a)), cy + (r * Math.Sin(a)));
            v.Add((p.X, p.Y, 0));
        }
        return v;
    }

    /// <summary>
    /// Arc antihoraire (centre, début, ouverture &gt; 0 en degrés) transformé par une similitude : nouveau centre et nouveau début (l'ouverture est conservée ;
    /// un miroir inverse le sens, l'arc est alors repris à partir de son autre extrémité).
    /// </summary>
    private static (double Cx, double Cy, double Start, double Sweep) MapArc(Aff m, double cx, double cy, double startDeg, double sweepDeg)
    {
        var c = m.Apply(cx, cy);
        double a0 = startDeg * Math.PI / 180;
        // direction du point de départ par la partie linéaire (le rayon n'a pas d'effet sur l'angle)
        var d = m.Linear(Math.Cos(a0), Math.Sin(a0));
        double ang = Math.Atan2(d.Y, d.X) * 180 / Math.PI;
        return (c.X, c.Y, m.Det < 0 ? ang - sweepDeg : ang, sweepDeg);
    }

    // ---------- renflements ----------

    /// <summary>Points intermédiaires (extrémités exclues) de l'arc de renflement <paramref name="bulge"/> entre deux sommets, en <paramref name="n"/> segments.</summary>
    private static IEnumerable<(double X, double Y)> BulgePoints(double x0, double y0, double x1, double y1, double bulge, int n)
    {
        if (!Bulge(x0, y0, x1, y1, bulge, out double cx, out double cy, out double r, out double a0, out double theta)) yield break;
        for (int i = 1; i < n; i++)
        {
            double a = a0 + (theta * i / n);
            yield return (cx + (r * Math.Cos(a)), cy + (r * Math.Sin(a)));
        }
    }

    private static bool Bulge(double x0, double y0, double x1, double y1, double bulge, out double cx, out double cy, out double r, out double a0, out double theta)
    {
        cx = cy = r = a0 = theta = 0;
        double dx = x1 - x0, dy = y1 - y0, d = Math.Sqrt((dx * dx) + (dy * dy));
        if (!(d > 1e-12) || bulge == 0 || !double.IsFinite(bulge)) return false;
        theta = 4 * Math.Atan(bulge);
        r = d / (2 * Math.Abs(Math.Sin(theta / 2)));
        double k = (1 - (bulge * bulge)) / (2 * bulge) * (d / 2);
        cx = ((x0 + x1) / 2) - (dy / d * k);
        cy = ((y0 + y1) / 2) + (dx / d * k);
        a0 = Math.Atan2(y0 - cy, x0 - cx);
        return double.IsFinite(cx) && double.IsFinite(cy) && double.IsFinite(r);
    }

    /// <summary>Points d'une polyligne en mm (renflements échantillonnés à ≤ 0,05 mm d'écart, ≤ 64 segments par renflement ; fermée : premier point répété).</summary>
    private static List<(double X, double Y)> Tessellate(PPoly poly, Aff f, double s)
    {
        var v = poly.V;
        var outPts = new List<(double X, double Y)>(v.Count + 1);
        int count = poly.Closed ? v.Count : v.Count - 1;
        for (int i = 0; i < v.Count; i++)
        {
            outPts.Add(f.Apply(v[i].X, v[i].Y));
            if (i >= count) continue;
            var a = v[i]; var b = v[(i + 1) % v.Count];
            if (a.Bulge == 0) continue;
            if (!Bulge(a.X, a.Y, b.X, b.Y, a.Bulge, out _, out _, out double r, out _, out double theta)) continue;
            double rmm = r * s;
            double step = rmm > Tolerance ? 2 * Math.Acos(1 - (Tolerance / rmm)) : Math.PI;
            int n = (int)Math.Clamp(Math.Ceiling(Math.Abs(theta) / Math.Max(step, 1e-6)), 1, MaxSegmentsPerBulge);
            foreach (var q in BulgePoints(a.X, a.Y, b.X, b.Y, a.Bulge, n)) outPts.Add(f.Apply(q.X, q.Y));
        }
        if (poly.Closed && v.Count > 0) outPts.Add(f.Apply(v[0].X, v[0].Y));
        return outPts;
    }

    // ---------- emprise (unités DXF) ----------

    private sealed class Bounds
    {
        public double MinX = double.MaxValue, MinY = double.MaxValue, MaxX = double.MinValue, MaxY = double.MinValue;
        public bool Empty => MinX > MaxX;
        public void Add(double x, double y) { MinX = Math.Min(MinX, x); MinY = Math.Min(MinY, y); MaxX = Math.Max(MaxX, x); MaxY = Math.Max(MaxY, y); }
    }

    private static void Extend(Prim p, Bounds b)
    {
        switch (p)
        {
            case PLine l: b.Add(l.X1, l.Y1); b.Add(l.X2, l.Y2); break;
            case PCircle c: b.Add(c.X - c.R, c.Y - c.R); b.Add(c.X + c.R, c.Y + c.R); break;
            case PArc a:
                {
                    double a0 = a.Start * Math.PI / 180, sw = a.Sweep * Math.PI / 180;
                    ArcExtent(b, a.X, a.Y, a.R, a0, sw);
                    break;
                }
            case PText t: b.Add(t.X, t.Y); break;
            case PPoly poly:
                {
                    var v = poly.V;
                    int count = poly.Closed ? v.Count : v.Count - 1;
                    for (int i = 0; i < v.Count; i++)
                    {
                        b.Add(v[i].X, v[i].Y);
                        if (i < count && v[i].Bulge != 0)
                        {
                            var n = v[(i + 1) % v.Count];
                            if (Bulge(v[i].X, v[i].Y, n.X, n.Y, v[i].Bulge, out double cx, out double cy, out double r, out double a0, out double theta)) ArcExtent(b, cx, cy, r, a0, theta);
                        }
                    }
                    break;
                }
        }
    }

    private static void ArcExtent(Bounds b, double cx, double cy, double r, double a0, double sweep)
    {
        b.Add(cx + (r * Math.Cos(a0)), cy + (r * Math.Sin(a0)));
        b.Add(cx + (r * Math.Cos(a0 + sweep)), cy + (r * Math.Sin(a0 + sweep)));
        for (int q = 0; q < 4; q++)
        {
            double t = (q * Math.PI / 2) - a0;
            double u = sweep >= 0 ? Mod(t) : Mod(-t);
            if (u <= Math.Abs(sweep)) b.Add(cx + (r * Math.Cos(q * Math.PI / 2)), cy + (r * Math.Sin(q * Math.PI / 2)));
        }
    }

    private static double Mod(double a) => ((a % (2 * Math.PI)) + (2 * Math.PI)) % (2 * Math.PI);
}
