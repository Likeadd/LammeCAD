using SkiaSharp;
using LammeCAD.Application;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Layout;
using LammeCAD.Application.Scene;
using LammeCAD.Application.Tools;
using LammeCAD.Application.Variants;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.CrossRef;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Layers;
using LammeCAD.Domain.Layout;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Symbols;
using LammeCAD.Domain.Verification;
using LammeCAD.Application.Verification;

namespace LammeCAD.Rendering;

/// <summary>Palette de rendu (thème clair ou sombre).</summary>
public sealed record Theme(SKColor Background, SKColor Paper, SKColor Ink, SKColor Wire, SKColor Grid, SKColor Accent, SKColor Pin, SKColor Muted)
{
    public static Theme Light { get; } = new(new SKColor(0xE6, 0xE6, 0xE6), SKColors.White, SKColors.Black, new SKColor(0x1F, 0x2F, 0xBF), new SKColor(0x9A, 0xA6, 0xB2), new SKColor(0x00, 0x78, 0xD7), new SKColor(0xE6, 0x1E, 0x1E), new SKColor(0x66, 0x66, 0x66));
    /// <summary>Folio sombre : encre claire neutre (traits et textes des symboles), jamais de couleur vive par défaut.</summary>
    public static Theme Dark { get; } = new(new SKColor(0x1A, 0x1A, 0x1A), new SKColor(0x0B, 0x0B, 0x0B), new SKColor(0xE8, 0xE8, 0xE8), new SKColor(0x5A, 0x86, 0xFF), new SKColor(0x33, 0x44, 0x66), new SKColor(0xFF, 0xB0, 0x00), new SKColor(0xFF, 0x52, 0x52), new SKColor(0x99, 0x99, 0x99));
}

public sealed class RenderOptions
{
    public Theme Theme { get; set; } = Theme.Light;
    /// <summary>
    /// Pixels physiques par pixel logique (mise à l'échelle Windows : 1 à 100 %, 1,5 à 150 %…). Les épaisseurs minimales, la taille des points
    /// de grille et leur pas minimal à l'écran sont exprimés en pixels logiques : même aspect sur un écran standard et un écran haute densité.
    /// </summary>
    public double DeviceScale { get => _deviceScale; set => _deviceScale = double.IsFinite(value) ? Math.Clamp(value, 1, 4) : 1; }
    private double _deviceScale = 1;
    public bool ShowGrid { get; set; } = true;
    /// <summary>Grille en points au lieu du quadrillage.</summary>
    public bool GridDots { get; set; }
    /// <summary>Une ligne principale toutes les <c>GridMajorEvery</c> lignes (2 à 10).</summary>
    public int GridMajorEvery { get; set; } = SceneRenderer.MajorEvery;
    /// <summary>Intensité de la grille (1 = normale).</summary>
    public double GridIntensity { get; set; } = 1;
    /// <summary>Règles graduées haut/gauche (mm du folio), dessinées par <see cref="SceneRenderer.RenderRulers"/> hors cache de contenu.</summary>
    public bool ShowRulers { get; set; }
    public bool ShowPinLabels { get; set; } = true;
    /// <summary>Éléments absents de la variante active : non dessinés (aperçus et images) au lieu d'être atténués (édition, hors clé du cache raster).</summary>
    public bool HideAbsent { get; set; }
    /// <summary>Repère complet du composant à côté du symbole.</summary>
    public bool ShowTags { get; set; } = true;
    /// <summary>Numéro des fils au milieu de leur plus long segment.</summary>
    public bool ShowWireNumbers { get; set; } = true;
    /// <summary>Renvois croisés : contacts sous la bobine, bobine à côté du contact, emplacements opposés des renvois de potentiel.</summary>
    public bool ShowCrossRefs { get; set; } = true;
    /// <summary>Points de jonction (disque plein) à chaque jonction du résultat de potentiels.</summary>
    public bool ShowJunctions { get; set; } = true;
    /// <summary>Petite croix fine (1 px, couleur de broche du thème) sur chaque broche signalée non connectée ; faux : aucun marqueur.</summary>
    public bool ShowUnconnectedPins { get; set; } = true;
    /// <summary>Dernier résultat du moteur de potentiels (nul : ni jonctions ni broches marquées).</summary>
    public PotentialResult? Potentials { get; set; }
    /// <summary>Derniers renvois croisés (nul : aucun renvoi affiché).</summary>
    public CrossReferences? CrossRefs { get; set; }
    /// <summary>Service d'implantation : fournit le contexte et les anomalies des vues d'armoire (nul : aucune vue dessinée).</summary>
    public LayoutService? Layout { get; set; }
    /// <summary>
    /// État de vue « Tracer un fil » (<c>wire.trace</c>, spec P12 § 7) : membres du potentiel surlignés dans le calque d'interaction, jamais
    /// dans le contenu en cache ni dans le document (nul : aucun tracé).
    /// </summary>
    public TraceHighlight? Trace { get; set; }
    /// <summary>
    /// Pastilles d'anomalies de la vérification en continu (fil non raccordé, repère en double, borne surchargée…) : calque d'interaction
    /// seulement, jamais dans le contenu en cache, l'impression ni l'export (nul : aucune pastille).
    /// </summary>
    public IssueMarkers? Markers { get; set; }
    /// <summary>État du mode Simulation (potentiels sous tension, charges alimentées, organes actionnés) : calque d'interaction seulement, jamais persisté ni imprimé (nul : hors simulation).</summary>
    public SimulationHighlight? Simulation { get; set; }
}

/// <summary>Surbrillance de la simulation : fils sous tension, symboles alimentés ou actionnés, fils en court-circuit.</summary>
public sealed record SimulationHighlight(IReadOnlySet<EntityId> LiveWires, IReadOnlySet<EntityId> Powered, IReadOnlySet<EntityId> Actuated, IReadOnlySet<EntityId> ShortWires)
{
    public static SKColor Live { get; } = new(0xE5, 0x39, 0x35);
    public static SKColor PoweredColor { get; } = new(0x2E, 0x9E, 0x44);
    public static SKColor ActuatedColor { get; } = new(0xF5, 0x9E, 0x0B);
    public static SKColor Short { get; } = new(0x9C, 0x27, 0xB0);
}



/// <summary>Membres d'un potentiel à surligner : fils entiers et broches de symboles (tous folios ; chaque folio dessine les siens).</summary>
public sealed record TraceHighlight(IReadOnlySet<EntityId> Wires, IReadOnlyList<NodeRef> Pins)
{
    /// <summary>Couleur de surbrillance du tracé (distincte de la sélection, lisible sur les thèmes clair et sombre).</summary>
    public static SKColor Color { get; } = new(0xE0, 0x00, 0xA0);
}

/// <summary>
/// Rendu SkiaSharp d'un folio. Sans dépendance WPF : alimenté par une <see cref="SKCanvas"/> (écran) ou un bitmap raster (tests, export).
/// </summary>
public sealed class SceneRenderer
{
    private readonly ProjectDocument _doc;
    private readonly SceneIndex _index;
    private readonly SKTypeface _face = SKTypeface.FromFamilyName("Arial") ?? SKTypeface.Default;

    private readonly Dictionary<(SKColor Color, double Width, DashStyle Dash, bool Fill), SKPaint> _paints = new();

    // Cache d'images de symboles (unités locales) : un SKPicture par (définition, encre, miroir, étiquettes). Les largeurs de trait
    // dépendent du zoom (plancher d'1 px) : le cache est vidé quand le zoom change. Une définition remplacée dans le catalogue est détectée par référence.
    private sealed record SymPic(SymbolDefinition Def, SKPicture Picture, float Size);
    private readonly Dictionary<(string Key, SKColor Ink, bool Mirror, bool Labels, double PinHeight), SymPic> _pics = new();
    private double _picsPx;
    private readonly List<(int Z, int Seq, FolioEntity E)> _visible = new();
    private SKPaint? _meas;
    private readonly SKPath _batch = new();                 // segments consécutifs de même pinceau : un seul DrawPath (ordre Z conservé)
    private SKPaint? _batchPen;
    private SKFont? _tagFont, _smallFont, _wireNumberFont;
    private TextSizes? _sizes;
    private int _sizesRevision = -1;

    /// <summary>Hauteurs des repères, numéros de fil et de bornes réglées pour le projet (même lecture que le papier).</summary>
    private TextSizes Sizes()
    {
        if (_sizes == null || _sizesRevision != _doc.Revision) { _sizes = TextSizes.Of(_doc.Info); _sizesRevision = _doc.Revision; }
        return _sizes;
    }
    private readonly List<Wire> _numbered = new();

    public SceneRenderer(ProjectDocument doc, SceneIndex index) { _doc = doc; _index = index; }

    private void ClearPics() { foreach (var v in _pics.Values) v.Picture.Dispose(); _pics.Clear(); }

    /// <summary>Pinceau partagé pendant une image (évite des milliers d'allocations natives) ; libéré en fin de <see cref="Render"/>.</summary>
    private SKPaint Pen(SKColor color, double width, double px, DashStyle dash = DashStyle.Solid)
    {
        var key = (color, width, dash, false);
        if (_paints.TryGetValue(key, out var p)) return p;
        p = Stroke(color, width, px);
        p.PathEffect = Dash(dash, width, px);
        return _paints[key] = p;
    }

    /// <summary>Épaisseur minimale (px) des traits d'encre des symboles et des fils : lisibles à tout zoom.</summary>
    private const double MinInkPx = 1.25;

    /// <summary>Pinceau d'encre de symbole ou de fil : épaisseur en mm, jamais sous <see cref="MinInkPx"/> pixels.</summary>
    private SKPaint InkPen(SKColor color, double width, double px) => Pen(color, Math.Max(width, MinInkPx * px), px);

    private IReadOnlyList<LammeCAD.Domain.Wiring.WireClass>? _wireClasses;
    private int _wireClassesRevision = -1;

    /// <summary>
    /// Pinceau d'un fil selon sa classe (puissance, commande AC/DC, 0 V, neutre, PE, HT, signal) : couleur, épaisseur et trait de la classe ;
    /// sans classe, couleur de fil du thème. Encre noire = encre du thème ; sur fond sombre, une couleur trop sombre est éclaircie pour rester lisible.
    /// </summary>
    private SKPaint WirePen(Wire w, Theme th, double px)
    {
        if (w.Class.Length == 0) return InkPen(th.Wire, DrawPlacement.WireWidth, px);
        if (_wireClasses == null || _wireClassesRevision != _doc.Revision) { _wireClasses = LammeCAD.Domain.Wiring.WireClasses.Of(_doc.Info); _wireClassesRevision = _doc.Revision; }
        if (LammeCAD.Domain.Wiring.WireClasses.Find(_wireClasses, w.Class) is not { } wc) return InkPen(th.Wire, DrawPlacement.WireWidth, px);
        var color = DrawingPainter.MapColor(wc.DisplayColor, th);
        if (Luma(th.Paper) < 0.5 && Luma(color) < 0.4)
            color = new SKColor((byte)(color.Red + ((255 - color.Red) * 0.55)), (byte)(color.Green + ((255 - color.Green) * 0.55)), (byte)(color.Blue + ((255 - color.Blue) * 0.55)), color.Alpha);
        return Pen(color, Math.Max(wc.Width, MinInkPx * px), px, wc.Dash);
    }

    private static double Luma(SKColor c) => ((0.2126 * c.Red) + (0.7152 * c.Green) + (0.0722 * c.Blue)) / 255.0;

    private SKPaint Brush(SKColor color)
    {
        var key = (color, 0d, DashStyle.Solid, true);
        return _paints.TryGetValue(key, out var p) ? p : _paints[key] = Fill(color);
    }

    public void Render(SKCanvas canvas, int widthPx, int heightPx, EntityId folioId, Camera cam, RenderOptions? options = null,
        Selection? selection = null, Tool? tool = null)
    {
        _cull = null;
        RenderCore(canvas, widthPx, heightPx, folioId, cam, options, selection, tool);
    }

    /// <summary>
    /// Contenu seul pour <see cref="FolioRasterCache"/> : sans le tracé (<see cref="RenderOptions.Trace"/>), qui appartient au calque
    /// d'interaction (sinon il resterait dans l'image en cache après Échap).
    /// </summary>
    internal void RenderContent(SKCanvas canvas, int widthPx, int heightPx, EntityId folioId, Camera cam, RenderOptions? options)
    {
        _cull = null;
        _contentOnly = true;
        try { RenderCore(canvas, widthPx, heightPx, folioId, cam, options, null, null); }
        finally { _contentOnly = false; }
    }

    private bool _contentOnly;

    // Zones monde des bandes à rendre (FolioRasterCache) : nul = tout le champ.
    private Rect2[]? _cull;
    // Plus long repère affiché du folio (marge de requête des bandes), recalculé à chaque révision.
    private int _maxTagLength, _maxTagRevision = -1;
    private EntityId _maxTagFolio;

    /// <summary>Marge (mm) des étiquettes d'un symbole au-delà de sa boîte d'index : repère (aligné à droite, à 1,5 mm), renvois (tableau de contacts : 12 lignes de 3,2 mm), broches.</summary>
    private const double SymbolLabelMargin = 10, XrefMargin = 45, WireNumberMargin = 10, CullMargin = 2, TagCharWidth = 3;

    /// <summary>
    /// Contenu seul (sans sélection ni outil), limité aux rectangles de pixels donnés (bandes découvertes d'un pan, <see cref="FolioRasterCache"/>).
    /// Mêmes appels que <see cref="Render"/> sous découpe, sauf les entités dont l'encre ne peut pas atteindre une bande ; pour celles-ci, les
    /// coupures des lots de segments sont conservées (un lot du rendu direct n'est jamais fusionné avec un autre, seulement réduit).
    /// </summary>
    internal void RenderRegions(SKCanvas canvas, int widthPx, int heightPx, EntityId folioId, Camera cam, RenderOptions options, IReadOnlyList<SKRectI> regions)
    {
        if (regions.Count == 0) return;
        using var region = new SKRegion();
        var cull = new Rect2[regions.Count];
        for (int k = 0; k < regions.Count; k++)
        {
            var r = regions[k];
            region.Op(r, SKRegionOperation.Union);
            var a = cam.ViewToWorld(r.Left, r.Top);
            var b = cam.ViewToWorld(r.Right, r.Bottom);
            cull[k] = Rect2.FromPoints(a, b).Inflate(2 / cam.Zoom);       // 2 px : anticrénelage et arrondis de la matrice float
        }
        canvas.Save();
        canvas.ClipRegion(region);
        _cull = cull;
        _contentOnly = true;
        try { RenderCore(canvas, widthPx, heightPx, folioId, cam, options, null, null); }
        finally { _cull = null; _contentOnly = false; canvas.Restore(); }
    }

    /// <summary>
    /// Zones de requête des bandes : chaque bande élargie de la plus grande marge d'étiquettes possible, coupée au champ du rendu direct
    /// (une entité renvoyée rencontre donc aussi le champ : sous-ensemble exact de la requête directe, même ordre relatif).
    /// </summary>
    private Rect2[] CullQuery(EntityId folioId, Rect2 view, RenderOptions o)
    {
        if (o.ShowTags && (_maxTagRevision != _doc.Revision || _maxTagFolio != folioId))
        {
            _maxTagLength = _doc.EntitiesOf(folioId).OfType<SymbolInstance>().Select(i => DisplayTag(i).Length).DefaultIfEmpty(0).Max();
            _maxTagRevision = _doc.Revision; _maxTagFolio = folioId;
        }
        double m = Math.Max(SymbolLabelMargin, WireNumberMargin);
        if (o.ShowCrossRefs && o.CrossRefs != null) m = Math.Max(m, XrefMargin);
        if (o.ShowTags) m = Math.Max(m, 2 + (TagCharWidth * _maxTagLength));
        var q = new Rect2[_cull!.Length];
        for (int k = 0; k < q.Length; k++)
        {
            var r = _cull[k].Inflate(m);
            double x0 = Math.Max(r.X, view.X), y0 = Math.Max(r.Y, view.Y), x1 = Math.Min(r.Right, view.Right), y1 = Math.Min(r.Bottom, view.Bottom);
            q[k] = x1 < x0 || y1 < y0 ? Rect2.Empty : new Rect2(x0, y0, x1 - x0, y1 - y0);
        }
        return q;
    }

    /// <summary>Vrai si l'encre de l'entité peut atteindre une bande de <see cref="_cull"/> (boîte d'index élargie de la marge de ses étiquettes).</summary>
    private bool InCull(FolioEntity e, RenderOptions o)
    {
        var b = _index.BoundsOf(e.Id);
        if (b.IsEmpty) return true;
        double m = CullMargin;
        if (e is SymbolInstance si)
        {
            m = SymbolLabelMargin;
            if (o.ShowTags) m = Math.Max(m, 2 + (TagCharWidth * DisplayTag(si).Length));
            if (o.ShowCrossRefs && o.CrossRefs != null) m = Math.Max(m, XrefMargin);
        }
        else if (e is Wire { Number: { } } && o.ShowWireNumbers) m = WireNumberMargin;
        b = b.Inflate(m);
        foreach (var c in _cull!) if (c.Intersects(b)) return true;
        return false;
    }

    private void RenderCore(SKCanvas canvas, int widthPx, int heightPx, EntityId folioId, Camera cam, RenderOptions? options,
        Selection? selection, Tool? tool)
    {
        options ??= new RenderOptions();
        var th = options.Theme;
        var folio = _doc.Get<Folio>(folioId);
        canvas.Clear(th.Background);
        if (folio == null) return;

        canvas.Save();
        var mat = cam.Matrix;
        canvas.Concat(ref mat);
        double px = options.DeviceScale / cam.Zoom;      // 1 pixel logique en mm
        var view = cam.VisibleWorld(widthPx, heightPx);

        DrawPaper(canvas, folio, th, px);
        if (options.ShowGrid) DrawGrid(canvas, folio, th, cam, view, options);
        DrawFrame(canvas, folio, th, px);

        if (_picsPx != px) { ClearPics(); _picsPx = px; }
        _visible.Clear();
        var ids = _cull == null ? _index.Query(folioId, view.Inflate(2)) : _index.Query(folioId, CullQuery(folioId, view.Inflate(2), options));
        _layers = LayersFor();
        var variants = VariantTable.Of(_doc.Info);
        _absent.Clear();
        foreach (var id in ids)
            if (_doc.Get(id) is FolioEntity fe && (!_layers.HasEffect || _layers.IsVisible(fe))) _visible.Add((fe.ZOrder, _visible.Count, fe));   // calque masqué : non dessiné (P14 L4-e)
        _visible.Sort(static (a, b) => a.Z != b.Z ? a.Z.CompareTo(b.Z) : a.Seq.CompareTo(b.Seq));   // tri stable par ZOrder
        // absents de la variante active : sous le reste, atténués d'un bloc ; ils restent sélectionnables
        if (variants.Active is { } active)
        {
            foreach (var v in _visible) if (!VariantTable.IsGenerated(v.E) && !variants.Includes(active.Id, v.E)) _absent.Add(v.E.Id);
            if (_absent.Count > 0 && !options.HideAbsent)
            {
                using var faded = new SKPaint { Color = SKColors.White.WithAlpha(AbsentAlpha) };
                canvas.SaveLayer(faded);
                foreach (var v in _visible) if (_absent.Contains(v.E.Id) && (_cull == null || InCull(v.E, options))) DrawEntity(canvas, v.E, th, px, cam, options, null);
                canvas.Restore();
            }
        }
        foreach (var v in _visible)
        {
            if (_absent.Count > 0 && _absent.Contains(v.E.Id)) continue;
            if (_cull != null && !InCull(v.E, options))
            {
                // entité hors bande : non dessinée, mais le lot courant est coupé là où le rendu direct le couperait
                if (BatchPen(v.E, th, px, out _) is not { } skipPen || (_batchPen != null && !ReferenceEquals(skipPen, _batchPen))) FlushBatch(canvas);
                continue;
            }
            if (v.E is Wire { Number: { } num } nw && !string.IsNullOrWhiteSpace(num)) _numbered.Add(nw);
            if (!TryBatch(v.E, th, px)) { FlushBatch(canvas); if (!TryBatch(v.E, th, px)) DrawEntity(canvas, v.E, th, px, cam, options, null); }
        }
        FlushBatch(canvas);
        if (options.ShowWireNumbers) DrawWireNumbers(canvas, th, cam.Zoom, options.ShowCrossRefs ? options.CrossRefs : null);
        _numbered.Clear();
        _visible.Clear();

        DrawLayout(canvas, folioId, th, px, cam, options, view);
        DrawConnectivity(canvas, folioId, th, px, options);
        DrawTitleBlock(canvas, folio, th, px);
        DrawOverlay(canvas, folioId, th, px, options, selection, tool);
        canvas.Restore();
        ReleaseFrameResources();
    }

    /// <summary>
    /// Calque d'interaction seul (sélection, aperçu d'outil), sans effacement : dessiné par-dessus l'image du contenu
    /// (<see cref="FolioRasterCache"/>). Contenu + calque = <see cref="Render"/>, pixel pour pixel (mêmes appels, même ordre).
    /// </summary>
    public void RenderOverlay(SKCanvas canvas, EntityId folioId, Camera cam, RenderOptions? options = null, Selection? selection = null, Tool? tool = null)
    {
        options ??= new RenderOptions();
        if (_doc.Get<Folio>(folioId) == null || (selection == null && tool == null && options.Trace == null && options.Markers == null)) return;
        canvas.Save();
        var mat = cam.Matrix;
        canvas.Concat(ref mat);
        DrawOverlay(canvas, folioId, options.Theme, 1 / cam.Zoom, options, selection, tool);
        canvas.Restore();
        ReleaseFrameResources();
    }

    private void DrawOverlay(SKCanvas canvas, EntityId folioId, Theme th, double px, RenderOptions options, Selection? selection, Tool? tool)
    {
        if (!_contentOnly && options.Simulation is { } sim) DrawSimulation(canvas, folioId, sim, px);
        if (!_contentOnly && options.Trace is { } trace) DrawTrace(canvas, folioId, trace, px);
        if (selection != null)
            foreach (var id in selection.Ids)
                if (_doc.Get(id) is FolioEntity e && e.FolioId == folioId) DrawSelection(canvas, e, th, px);
                else if (_index.IsLayoutSource(folioId, id)) DrawLayoutSelection(canvas, folioId, id, th, px);

        if (tool != null) DrawTool(canvas, tool, th, px, options);
        if (!_contentOnly && options.Markers is { } markers) DrawMarkers(canvas, folioId, markers, px * options.DeviceScale);
    }

/// <summary>Erreur : rouge ; avertissement : orange ; information : bleu (lisibles sur les folios clair et sombre).</summary>
    internal static SKColor MarkerColor(Severity s) => s switch
    {
        Severity.Error => new SKColor(0xD3, 0x2F, 0x2F),
        Severity.Warning => new SKColor(0xEF, 0x8F, 0x00),
        _ => new SKColor(0x1E, 0x88, 0xE5),
    };

    /// <summary>Pastille de taille fixe à l'écran (rayon 7 px logiques) au coin haut-droit de l'élément, avec un point d'exclamation blanc.</summary>
    private void DrawMarkers(SKCanvas c, EntityId folioId, IssueMarkers markers, double px)
    {
        var list = markers.On(folioId);
        if (list.Count == 0) return;
        float r = (float)(7 * px);
        using var white = Fill(SKColors.White);
        using var ring = new SKPaint { Color = SKColors.White, Style = SKPaintStyle.Stroke, StrokeWidth = (float)(1.5 * px), IsAntialias = true };
        foreach (var m in list)
        {
            var b = _index.BoundsOf(m.Subject);
            if (b.IsEmpty) b = _index.BoundsIn(folioId, m.Subject);
            if (b.IsEmpty) continue;
            float x = (float)b.Right, y = (float)b.Y;
            using var fill = Fill(MarkerColor(m.Severity));
            c.DrawCircle(x, y, r, fill);
            c.DrawCircle(x, y, r, ring);
            c.DrawRect(SKRect.Create(x - (0.9f * r / 7), y - (4.2f * r / 7), 1.8f * r / 7, 5.2f * r / 7), white);
            c.DrawCircle(x, y + (3.2f * r / 7), 1.1f * r / 7, white);
        }
    }

    /// <summary>Aperçu d'un symbole de bibliothèque seul (même tracé que sur le folio), centré et ajusté à la zone, fond = papier du thème.</summary>
    public void RenderSymbolPreview(SKCanvas canvas, int widthPx, int heightPx, SymbolDefinition def, Theme theme)
    {
        canvas.Clear(theme.Paper);
        var bb = def.Bounds();
        if (widthPx <= 0 || heightPx <= 0 || bb.IsEmpty) return;
        // les numéros de bornes (DrawPlacement.PinLabelAnchor) peuvent dépasser la boîte du symbole : on les inclut dans le cadrage
        double minX = bb.X, minY = bb.Y, maxX = bb.X + bb.Width, maxY = bb.Y + bb.Height;
        foreach (var pin in def.ConnectionPoints)
        {
            if (pin.Label.Length == 0) continue;
            double ph = Sizes().PinLabel;
            var a = DrawPlacement.PinLabelAnchor(def, pin, pin.Label, false, ph);
            minX = Math.Min(minX, a.X);
            maxX = Math.Max(maxX, a.X + (pin.Label.Length * ph * DrawPlacement.CharWidthRatio));
            minY = Math.Min(minY, a.Y - ph);
            maxY = Math.Max(maxY, a.Y + 0.5);
        }
        bb = new Rect2(minX, minY, maxX - minX, maxY - minY);
        const double margin = 12;
        double scale = Math.Min((widthPx - (2 * margin)) / Math.Max(bb.Width, 1), (heightPx - (2 * margin)) / Math.Max(bb.Height, 1));
        if (scale <= 0) return;
        canvas.Save();
        canvas.Translate((float)((widthPx / 2.0) - (scale * (bb.X + (bb.Width / 2)))), (float)((heightPx / 2.0) - (scale * (bb.Y + (bb.Height / 2)))));
        canvas.Scale((float)scale, (float)scale);
        DrawSymbolBody(canvas, def, theme.Ink, theme, 1 / scale, null, true, false);
        canvas.Restore();
        ReleaseFrameResources();
    }

    /// <summary>
    /// Tracé du symbole seul (primitives et, si <paramref name="labels"/>, numéros de bornes) dans le repère courant du canevas (mm) :
    /// même dessin que le folio ; <paramref name="px"/> = taille d'un pixel en mm (épaisseur minimale des traits). Éditeur de symboles (spec 21).
    /// </summary>
    public void RenderSymbolBody(SKCanvas canvas, SymbolDefinition def, SKColor ink, Theme theme, double px, bool labels)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        ArgumentNullException.ThrowIfNull(def);
        DrawSymbolBody(canvas, def, ink, theme, px, null, labels, false);
        ReleaseFrameResources();
    }

    private void ReleaseFrameResources()
    {
        foreach (var p in _paints.Values) p.Dispose();
        _paints.Clear();
        _tagFont?.Dispose(); _tagFont = null;
        _smallFont?.Dispose(); _smallFont = null;
        _wireNumberFont?.Dispose(); _wireNumberFont = null;
    }

    // ---------- feuille ----------

    private static SKPaint Fill(SKColor c) => new() { Color = c, Style = SKPaintStyle.Fill, IsAntialias = true };

    private static SKPaint Stroke(SKColor c, double w, double px, bool dashed = false)
    {
        var p = new SKPaint { Color = c, Style = SKPaintStyle.Stroke, StrokeWidth = (float)Math.Max(w, px), IsAntialias = true, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round };
        if (dashed) p.PathEffect = SKPathEffect.CreateDash(new[] { (float)(4 * px), (float)(3 * px) }, 0);
        return p;
    }

    private void DrawPaper(SKCanvas c, Folio f, Theme th, double px)
    {
        using var shadow = Fill(new SKColor(0, 0, 0, 40));
        c.DrawRect(SKRect.Create(1.5f, 1.5f, (float)f.Width, (float)f.Height), shadow);
        using var paper = Fill(th.Paper);
        c.DrawRect(SKRect.Create(0, 0, (float)f.Width, (float)f.Height), paper);
    }

    internal static double GridStep(double spacing, double zoom, double deviceScale)
    {
        double step = spacing;
        if (step <= 0) return 0;
        while (step * zoom < MinGridPixels * deviceScale) step *= 2;   // pas minimal à l'écran : une grille plus serrée brouille le dessin
        return step;
    }

    /// <summary>Une ligne de grille principale toutes les <c>MajorEvery</c> lignes.</summary>
    internal const int MajorEvery = 5;

    /// <summary>Écart minimal, en pixels logiques, entre deux lignes de grille affichées.</summary>
    internal const double MinGridPixels = 10;

    /// <summary>
    /// Quadrillage : lignes fines au pas affiché, lignes principales tous les <c>GridMajorEvery</c> pas d'accrochage (fixes dans le folio, quel que soit le zoom),
    /// alignées sur l'origine du folio. Quand le pas affiché double, les lignes intermédiaires s'estompent progressivement au lieu de disparaître d'un coup.
    /// </summary>
    private static void DrawGrid(SKCanvas c, Folio f, Theme th, Camera cam, Rect2 view, RenderOptions o)
    {
        double deviceScale = o.DeviceScale;
        int every = Math.Clamp(o.GridMajorEvery, 2, 10);
        double step = GridStep(f.GridSpacing, cam.Zoom, deviceScale);
        if (step <= 0) return;
        double left = Math.Max(view.X, 5), right = Math.Min(view.Right, f.Width - 5);
        double top = Math.Max(view.Y, 5), bottom = Math.Min(view.Bottom, f.Height - 5);
        if (right <= left || bottom <= top) return;
        long mult = Math.Max(1, (long)Math.Round(step / f.GridSpacing));   // pas affiché, en pas d'accrochage (puissance de 2)
        double majorStep = GridStep(every * f.GridSpacing, cam.Zoom, deviceScale);
        long majorMult = Math.Max(1, (long)Math.Round(majorStep / f.GridSpacing));
        // écart à l'écran ∈ [Min, 2·Min[ quand le pas a doublé : les lignes impaires apparaissent de 0 à 100 % sur cet intervalle
        double fade = mult == 1 ? 1 : Math.Clamp(((step * cam.Zoom / deviceScale) - MinGridPixels) / MinGridPixels, 0, 1);
        double hairline = deviceScale / cam.Zoom;          // 1 pixel logique
        byte Alpha(double a) => (byte)Math.Clamp(a * o.GridIntensity, 0, 255);
        bool IsMajor(long i) => (i * mult) % majorMult == 0;
        bool IsCoarse(long i) => mult == 1 || i % 2 == 0;
        long i0 = (long)Math.Ceiling(left / step), j0 = (long)Math.Ceiling(top / step);
        if (o.GridDots)
        {
            using var dot = new SKPaint { Color = th.Grid.WithAlpha(Alpha(0xC0)), IsAntialias = true };
            using var faintDot = new SKPaint { Color = th.Grid.WithAlpha(Alpha(0xC0 * fade)), IsAntialias = true };
            for (long i = i0; i * step <= right; i++)
                for (long j = j0; j * step <= bottom; j++)
                {
                    bool big = IsMajor(i) && IsMajor(j), coarse = big || (IsCoarse(i) && IsCoarse(j));
                    if (!coarse && fade <= 0) continue;
                    c.DrawCircle((float)(i * step), (float)(j * step), (float)(hairline * (big ? 1.5 : 0.9)), coarse ? dot : faintDot);
                }
            return;
        }
        using var minor = Stroke(th.Grid.WithAlpha(Alpha(0x24)), hairline, hairline);
        using var faint = Stroke(th.Grid.WithAlpha(Alpha(0x24 * fade)), hairline, hairline);
        using var major = Stroke(th.Grid.WithAlpha(Alpha(0x5C)), hairline, hairline);
        bool drawFaint = fade > 0;
        for (long i = i0; i * step <= right; i++)
        {
            if (IsMajor(i)) continue;
            bool coarse = IsCoarse(i);
            if (coarse || drawFaint) c.DrawLine((float)(i * step), (float)top, (float)(i * step), (float)bottom, coarse ? minor : faint);
        }
        for (long j = j0; j * step <= bottom; j++)
        {
            if (IsMajor(j)) continue;
            bool coarse = IsCoarse(j);
            if (coarse || drawFaint) c.DrawLine((float)left, (float)(j * step), (float)right, (float)(j * step), coarse ? minor : faint);
        }
        // lignes principales : fixes dans le folio (tous les GridMajorEvery pas d'accrochage), dessinées par-dessus
        for (long k = (long)Math.Ceiling(left / majorStep); k * majorStep <= right; k++)
            c.DrawLine((float)(k * majorStep), (float)top, (float)(k * majorStep), (float)bottom, major);
        for (long k = (long)Math.Ceiling(top / majorStep); k * majorStep <= bottom; k++)
            c.DrawLine((float)left, (float)(k * majorStep), (float)right, (float)(k * majorStep), major);
    }



    /// <summary>Cadre avec repères de colonnes (1…N) et de lignes (A…) : éléments de <see cref="DrawPlacement.Frame"/>, source unique écran / papier.</summary>
    private void DrawFrame(SKCanvas c, Folio f, Theme th, double px)
    {
        using var painter = new DrawingPainter(false, th, _face);
        painter.PaintItems(c, DrawPlacement.Frame(f, _doc.Info), px);
    }

    /// <summary>Cartouche : éléments de <see cref="TitleBlocks.Draw"/> (modèle du projet), les mêmes que sur le PDF, le DXF et l'impression.</summary>
    private void DrawTitleBlock(SKCanvas c, Folio f, Theme th, double px)
    {
        var info = _doc.Info;
        var items = TitleBlocks.Draw(TitleBlocks.Resolve(info, f, _doc.All<TitleBlockDefinition>().ToList()), TitleBlocks.Fields(info, f, _doc.Folios.Count()), f.Width, f.Height, TitleBlocks.Logo(_doc.All<ImageAsset>(), info), _doc.All<ImageAsset>().ToList(), DrawingThemes.Of(info));
        using var painter = new DrawingPainter(false, th, _face);
        painter.PaintItems(c, items, px);
    }

    /// <summary>Texte aligné (SkiaSharp 2.88 n'a pas de surcharge avec alignement).</summary>
    private void Txt(SKCanvas c, string text, float x, float y, SKTextAlign align, SKFont font, SKPaint paint)
    {
        float w = 0;
        if (align != SKTextAlign.Left)
        {
            var meas = _meas ??= new SKPaint();
            meas.Typeface = font.Typeface; meas.TextSize = font.Size;
            w = meas.MeasureText(text);
        }
        c.DrawText(text, align == SKTextAlign.Center ? x - (w / 2) : align == SKTextAlign.Right ? x - w : x, y, font, paint);
    }


    // ---------- calques (P14 L4-e) ----------

    /// <summary>Opacité (sur 255) des éléments absents de la variante active.</summary>
    public const byte AbsentAlpha = 70;

    private readonly HashSet<EntityId> _absent = new();

    private LayerTable? _layerTable;
    private int _layerRevision = -1;
    private LayerTable _layers = LayerTable.Build(Array.Empty<Entity>());

    /// <summary>Table des calques du document, recalculée seulement quand le document change.</summary>
    private LayerTable LayersFor()
    {
        if (_layerTable == null || _layerRevision != _doc.Revision) { _layerTable = LayerTable.Build(_doc.Entities); _layerRevision = _doc.Revision; }
        return _layerTable;
    }

    /// <summary>Remplace le noir par défaut (encre du thème) par la couleur du calque, pour les formes et textes du document uniquement (jamais les primitives transitoires).</summary>
    private SKColor BlackInk(FolioEntity e, Theme th) =>
        _layers.HasEffect && _layers.ColorOf(e) is { } c && ReferenceEquals(_doc.Get(e.Id), e) ? Argb(c) : th.Ink;

    // ---------- entités ----------

    private void DrawEntity(SKCanvas c, FolioEntity e, Theme th, double px, Camera cam, RenderOptions o, SKColor? tint)
    {
        switch (e)
        {
            case GraphicShape s: DrawShape(c, s, th, px, tint); break;
            case TextItem t: DrawText(c, t, th, tint); break;
            case Wire w:
                c.DrawPoints(SKPointMode.Polygon, ToSk(w.Points), tint is { } wireTint ? InkPen(wireTint, DrawPlacement.WireWidth, px) : WirePen(w, th, px));
                break;
            case SymbolInstance i: DrawSymbol(c, i, th, px, cam, o, tint, 1f); break;
            case FolioImage im: DrawFolioImage(c, im); break;
        }
    }

    /// <summary>Images décodées une fois (et non à chaque image affichée), par image du projet ; octets remplacés = nouveau décodage.</summary>
    private readonly Dictionary<EntityId, (ImageAsset Asset, SKImage? Image)> _folioImages = new();
    private readonly SKPaint _folioImagePaint = new() { IsAntialias = true, FilterQuality = SKFilterQuality.High };

    /// <summary>Image posée sur le folio : ajustée dans son cadre sans déformation, centrée (comme les sorties) ; image absente ou illisible : rien.</summary>
    private void DrawFolioImage(SKCanvas c, FolioImage im)
    {
        if (_doc.Get(im.ImageId) is not ImageAsset asset || im.Box.Width <= 0 || im.Box.Height <= 0) return;
        if (!_folioImages.TryGetValue(asset.Id, out var cached) || !ReferenceEquals(cached.Asset, asset))
        {
            cached.Image?.Dispose();
            SKImage? decoded;
            try { decoded = SKImage.FromEncodedData(asset.Data); }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { decoded = null; }
            _folioImages[asset.Id] = cached = (asset, decoded);
        }
        if (cached.Image is not { } img) return;
        double k = Math.Min(im.Box.Width / img.Width, im.Box.Height / img.Height);
        double w = img.Width * k, h = img.Height * k;
        c.DrawImage(img, SKRect.Create((float)(im.Box.X + ((im.Box.Width - w) / 2)), (float)(im.Box.Y + ((im.Box.Height - h) / 2)), (float)w, (float)h), _folioImagePaint);
    }

    /// <summary>Pinceau du lot de segments auquel l'entité appartiendrait (nul : entité dessinée seule).</summary>
    private SKPaint? BatchPen(FolioEntity e, Theme th, double px, out IReadOnlyList<Point2> pts)
    {
        SKPaint pen;
        switch (e)
        {
            case Wire w when w.Points.Count >= 2: pen = WirePen(w, th, px); pts = w.Points; break;
            case GraphicShape { Kind: ShapeKind.Line or ShapeKind.Polyline, Filled: false } s when s.Points.Count >= 2:
                pen = Pen(s.Stroke.Color == 0xFF000000 ? BlackInk(s, th) : Argb(s.Stroke.Color), s.Stroke.Width, px, s.Stroke.Dash);
                pts = s.Points; break;
            default: pts = Array.Empty<Point2>(); return null;
        }
        if (e is GraphicShape { Kind: ShapeKind.Line } ls && ls.Points.Count != 2) return null;
        return pen;
    }

    private bool TryBatch(FolioEntity e, Theme th, double px)
    {
        if (BatchPen(e, th, px, out var pts) is not { } pen) return false;
        if (!ReferenceEquals(pen, _batchPen)) { if (_batchPen != null) return false; _batchPen = pen; }
        _batch.MoveTo((float)pts[0].X, (float)pts[0].Y);
        for (int k = 1; k < pts.Count; k++) _batch.LineTo((float)pts[k].X, (float)pts[k].Y);
        return true;
    }

    private void FlushBatch(SKCanvas c)
    {
        if (_batchPen == null) return;
        c.DrawPath(_batch, _batchPen);
        _batch.Reset(); _batchPen = null;
    }

    private static SKPoint[] ToSk(IReadOnlyList<Point2> pts)
    {
        var a = new SKPoint[pts.Count];
        for (int k = 0; k < a.Length; k++) a[k] = new SKPoint((float)pts[k].X, (float)pts[k].Y);
        return a;
    }

    private static SKColor Argb(uint c) => new(c);

    private static SKPathEffect? Dash(DashStyle d, double w, double px)
    {
        double u = Math.Max(w, px * 1.5);
        return d switch
        {
            DashStyle.Dash => SKPathEffect.CreateDash(new[] { (float)(6 * u), (float)(3 * u) }, 0),
            DashStyle.Dot => SKPathEffect.CreateDash(new[] { (float)u, (float)(2 * u) }, 0),
            DashStyle.DashDot => SKPathEffect.CreateDash(new[] { (float)(6 * u), (float)(2 * u), (float)u, (float)(2 * u) }, 0),
            _ => null,
        };
    }

    private void DrawShape(SKCanvas c, GraphicShape s, Theme th, double px, SKColor? tint)
    {
        // Le noir pur d'une forme suit l'encre du thème (lisible en thème sombre) ; les autres couleurs sont conservées.
        var col = tint ?? (s.Stroke.Color == 0xFF000000 ? BlackInk(s, th) : Argb(s.Stroke.Color));
        var p = Pen(col, s.Stroke.Width, px, s.Stroke.Dash);
        var f = s.Filled ? Brush(new SKColor(col.Red, col.Green, col.Blue, 90)) : null;
        var pts = s.Points;
        switch (s.Kind)
        {
            case ShapeKind.Line when pts.Count == 2:
                c.DrawLine((float)pts[0].X, (float)pts[0].Y, (float)pts[1].X, (float)pts[1].Y, p); break;
            case ShapeKind.Polyline when pts.Count >= 2:
                c.DrawPoints(SKPointMode.Polygon, ToSk(pts), p); break;
            case ShapeKind.Rect when pts.Count == 2:
                var r = Rect2.FromPoints(pts[0], pts[1]);
                var sk = SKRect.Create((float)r.X, (float)r.Y, (float)r.Width, (float)r.Height);
                if (f != null) c.DrawRect(sk, f);
                c.DrawRect(sk, p);
                // cadre de localisation : « +LOC » dans l'angle haut gauche, couleur du trait
                if (s.IsLocationFrame)
                    DrawText(c, new TextItem { Id = s.Id, FolioId = s.FolioId, Position = new Point2(r.X + 1.5, r.Y + 1.5), Text = "+" + s.Location!.Trim(), Height = 3, Anchor = TextAnchor.TopLeft,
                        Color = s.Stroke.Color }, th, tint ?? col);
                break;
            case ShapeKind.Circle when pts.Count == 1:
                if (f != null) c.DrawCircle((float)pts[0].X, (float)pts[0].Y, (float)s.Radius, f);
                c.DrawCircle((float)pts[0].X, (float)pts[0].Y, (float)s.Radius, p); break;
            case ShapeKind.Arc when pts.Count == 1:
                c.DrawArc(SKRect.Create((float)(pts[0].X - s.Radius), (float)(pts[0].Y - s.Radius), (float)(2 * s.Radius), (float)(2 * s.Radius)),
                    (float)s.StartAngle, (float)s.SweepAngle, false, p); break;
        }
    }

    private void DrawText(SKCanvas c, TextItem t, Theme th, SKColor? tint)
    {
        using var font = new SKFont(_face, (float)t.Height) { Subpixel = true, Edging = SKFontEdging.SubpixelAntialias };
        using var p = Fill(tint ?? (t.Color == 0xFF000000 ? BlackInk(t, th) : Argb(t.Color)));
        var box = EntityGeometry.TextBox(t with { Angle = 0, Position = new Point2(0, 0) });
        // Ancrage : la boîte non pivotée donne le décalage entre le point de pose et l'origine du texte (ligne de base à gauche).
        float dx = (float)box.X, dy = (float)(box.Bottom - (t.Height * 0.2));
        c.Save();
        c.Translate((float)t.Position.X, (float)t.Position.Y);
        c.RotateDegrees((float)t.Angle);
        var lines = DrawPlacement.SplitLines(t.Text);
        for (int k = 0; k < lines.Count; k++)
            if (lines[k].Length > 0) c.DrawText(lines[k], dx, dy + (float)(k * t.Height * DrawPlacement.LineSpacing), font, p);
        c.Restore();
    }

    private void DrawSymbol(SKCanvas c, SymbolInstance i, Theme th, double px, Camera cam, RenderOptions o, SKColor? tint, float alpha)
    {
        var def = _index.Catalog.Find(i.SymbolKey);
        var ink = tint ?? th.Ink;
        if (alpha < 1) ink = ink.WithAlpha((byte)(255 * alpha));
        bool labels = o.ShowPinLabels && cam.Zoom >= 4;     // niveau de détail : pas d'étiquettes de broches sous 4 px/mm

        var m = SymbolMatrix(i);
        c.Save();
        c.Concat(ref m);
        if (def == null)
        {
            using var warn = Stroke(th.Pin, 0.4, px, dashed: true);
            c.DrawRect(SKRect.Create(-5, -5, 10, 10), warn);
            c.DrawLine(-5, -5, 5, 5, warn); c.DrawLine(5, -5, -5, 5, warn);
        }
        else
        {
            var shown = PinLabelOverrides.Apply(def, i);      // libellés de broches propres à l'instance : tracé direct, hors cache d'images
            if (!ReferenceEquals(shown, def)) DrawSymbolBody(c, shown, ink, th, px, tint, labels, i.Mirror);
            else
            {
            var pic = GetPicture(def, i, ink, th, px, tint, labels);
            if (pic.Size * cam.Zoom < 0.5f)                  // sous 0,5 px : un simple point
            {
                c.DrawPoint(0, 0, Pen(ink, 0.35, px));
            }
            else c.DrawPicture(pic.Picture);
            }
        }
        c.Restore();
        // étiquette de repère : illisible (< 2,5 px de haut) => ignorée
        if (def == null) return;
        bool tagged = o.ShowTags && Sizes().Tag * cam.Zoom >= 2.5 && DisplayTag(i).Length > 0;
        bool xref = o.ShowCrossRefs && o.CrossRefs != null && DrawPlacement.SmallHeight * cam.Zoom >= 2.5;
        if (!tagged && !xref) return;
        var b = EntityGeometry.SymbolBounds(i, _index.Catalog);
        if (tagged)
        {
            var tagFont = _tagFont ??= new SKFont(_face, (float)Sizes().Tag) { Subpixel = true, Embolden = true };
            var tp = Brush(th.Ink.WithAlpha(ink.Alpha));
            var tpos = DrawPlacement.TagPosition(def, i, b, Sizes().Tag);
            Txt(c, DisplayTag(i), (float)tpos.X, (float)tpos.Y, SKTextAlign.Right, tagFont, tp);
        }
        if (xref) DrawCrossRef(c, i, def.Role, o.CrossRefs!, b, th, px);
    }

    /// <summary>Repère complet affiché : celui du composant s'il y a un composant, sinon celui du symbole.</summary>
    private string DisplayTag(SymbolInstance i) =>
        DrawPlacement.TagHidden(i) ? "" : i.ComponentId is { } cid && _doc.Get<Component>(cid) is { } comp && comp.Tag.Trim().Length > 0 ? comp.Tag.Trim()
        : TerminalLabels().TryGetValue(i.Id, out var term) ? term : i.Tag;

    private Dictionary<EntityId, string>? _terminalLabels;
    private int _terminalLabelsRevision = -1;

    /// <summary>Libellés des symboles de borne liés (même calcul que le papier), recalculés à chaque révision du document.</summary>
    private Dictionary<EntityId, string> TerminalLabels()
    {
        if (_terminalLabels == null || _terminalLabelsRevision != _doc.Revision)
        {
            _terminalLabels = DrawPlacement.TerminalLabels(_doc.Entities);
            _terminalLabelsRevision = _doc.Revision;
        }
        return _terminalLabels;
    }

    private WireNodes? _wireNodes;
    private int _wireNodesRevision = -1;
    private EntityId _wireNodesFolio;

    /// <summary>Nœuds du folio pour le placement des numéros de fil (même calcul que le papier), recalculés à chaque révision.</summary>
    private WireNodes NodesOf(EntityId folioId, CrossReferences? xr)
    {
        if (_wireNodes == null || _wireNodesRevision != _doc.Revision || _wireNodesFolio != folioId || !ReferenceEquals(_wireNodesXref, xr))
        {
            var content = _doc.EntitiesOf(folioId).ToList();
            _wireNodes = new WireNodes(content.OfType<Wire>());
            if (xr != null) _wireNodes.WithZones(DrawPlacement.CoilXrefZones(content.OfType<SymbolInstance>(), _index.Catalog, xr).ToList());
            _wireNodesRevision = _doc.Revision; _wireNodesFolio = folioId; _wireNodesXref = xr;
        }
        return _wireNodes;
    }

    private CrossReferences? _wireNodesXref;


    /// <summary>
    /// Bobine : tableau des contacts en dessous (borne, pictogramme NO/NF, borne, /folio.colonne : <see cref="DrawPlacement.CoilXrefs"/>) ;
    /// contact : emplacement de sa bobine sous son repère ; renvoi de potentiel : emplacements opposés.
    /// </summary>
    private void DrawCrossRef(SKCanvas c, SymbolInstance i, SymbolRole role, CrossReferences xr, Rect2 b, Theme th, double px)
    {
        var font = _smallFont ??= new SKFont(_face, (float)DrawPlacement.SmallHeight) { Subpixel = true };
        var paint = Brush(th.Muted);
        var side = DrawPlacement.SideXrefPosition(b);
        float x = (float)side.X, y = (float)side.Y;
        switch (role)
        {
            case SymbolRole.Coil:
                if (xr.ForSymbol(i.Id) is not { } e || e.Coil != i.Id) return;
                var table = DrawPlacement.CoilXrefs(e, b, xr.Format, xr.Labels);
                var pen = Pen(th.Muted, DrawPlacement.XrefGlyphWidth, px);
                foreach (var (a, z) in table.Lines) c.DrawLine((float)a.X, (float)a.Y, (float)z.X, (float)z.Y, pen);
                foreach (var cell in table.Texts)
                    Txt(c, cell.Text, (float)cell.Position.X, (float)cell.Position.Y, cell.AlignRight ? SKTextAlign.Right : SKTextAlign.Left, font, paint);
                break;
            case SymbolRole.ContactNo or SymbolRole.ContactNc or SymbolRole.ContactCo or SymbolRole.PowerContact:
                if (xr.ForSymbol(i.Id) is { } coil)
                {
                    var at = DrawPlacement.ContactXrefPosition(b);
                    Txt(c, CrossRefText.Location(coil.Location, xr.Format, xr.Labels), (float)at.X, (float)at.Y, SKTextAlign.Right, font, paint);
                }
                break;
            case SymbolRole.OffPageIn or SymbolRole.OffPageOut:
                var ends = xr.OppositeEnds(i.Id);
                if (ends.Count > 0) c.DrawText(CrossRefText.Ends(ends, xr.Format, xr.Labels), x, y, font, paint);
                break;
        }
    }

    /// <summary>Numéro de chaque fil, centré sur son plus long segment (au-dessus d'un segment horizontal, à droite d'un segment vertical).</summary>
    private void DrawWireNumbers(SKCanvas c, Theme th, double zoom, CrossReferences? xr)
    {
        if (_numbered.Count == 0 || Sizes().WireNumber * zoom < 2.5) return;
        var font = _wireNumberFont ??= new SKFont(_face, (float)Sizes().WireNumber) { Subpixel = true };
        var paint = Brush(th.Wire);
        foreach (var w in _numbered)
        {
            if (DrawPlacement.WireNumber(w, NodesOf(w.FolioId, xr)) is not { } n) continue;          // placement partagé avec le dessin papier
            if (n.Horizontal) Txt(c, w.Number!.Trim(), (float)n.Position.X, (float)n.Position.Y, SKTextAlign.Center, font, paint);
            else c.DrawText(w.Number!.Trim(), (float)n.Position.X, (float)n.Position.Y, font, paint);
        }
    }

    /// <summary>Translation · rotation (multiples de 90°, valeurs exactes) · miroir horizontal — équivalent à Translate/RotateDegrees/Scale(±1, 1).</summary>
    private static SKMatrix SymbolMatrix(SymbolInstance i)
    {
        int deg = (((int)i.Rotation % 360) + 360) % 360;
        float cs = deg == 90 || deg == 270 ? 0 : deg == 180 ? -1 : 1;
        float sn = deg == 90 ? 1 : deg == 270 ? -1 : 0;
        float mx = i.Mirror ? -1 : 1;
        return new SKMatrix(cs * mx, -sn, (float)i.Position.X, sn * mx, cs, (float)i.Position.Y, 0, 0, 1);
    }

    private SymPic GetPicture(SymbolDefinition def, SymbolInstance i, SKColor ink, Theme th, double px, SKColor? tint, bool labels)
    {
        var key = (i.SymbolKey, ink, i.Mirror, labels, Sizes().PinLabel);
        if (_pics.TryGetValue(key, out var e) && ReferenceEquals(e.Def, def)) return e;
        if (e != null) e.Picture.Dispose();
        var bb = def.Bounds();
        var rec = new SKPictureRecorder();
        var rc = rec.BeginRecording(SKRect.Create((float)bb.X - 30, (float)bb.Y - 30, (float)bb.Width + 60, (float)bb.Height + 60));
        DrawSymbolBody(rc, def, ink, th, px, tint, labels, i.Mirror);
        var entry = new SymPic(def, rec.EndRecording(), (float)Math.Max(bb.Width, bb.Height));
        rec.Dispose();
        return _pics[key] = entry;
    }

    private void DrawSymbolBody(SKCanvas c, SymbolDefinition def, SKColor ink, Theme th, double px, SKColor? tint, bool labels, bool mirror)
    {
        var p = InkPen(ink, DrawPlacement.SymbolWidth, px);
        var f = Brush(ink);
        SKFont? font = null;
        foreach (var pr in def.Primitives)
        {
            if (pr.Kind == PrimitiveKind.Text) font ??= new SKFont(_face, 2.5f) { Subpixel = true };
            DrawPrimitive(c, pr, p, f, font!, mirror);
        }
        font?.Dispose();
        if (labels)
        {
            // numéros de bornes : encre du symbole, placés comme sur le papier (DrawPlacement.PinLabelAnchor)
            using var pinPaint = Fill(ink);
            double pinH = Sizes().PinLabel;
            using var small = new SKFont(_face, (float)pinH) { Subpixel = true };
            var bb = def.Bounds();
            foreach (var pin in def.ConnectionPoints)
                if (pin.Label.Length > 0)
                {
                    var a = DrawPlacement.PinLabelAnchor(def, pin, pin.Label, mirror, pinH);
                    DrawLabelUnmirrored(c, pin.Label, a.X, a.Y, small, pinPaint, mirror);
                }
        }
    }

    private static void DrawLabelUnmirrored(SKCanvas c, string text, double x, double y, SKFont font, SKPaint paint, bool mirror)
    {
        c.Save();
        c.Translate((float)x, (float)y);
        if (mirror) c.Scale(-1, 1);
        c.DrawText(text, 0, 0, font, paint);
        c.Restore();
    }

    private static void DrawPrimitive(SKCanvas c, SymbolPrimitive pr, SKPaint stroke, SKPaint fill, SKFont font, bool mirror)
    {
        var pts = pr.Points;
        SKPaint sp = stroke;
        float oldW = stroke.StrokeWidth;
        if (pr.StrokeWidth > 0) stroke.StrokeWidth = Math.Max((float)pr.StrokeWidth, oldW);
        switch (pr.Kind)
        {
            case PrimitiveKind.Line when pts.Count == 2:
                c.DrawLine((float)pts[0].X, (float)pts[0].Y, (float)pts[1].X, (float)pts[1].Y, sp); break;
            case PrimitiveKind.Polyline when pts.Count >= 2:
                var path = new SKPath();
                path.MoveTo((float)pts[0].X, (float)pts[0].Y);
                for (int k = 1; k < pts.Count; k++) path.LineTo((float)pts[k].X, (float)pts[k].Y);
                if (pr.Filled) c.DrawPath(path, fill);
                c.DrawPath(path, sp);
                path.Dispose();
                break;
            case PrimitiveKind.Rect when pts.Count == 2:
                var r = Rect2.FromPoints(pts[0], pts[1]);
                var sk = SKRect.Create((float)r.X, (float)r.Y, (float)r.Width, (float)r.Height);
                if (pr.Filled) c.DrawRect(sk, fill);
                c.DrawRect(sk, sp); break;
            case PrimitiveKind.Circle when pts.Count == 1:
                if (pr.Filled) c.DrawCircle((float)pts[0].X, (float)pts[0].Y, (float)pr.Radius, fill);
                c.DrawCircle((float)pts[0].X, (float)pts[0].Y, (float)pr.Radius, sp); break;
            case PrimitiveKind.Arc when pts.Count == 1:
                c.DrawArc(SKRect.Create((float)(pts[0].X - pr.Radius), (float)(pts[0].Y - pr.Radius), (float)(2 * pr.Radius), (float)(2 * pr.Radius)),
                    (float)pr.Start, (float)pr.Sweep, false, sp); break;
            case PrimitiveKind.Text when pts.Count == 1 && !string.IsNullOrEmpty(pr.Text):
                using (var tf = new SKFont(font.Typeface, (float)pr.TextHeight) { Subpixel = true })
                    DrawLabelUnmirrored(c, pr.Text, pts[0].X, pts[0].Y, tf, fill, mirror);
                break;
        }
        stroke.StrokeWidth = oldW;
    }

    // ---------- implantation d'armoire ----------

    // Une projection par vue, mémorisée tant que le contexte, les anomalies et la vue ne changent pas (le contexte est recréé à chaque révision du document).
    private readonly Dictionary<EntityId, (LayoutContext Ctx, LayoutReport Report, LayoutView View, LayoutScene Scene)> _layoutScenes = new();

    /// <summary>Vues d'implantation du folio : primitives transitoires de <see cref="LayoutProjector"/>, dessinées par le chemin des formes et textes ordinaires.</summary>
    private void DrawLayout(SKCanvas c, EntityId folioId, Theme th, double px, Camera cam, RenderOptions o, Rect2 visible)
    {
        if (o.Layout is not { } svc) return;
        var views = _doc.EntitiesOf(folioId).OfType<LayoutView>().OrderBy(v => v.Id.Value).ToList();
        if (views.Count == 0) return;
        var ctx = svc.Context;
        var report = svc.Report;
        foreach (var v in views)
        {
            if (!_layoutScenes.TryGetValue(v.Id, out var cached) || !ReferenceEquals(cached.Ctx, ctx) || !ReferenceEquals(cached.Report, report) || cached.View != v)
                _layoutScenes[v.Id] = cached = (ctx, report, v, LayoutProjector.Project(v, ctx, report, svc.DuctFill, svc.ShownRoutes));
            var face = cached.Scene.Hits.Where(h => h.Source == v.Id).Select(h => h.PaperBounds).DefaultIfEmpty(Rect2.Empty).First();
            if (!face.IsEmpty && !face.Inflate(20).Intersects(visible)) continue;      // hors du champ (cotes hors-tout à moins de 20 mm de la face)
            foreach (var p in cached.Scene.Primitives)
                DrawEntity(c, p, th, px, cam, o, p is GraphicShape { Stroke.Color: LayoutProjector.IssueColor } or TextItem { Color: LayoutProjector.IssueColor } ? th.Pin : null);
        }
        // nomenclature d'implantation du folio (même tableau qu'à l'impression), mémorisée tant que le contexte et les vues ne changent pas
        if (_doc.Get<Folio>(folioId) is { } folio)
        {
            if (!_layoutLists.TryGetValue(folioId, out var list) || !ReferenceEquals(list.Ctx, ctx) || !list.Views.SequenceEqual(views))
                _layoutLists[folioId] = list = (ctx, views, LayoutProjector.ProjectList(folio, views, ctx));
            foreach (var p in list.Scene)
                DrawEntity(c, p, th, px, cam, o, null);
        }
    }

    private readonly Dictionary<EntityId, (LayoutContext Ctx, List<LayoutView> Views, ValueList<FolioEntity> Scene)> _layoutLists = new();

    private void DrawLayoutSelection(SKCanvas c, EntityId folioId, EntityId id, Theme th, double px)
    {
        var b = _index.BoundsIn(folioId, id);
        if (b.IsEmpty) return;
        b = b.Inflate(1.2);
        using var fill = Fill(th.Accent.WithAlpha(28));
        using var line = Stroke(th.Accent, 0.25, px, dashed: true);
        var r = SKRect.Create((float)b.X, (float)b.Y, (float)b.Width, (float)b.Height);
        c.DrawRect(r, fill);
        c.DrawRect(r, line);
    }

    // ---------- connectivité (résultat du moteur de potentiels) ----------

    /// <summary>Jonctions (disque plein) et broches non connectées (petite croix fine) du folio, d'après <see cref="RenderOptions.Potentials"/>.</summary>
    private void DrawConnectivity(SKCanvas c, EntityId folioId, Theme th, double px, RenderOptions o)
    {
        if (o.Potentials is not { } pr) return;
        if (o.ShowJunctions)
        {
            float r = (float)Math.Max(DrawPlacement.JunctionRadius, 2.5 * px);
            // disque de la couleur de la classe du fil qui y aboutit (rouge sur la commande AC, bleu sur le neutre…), sinon couleur de fil du thème
            List<Wire>? wires = null;
            foreach (var j in pr.JunctionsOf(folioId))
            {
                wires ??= _doc.EntitiesOf(folioId).OfType<Wire>().Where(w => w.Points.Count >= 2).ToList();
                var at = wires.FirstOrDefault(w => w.Points[0].DistanceTo(j) < 1e-6 || w.Points[^1].DistanceTo(j) < 1e-6);
                c.DrawCircle((float)j.X, (float)j.Y, r, Brush(at != null ? WirePen(at, th, px).Color : th.Wire));
            }
        }
        if (o.ShowUnconnectedPins)
        {
            // marqueur discret : trait d'1 px, demi-diagonale de 0,5 mm (au moins 2 px)
            var pen = Pen(th.Pin, 0, px);
            float h = (float)Math.Max(0.5, 2 * px);
            foreach (var issue in pr.Issues)
            {
                if (issue.Kind != IssueKind.UnconnectedPin || issue.FolioId != folioId) continue;
                if (_doc.Get(issue.Subject.Entity) is not SymbolInstance s || _index.Catalog.Find(s.SymbolKey)?.Pin(issue.Subject.Pin) is not { } pin) continue;
                var w = s.Transform.Apply(pin.Position);
                float x = (float)w.X, y = (float)w.Y;
                c.DrawLine(x - h, y - h, x + h, y + h, pen);
                c.DrawLine(x - h, y + h, x + h, y - h, pen);
            }
        }
    }

    // ---------- sélection et outils ----------

    /// <summary>Tracé d'un potentiel : fils du folio repassés en trait épais, broches marquées d'un disque (couleur <see cref="TraceHighlight.Color"/>).</summary>
    private void DrawTrace(SKCanvas c, EntityId folioId, TraceHighlight trace, double px)
    {
        using var line = Stroke(TraceHighlight.Color, Math.Max(0.7, 3 * px), px);   // au moins 3 px : lisible à tout zoom
        line.StrokeCap = SKStrokeCap.Round;
        line.StrokeJoin = SKStrokeJoin.Round;
        foreach (var id in trace.Wires)
        {
            if (_doc.Get<Wire>(id) is not { } w || w.FolioId != folioId || w.Points.Count < 2) continue;
            using var path = new SKPath();
            path.MoveTo((float)w.Points[0].X, (float)w.Points[0].Y);
            for (int i = 1; i < w.Points.Count; i++) path.LineTo((float)w.Points[i].X, (float)w.Points[i].Y);
            c.DrawPath(path, line);
        }
        using var dot = Fill(TraceHighlight.Color);
        foreach (var n in trace.Pins)
            if (_doc.Get<SymbolInstance>(n.Entity) is { } s && s.FolioId == folioId && _index.Catalog.Find(s.SymbolKey)?.Pin(n.Pin) is { } cp)
            {
                var p = s.Transform.Apply(cp.Position);
                c.DrawCircle((float)p.X, (float)p.Y, (float)Math.Max(1.0, 3 * px), dot);
            }
    }

    /// <summary>Simulation : fils sous tension en rouge épais, court-circuit en violet pointillé, cadre vert autour des charges alimentées, orange autour des organes actionnés ou bobines excitées.</summary>
    private void DrawSimulation(SKCanvas c, EntityId folioId, SimulationHighlight sim, double px)
    {
        void Wires(IReadOnlySet<EntityId> ids, SKColor color, bool dashed)
        {
            using var line = Stroke(color, Math.Max(0.6, 2.5 * px), px);
            line.StrokeCap = SKStrokeCap.Round;
            line.StrokeJoin = SKStrokeJoin.Round;
            if (dashed) line.PathEffect = SKPathEffect.CreateDash(new[] { (float)(6 * px), (float)(4 * px) }, 0);
            foreach (var id in ids)
            {
                if (_doc.Get<Wire>(id) is not { } w || w.FolioId != folioId || w.Points.Count < 2) continue;
                using var path = new SKPath();
                path.MoveTo((float)w.Points[0].X, (float)w.Points[0].Y);
                for (int i = 1; i < w.Points.Count; i++) path.LineTo((float)w.Points[i].X, (float)w.Points[i].Y);
                c.DrawPath(path, line);
            }
        }
        void Frames(IReadOnlySet<EntityId> ids, SKColor color, double grow)
        {
            using var pen = Stroke(color, Math.Max(0.4, 2 * px), px);
            foreach (var id in ids)
                if (_doc.Get<SymbolInstance>(id) is { } s && s.FolioId == folioId && EntityGeometry.Bounds(s, _index.Catalog) is { } b)
                    c.DrawRoundRect(new SKRect((float)(b.X - grow), (float)(b.Y - grow), (float)(b.Right + grow), (float)(b.Bottom + grow)), 1, 1, pen);
        }
        Wires(sim.LiveWires, SimulationHighlight.Live, false);
        Wires(sim.ShortWires, SimulationHighlight.Short, true);
        Frames(sim.Actuated, SimulationHighlight.ActuatedColor, 2.5);
        Frames(sim.Powered, SimulationHighlight.PoweredColor, 1.2);
    }

    private void DrawSelection(SKCanvas c, FolioEntity e, Theme th, double px)
    {
        if (e is GraphicShape or Wire) DrawEntity(c, e, th, px, new Camera(), new RenderOptions { ShowPinLabels = false, ShowTags = false }, th.Accent);
        var b = _index.BoundsOf(e.Id);
        if (b.IsEmpty) return;
        b = b.Inflate(1.2);
        using var fill = Fill(th.Accent.WithAlpha(28));
        using var line = Stroke(th.Accent, 0.25, px, dashed: true);
        var r = SKRect.Create((float)b.X, (float)b.Y, (float)b.Width, (float)b.Height);
        c.DrawRect(r, fill);
        c.DrawRect(r, line);
    }

    private void DrawTool(SKCanvas c, Tool tool, Theme th, double px, RenderOptions o)
    {
        foreach (var s in tool.Preview)
        {
            var g = new GraphicShape
            {
                Id = default, FolioId = default, Kind = s.Kind, Points = s.Points, Radius = s.Radius, StartAngle = s.Start, SweepAngle = s.Sweep,
                Stroke = new Stroke(0.35, s.Color, s.Dashed ? DashStyle.Dash : DashStyle.Solid),
            };
            DrawShape(c, g, th, px, th.Accent);
        }
        if (tool.PreviewLabel is { Length: > 0 } label && tool.PreviewLabelAt is { } at)
        {
            var font = new SKFont(_face, (float)(11 * px)) { Subpixel = true };
            using var paint = Fill(th.Accent);
            Txt(c, label, (float)at.X, (float)at.Y, SKTextAlign.Left, font, paint);
            font.Dispose();
        }
        if (tool.GhostSymbol is { } ghost)
            DrawSymbol(c, ghost, th, px, new Camera(), new RenderOptions { ShowPinLabels = false, ShowTags = false }, th.Accent, 0.7f);
        if (tool.Marquee is { } m)
        {
            using var fill = Fill((tool.MarqueeCrossing ? new SKColor(0x2E, 0xA0, 0x43) : th.Accent).WithAlpha(30));
            using var line = Stroke(tool.MarqueeCrossing ? new SKColor(0x2E, 0xA0, 0x43) : th.Accent, 0.25, px, dashed: tool.MarqueeCrossing);
            var r = SKRect.Create((float)m.X, (float)m.Y, (float)m.Width, (float)m.Height);
            c.DrawRect(r, fill);
            c.DrawRect(r, line);
        }
        if (tool.CurrentSnap is { Kind: not SnapKind.None and not SnapKind.Grid } sn)
        {
            using var p = Stroke(new SKColor(0xE6, 0x7E, 0x00), 0.3, px);
            double h = 8 * px / 2;
            float x = (float)sn.Point.X, y = (float)sn.Point.Y, d = (float)h;
            switch (sn.Kind)
            {
                case SnapKind.Endpoint: c.DrawRect(SKRect.Create(x - d, y - d, 2 * d, 2 * d), p); break;
                case SnapKind.Midpoint: c.DrawLine(x - d, y + d, x, y - d, p); c.DrawLine(x, y - d, x + d, y + d, p); c.DrawLine(x + d, y + d, x - d, y + d, p); break;
                case SnapKind.Center: c.DrawCircle(x, y, d, p); break;
                case SnapKind.Pin: c.DrawCircle(x, y, d, p); c.DrawLine(x - d, y, x + d, y, p); c.DrawLine(x, y - d, x, y + d, p); break;
            }
        }
    }

    // ---------- règles graduées ----------

    /// <summary>Épaisseur des règles (px).</summary>
    public const int RulerSize = 18;

    /// <summary>
    /// Règles graduées en haut et à gauche, en coordonnées écran (jamais dans le cache de contenu, qui se décale au pan) : graduations en
    /// mm du folio (pas 1-2-5 × 10ⁿ, au moins 6 px entre deux traits), libellés tous les 5 ou 10 pas, limitées à l'étendue de la feuille.
    /// Sans effet si <see cref="RenderOptions.ShowRulers"/> est faux.
    /// </summary>
    public void RenderRulers(SKCanvas canvas, int widthPx, int heightPx, EntityId folioId, Camera cam, RenderOptions? options = null)
    {
        options ??= new RenderOptions();
        if (!options.ShowRulers || widthPx <= 0 || heightPx <= 0 || _doc.Get<Folio>(folioId) is not { } f) return;
        var th = options.Theme;
        float s = (float)options.DeviceScale, rs = RulerSize * s;   // règles en pixels logiques
        double minor = 1;
        foreach (var m in new[] { 1d, 2, 5, 10, 20, 50, 100, 200, 500, 1000 }) { minor = m; if (m * cam.Zoom >= 6 * s) break; }
        int labelEvery = minor is 2 or 20 or 200 ? 5 : 10;
        using var band = Fill(th.Background);
        using var ink = new SKPaint { Color = th.Muted, Style = SKPaintStyle.Stroke, StrokeWidth = s, IsAntialias = false };
        using var font = new SKFont(_face, 9 * s);
        using var text = new SKPaint { Color = th.Muted, IsAntialias = true };
        canvas.Save();
        canvas.DrawRect(0, 0, widthPx, rs, band);
        canvas.DrawRect(0, 0, rs, heightPx, band);
        canvas.DrawLine(0, rs - (0.5f * s), widthPx, rs - (0.5f * s), ink);
        canvas.DrawLine(rs - (0.5f * s), 0, rs - (0.5f * s), heightPx, ink);
        var view = cam.VisibleWorld(widthPx, heightPx);
        long i0 = (long)Math.Ceiling(Math.Max(view.X, 0) / minor), i1 = (long)Math.Floor(Math.Min(view.Right, f.Width) / minor);
        for (long i = i0; i <= i1 && i - i0 < 5000; i++)
        {
            float x = (float)Math.Round(cam.WorldToView(new Point2(i * minor, 0)).X) + 0.5f;
            if (x < rs) continue;
            bool major = i % labelEvery == 0;
            canvas.DrawLine(x, rs - ((major ? 10 : 4) * s), x, rs, ink);
            if (major) canvas.DrawText(FormattableString.Invariant($"{i * minor:0}"), x + (2 * s), 9 * s, font, text);
        }
        long j0 = (long)Math.Ceiling(Math.Max(view.Y, 0) / minor), j1 = (long)Math.Floor(Math.Min(view.Bottom, f.Height) / minor);
        for (long j = j0; j <= j1 && j - j0 < 5000; j++)
        {
            float y = (float)Math.Round(cam.WorldToView(new Point2(0, j * minor)).Y) + 0.5f;
            if (y < rs) continue;
            bool major = j % labelEvery == 0;
            canvas.DrawLine(rs - ((major ? 10 : 4) * s), y, rs, y, ink);
            if (major)
            {
                canvas.Save();
                canvas.RotateDegrees(-90, 9 * s, y - (2 * s));
                canvas.DrawText(FormattableString.Invariant($"{j * minor:0}"), 9 * s, y - (2 * s), font, text);
                canvas.Restore();
            }
        }
        canvas.DrawRect(0, 0, rs, rs, band);
        canvas.Restore();
    }

    // ---------- export raster ----------

    /// <summary>Rend le folio en PNG (tests, vignettes, export d'image). Cadre toute la feuille si <paramref name="cam"/> est nul.</summary>
    public byte[] RenderPng(EntityId folioId, int widthPx, int heightPx, Camera? cam = null, RenderOptions? options = null, Selection? selection = null, Tool? tool = null)
    {
        var folio = _doc.Get<Folio>(folioId) ?? throw new InvalidOperationException("folio inconnu");
        cam ??= new Camera();
        if (cam.Zoom == 3 && cam.Origin.X == 0 && cam.Origin.Y == 0) cam.Fit(new Rect2(0, 0, folio.Width, folio.Height), widthPx, heightPx, 12);
        using var bmp = new SKBitmap(widthPx, heightPx);
        using (var canvas = new SKCanvas(bmp))
        {
            Render(canvas, widthPx, heightPx, folioId, cam, options, selection, tool);
            RenderRulers(canvas, widthPx, heightPx, folioId, cam, options);
        }
        using var img = SKImage.FromBitmap(bmp);
        using var data = img.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }
}
