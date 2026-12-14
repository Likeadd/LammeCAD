using System.Text;
using LammeCAD.Domain.CrossRef;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Symbols;

namespace LammeCAD.Domain.Drawing;

/// <summary>
/// Calculs de placement partagés par l'écran (<c>SceneRenderer</c>) et le papier (<see cref="FolioDrawingBuilder"/>) : une seule source des positions
/// (numéro de fil, renvois croisés, repères, cadre, texte multi-ligne), pour que les deux ne divergent jamais.
/// </summary>
public static class DrawPlacement
{
    /// <summary>Couleurs sémantiques : le moteur de rendu les remplace par celles de son thème (encre, fil, discret).</summary>
    public const uint InkColor = 0xFF000000, WireColor = 0xFF1F2FBF, MutedColor = 0xFF666666;

    public const double WireWidth = 0.4, SymbolWidth = 0.35, FrameWidth = 0.35, FrameTextHeight = 2.6;
    /// <summary>Hauteurs de texte (mm) : repère ≈ 3,5, numéros de bornes et renvois 2,5 (lisibilité d'un folio imprimé en A3).</summary>
    public const double TagHeight = 3.5, SmallHeight = 2.5, PinLabelHeight = 2.5, JunctionRadius = 0.8, LineSpacing = 1.2;
    /// <summary>Trait des pictogrammes du tableau de contacts sous les bobines.</summary>
    public const double XrefGlyphWidth = 0.25;
    /// <summary>Pas vertical (mm) des lignes du tableau de contacts sous les bobines.</summary>
    public const double XrefRowPitch = 3.2;
    /// <summary>Largeur moyenne d'un caractère rapportée à sa hauteur (Arial ; chiffres à chasse fixe).</summary>
    public const double CharWidthRatio = 0.6;
    public const int MaxXrefLines = 12;

    public const string LayerFrame = "VC_FRAME", LayerWireNumber = "VC_WIRENUM", LayerXref = "VC_XREF", LayerJunction = "VC_JUNCTION", LayerLayout = "VC_LAYOUT";

    /// <summary>Calques système du dessin (noms réservés) : un calque utilisateur de même nom exact est renommé par <see cref="UserLayer"/>.</summary>
    public static readonly IReadOnlySet<string> SystemLayers = new HashSet<string>(StringComparer.Ordinal)
        { LayerFrame, LayerWireNumber, LayerXref, LayerJunction, LayerLayout, TitleBlocks.Layer };

    /// <summary>Nom de calque d'un élément utilisateur : préfixé « Utilisateur » s'il coïncide avec un calque système (jamais fusionné avec lui).</summary>
    public static string UserLayer(string? layer)
    {
        var l = layer ?? "";
        return SystemLayers.Contains(l) ? "Utilisateur " + l : l;
    }

    /// <summary>Texte sur une ligne : contrôles retirés (une seule ligne, jamais de saut).</summary>
    public static string OneLine(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var sb = new StringBuilder(s.Length);
        foreach (var ch in s) if (!char.IsControl(ch)) sb.Append(ch);
        return sb.ToString();
    }

    /// <summary>Découpage d'un texte multi-ligne (CR, LF, CRLF) ; lignes vides conservées (elles décalent), contrôles retirés.</summary>
    public static IReadOnlyList<string> SplitLines(string? s) =>
        (s ?? "").Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n').Select(OneLine).ToList();

    /// <summary>Position et angle d'un texte posé : décalage (dx, dy) de la ligne de base à gauche, pivoté de l'angle (comme le rendu écran).</summary>
    public static (Point2 Origin, double Dx, double Dy) TextOrigin(TextItem t)
    {
        var box = EntityGeometry.TextBox(t with { Angle = 0, Position = new Point2(0, 0) });
        return (t.Position, box.X, box.Bottom - (t.Height * 0.2));
    }

    /// <summary>Point de la ligne de base d'une ligne de texte : origine + R(angle) · (dx, dy + k · interligne).</summary>
    public static Point2 TextLinePoint(TextItem t, int line)
    {
        var (o, dx, dy) = TextOrigin(t);
        double y = dy + (line * t.Height * LineSpacing);
        double rad = t.Angle * Math.PI / 180, c = Math.Cos(rad), s = Math.Sin(rad);
        return new Point2(o.X + (dx * c) - (y * s), o.Y + (dx * s) + (y * c));
    }

    /// <summary>Distance minimale (mm) entre le pied d'un numéro de fil et un nœud (jonction, extrémité de fil) : en deçà, le numéro glisse le long du segment.</summary>
    public const double WireNumberClearance = 3.0;

    /// <summary>Fractions du plus long segment essayées, dans l'ordre, pour poser un numéro de fil loin des nœuds (milieu d'abord).</summary>
    private static readonly double[] WireNumberSlots = { 0.5, 0.3, 0.7, 0.2, 0.8 };

    /// <summary>Numéro de fil sans connaissance des nœuds voisins : milieu du plus long segment (<see cref="WireNumber(Wire, WireNodes?)"/>).</summary>
    public static (Point2 Position, bool Horizontal)? WireNumber(Wire w) => WireNumber(w, null);

    /// <summary>
    /// Numéro de fil : sur le plus long segment, au milieu sauf si un nœud du folio (<paramref name="nodes"/> : extrémités des fils, donc jonctions et dérivations)
    /// est à moins de <see cref="WireNumberClearance"/> ; il glisse alors au 3/10, 7/10, 2/10 ou 8/10 du segment (premier emplacement dégagé, sinon le plus
    /// dégagé). Au-dessus d'un segment horizontal (centré), à droite d'un segment vertical. Nul si moins de 2 points. Placement partagé écran / papier.
    /// </summary>
    public static (Point2 Position, bool Horizontal)? WireNumber(Wire w, WireNodes? nodes)
    {
        var pts = w.Points;
        int best = 0;
        double len = -1;
        for (int k = 0; k + 1 < pts.Count; k++)
        {
            double l = pts[k].DistanceTo(pts[k + 1]);
            if (l > len) { len = l; best = k; }
        }
        if (len < 0) return null;
        Point2 a = pts[best], z = pts[best + 1];
        Point2 At(double t) => new(a.X + ((z.X - a.X) * t), a.Y + ((z.Y - a.Y) * t));
        var foot = At(0.5);
        if (nodes != null && nodes.Nearest(foot) < WireNumberClearance)
        {
            double bestGap = -1;
            foreach (var t in WireNumberSlots)
            {
                var p = At(t);
                double gap = nodes.Nearest(p);
                if (gap >= WireNumberClearance) { foot = p; break; }
                if (gap > bestGap) { bestGap = gap; foot = p; }
            }
        }
        bool horizontal = Math.Abs(a.Y - z.Y) <= Math.Abs(a.X - z.X);
        return horizontal ? (new Point2(foot.X, foot.Y - 0.8), true) : (new Point2(foot.X + 0.8, foot.Y + 0.8), false);
    }

    /// <summary>
    /// Libellés des symboles de borne liés à une borne (P20, M1) : désignation complète (« -X1:1 ») si le symbole porte un repère, sinon le seul numéro
    /// (« :2 ») pour ne pas répéter le repère du bornier sur chaque borne voisine. Clé = symbole lié (premier niveau qui le vise).
    /// </summary>
    public static Dictionary<EntityId, string> TerminalLabels(IEnumerable<Entity> entities)
    {
        ArgumentNullException.ThrowIfNull(entities);
        var list = entities as IReadOnlyCollection<Entity> ?? entities.ToList();
        var strips = list.OfType<TerminalStrip>().ToDictionary(s => s.Id);
        var symbols = list.OfType<SymbolInstance>().ToDictionary(s => s.Id);
        var map = new Dictionary<EntityId, string>();
        foreach (var t in list.OfType<Terminal>().OrderBy(t => t.Id.Value))
            for (int lv = 1; lv <= t.Levels.Count; lv++)
            {
                if (t.Levels[lv - 1]?.Symbol is not { } link || map.ContainsKey(link.Symbol) || !symbols.TryGetValue(link.Symbol, out var sym)) continue;
                var full = Terminals.TerminalNumbering.Designation(strips.GetValueOrDefault(t.StripId), t, lv);
                map[link.Symbol] = sym.Tag.Trim().Length > 0 ? full : full[full.IndexOf(':')..];
            }
        return map;
    }

    /// <summary>Repère d'un symbole : à gauche de sa boîte, aligné à droite, centré verticalement sur la boîte.</summary>
    public static Point2 TagPosition(Rect2 bounds) => TagPosition(bounds, TagHeight);

    /// <summary>
    /// Attributs de définition de symbole (éditeur de symboles) : position imposée, en repère local du symbole (« x;y », mm), du point bas-droite
    /// du repère (<see cref="TagTextKey"/>) et du point bas-gauche du numéro d'une borne (<see cref="PinTextPrefix"/> + identifiant de la borne).
    /// Absente ou illisible : placement automatique.
    /// </summary>
    public const string TagTextKey = "text.tag", PinTextPrefix = "text.pin.";

    /// <summary>Point « x;y » lu dans <paramref name="attributes"/> ; nul si absent, illisible ou hors ±1000 mm.</summary>
    public static Point2? TextPoint(ValueMap attributes, string key)
    {
        if (!attributes.TryGetValue(key, out var raw)) return null;
        var parts = raw.Split(';');
        if (parts.Length != 2) return null;
        static bool N(string s, out double v) => double.TryParse(s.Trim().Replace(',', '.'), System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out v) && double.IsFinite(v) && Math.Abs(v) <= 1000;
        return N(parts[0], out var x) && N(parts[1], out var y) ? new Point2(x, y) : null;
    }

    /// <summary>Texte « x;y » d'un point (culture invariante), pour <see cref="TextPoint"/>.</summary>
    public static string TextPointText(Point2 p) =>
        string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{Math.Round(p.X, 3)};{Math.Round(p.Y, 3)}");

    /// <summary>Repère d'une instance : position imposée par la définition (transformée comme le symbole), sinon placement automatique sur la boîte.</summary>
    public static Point2 TagPosition(SymbolDefinition? def, SymbolInstance instance, Rect2 worldBounds, double height) =>
        def != null && TextPoint(def.Attributes, TagTextKey) is { } p ? instance.Transform.Apply(p) : TagPosition(worldBounds, height);

    /// <summary>Numéro de la borne <paramref name="pin"/> en repère local : position imposée par la définition, sinon placement automatique.</summary>
    public static Point2 PinLabelAnchor(SymbolDefinition def, ConnectionPoint pin, string label, bool mirror, double h) =>
        TextPoint(def.Attributes, PinTextPrefix + pin.Id) ?? PinLabelAnchor(def.Bounds(), pin.Position, label, mirror, h);

    /// <summary>Attribut de symbole : « 1 » masque son repère (symboles générés dont le repère est déjà écrit ailleurs, ex. voies d'automate).</summary>
    public const string HideTagKey = "tag.hidden";

    public static bool TagHidden(SymbolInstance s) => s.Attributes.TryGetValue(HideTagKey, out var v) && v.Trim() == "1";

    /// <summary>Repère de hauteur <paramref name="height"/> (réglage <see cref="TextSizes.Tag"/>).</summary>
    public static Point2 TagPosition(Rect2 bounds, double height) => new(bounds.X - 1.5, bounds.Center.Y + (height * 0.35));

    /// <summary>Emplacement de la bobine d'un contact : sous le repère, aligné à droite (convention usuelle des folios).</summary>
    public static Point2 ContactXrefPosition(Rect2 bounds) => new(bounds.X - 1.5, TagPosition(bounds).Y + SmallHeight + 0.8);

    /// <summary>Renvoi à côté d'un renvoi de potentiel.</summary>
    public static Point2 SideXrefPosition(Rect2 bounds) => new(bounds.Right + 1.2, bounds.Y + 3.5);

    /// <summary>
    /// Point bas-gauche (repère local du symbole) du numéro d'une borne, texte jamais miroité : à droite du conducteur pour une borne
    /// en haut (sous l'extrémité) ou en bas (au-dessus), au-dessus du conducteur pour une borne latérale (côté intérieur). Le côté est
    /// évalué tel qu'il apparaît à l'écran (miroir compris), pour que le texte ne chevauche jamais le conducteur.
    /// </summary>
    public static Point2 PinLabelAnchor(Rect2 symbolBounds, Point2 pin, string label, bool mirror) => PinLabelAnchor(symbolBounds, pin, label, mirror, PinLabelHeight);

    /// <summary>Numéro de borne de hauteur <paramref name="h"/> (réglage <see cref="TextSizes.PinLabel"/>).</summary>
    public static Point2 PinLabelAnchor(Rect2 symbolBounds, Point2 pin, string label, bool mirror, double h)
    {
        const double gap = 0.7, eps = 1e-6;
        double s = mirror ? -1 : 1, w = label.Length * h * CharWidthRatio;
        double x = s * pin.X, right = mirror ? -symbolBounds.X : symbolBounds.Right;
        double ax, ay;
        if (pin.Y <= symbolBounds.Y + eps) { ax = x + gap; ay = pin.Y + h + 0.3; }
        else if (pin.Y >= symbolBounds.Bottom - eps) { ax = x + gap; ay = pin.Y - 0.5; }
        else if (x >= right - eps) { ax = x - gap - w; ay = pin.Y - 0.5; }
        else { ax = x + gap; ay = pin.Y - 0.5; }
        return new Point2(s * ax, ay);
    }

    /// <summary>
    /// Tableau des contacts sous une bobine (au plus <see cref="MaxXrefLines"/> lignes, puis « … ») : une ligne par contact, un pôle de
    /// puissance par ligne ; colonnes alignées « borne, pictogramme NO/NF, borne, /folio.colonne », à droite de l'axe de la bobine
    /// (le conducteur qui part de A2 n'est jamais recouvert).
    /// </summary>
    public static CoilXrefTable CoilXrefs(CoilEntry e, Rect2 bounds, CrossRefFormat format = CrossRefFormat.SlashDot, LammeCAD.Domain.Dossier.FolioLabels? labels = null)
    {
        var rows = new List<(string A, string B, ContactKind? Kind, string Loc)>();
        foreach (var k in e.Contacts)
        {
            var loc = CrossRefText.Location(k.Location, format, labels);
            var pins = k.Pins;
            if (pins.Count == 0) rows.Add(("", "", null, loc));
            else if (k.Kind == ContactKind.Power && pins.Count % 2 == 0)
                for (int p = 0; p < pins.Count; p += 2) rows.Add((pins[p], pins[p + 1], k.Kind, loc));
            else if (pins.Count == 1) rows.Add((pins[0], "", k.Kind, loc));
            else rows.Add((pins[0], string.Join(k.Kind == ContactKind.Changeover ? "/" : "-", pins.Skip(1)), k.Kind, loc));
        }
        double axis = bounds.Center.X, h = SmallHeight, cw = h * CharWidthRatio;
        double colA = axis + 5.5, glyph = axis + 6.3, colB = glyph + 4.8;
        double colLoc = colB + (rows.Take(MaxXrefLines).Select(r => r.B.Length).DefaultIfEmpty(0).Max() * cw) + 1.6;
        var texts = new List<XrefCell>();
        var lines = new List<(Point2 A, Point2 B)>();
        double y = bounds.Bottom + 3.4, lastY = y;
        for (int n = 0; n < rows.Count; n++, y += XrefRowPitch)
        {
            lastY = y;
            if (n == MaxXrefLines) { texts.Add(new XrefCell("…", new Point2(colA, y), true)); break; }
            var (a, b, kind, loc) = rows[n];
            if (a.Length > 0) texts.Add(new XrefCell(a, new Point2(colA, y), true));
            if (kind is { } kd) Glyph(lines, kd, glyph, y - (h * 0.36));
            if (b.Length > 0) texts.Add(new XrefCell(b, new Point2(colB, y), false));
            texts.Add(new XrefCell(loc, new Point2(colLoc, y), false));
        }
        if (rows.Count == 0) return new CoilXrefTable(texts, lines);
        // Zone occupée, conducteur de A2 compris (axe) : un numéro de fil n'y est jamais posé (revue P20 macros, non traité).
        double right = colLoc + (rows.Take(MaxXrefLines).Select(r => r.Loc.Length).DefaultIfEmpty(1).Max() * cw) + 0.5;
        double left = axis - 0.5, top = bounds.Bottom;
        return new CoilXrefTable(texts, lines, new Rect2(left, top, right - left, lastY + 0.8 - top));
    }

    /// <summary>Zones des tableaux de contacts des bobines d'un folio (évitées par <see cref="WireNumber(Wire, WireNodes?)"/>, écran et papier).</summary>
    public static IEnumerable<Rect2> CoilXrefZones(IEnumerable<SymbolInstance> onFolio, ISymbolCatalog symbols, CrossReferences xr)
    {
        ArgumentNullException.ThrowIfNull(onFolio);
        ArgumentNullException.ThrowIfNull(symbols);
        ArgumentNullException.ThrowIfNull(xr);
        foreach (var i in onFolio)
        {
            if (symbols.Find(i.SymbolKey)?.Role != SymbolRole.Coil) continue;
            if (xr.ForSymbol(i.Id) is not { } e || e.Coil != i.Id || e.Contacts.Count == 0) continue;
            if (CoilXrefs(e, EntityGeometry.SymbolBounds(i, symbols), xr.Format, xr.Labels).Zone is { } z) yield return z;
        }
    }

    /// <summary>Pictogramme horizontal de 4 mm : NO (lame levée), NF (lame croisant le crochet), inverseur (les deux contacts fixes).</summary>
    private static void Glyph(List<(Point2, Point2)> l, ContactKind k, double x, double y)
    {
        Point2 P(double dx, double dy) => new(x + dx, y + dy);
        l.Add((P(0, 0), P(1.2, 0)));
        l.Add((P(2.8, 0), P(4, 0)));
        if (k is ContactKind.NormallyOpen or ContactKind.Power) { l.Add((P(1.2, 0), P(3, -1.2))); return; }
        l.Add((P(2.8, 0), P(2.8, -1.4)));
        l.Add((P(1.2, 0), P(3.2, -1.5)));
        if (k == ContactKind.Changeover) l.Add((P(2.4, -1.9), P(4, -1.9)));
    }

    /// <summary>
    /// Cadre, à partir de <see cref="FolioFrame"/> (la géométrie des colonnes, donc les renvois, ne dépend pas du style) : style
    /// <see cref="FolioFrameStyle.Grid"/> = deux rectangles, colonnes (1…N) et rangées (A…) ; style <see cref="FolioFrameStyle.Columns"/> = bande
    /// de colonnes numérotées en haut, sans rangées (présentation usuelle des folios de schéma). Style : folio, sinon projet, sinon Grid.
    /// </summary>
    public static ValueList<DrawItem> Frame(Folio f, ProjectInfo? info = null)
    {
        var fr = FolioFrame.Of(f);
        double m = FolioFrame.OuterMargin, inner = FolioFrame.InnerMargin;
        var items = new List<DrawItem>();
        var th = DrawingThemes.Of(info);
        DrawItem Line(double x1, double y1, double x2, double y2) => new DrawLine(LayerFrame, th.Frame, FrameWidth, DashStyle.Solid, new Point2(x1, y1), new Point2(x2, y2));
        ValueList<Point2> Pts(Rect2 r) => ValueList.Of(new Point2(r.X, r.Y), new Point2(r.Right, r.Y), new Point2(r.Right, r.Bottom), new Point2(r.X, r.Bottom));
        DrawItem Rect(Rect2 r) => new DrawPolyline(LayerFrame, th.Frame, FrameWidth, DashStyle.Solid, Pts(r), true, false);
        DrawItem Label(string t, double x, double y) => new DrawText(LayerFrame, th.FrameText, 0, DashStyle.Solid, new Point2(x, y), t, FrameTextHeight, 0, TextAnchor.BottomCenter, false);
        var style = FolioFrameStyles.Of(f, info);
        if (style == FolioFrameStyle.Plain)
        {
            items.Add(Rect(fr.Inner));
            return items.ToValueList();
        }
        if (style == FolioFrameStyle.Columns)
        {
            // Bande de colonnes : entre le bord extérieur et le bord intérieur du haut, une case numérotée par colonne.
            if (th.FrameBand != 0) items.Add(new DrawPolyline(LayerFrame, th.FrameBand, 0, DashStyle.Solid, Pts(new Rect2(m, m, f.Width - (2 * m), inner - m)), true, true));
            items.Add(Rect(fr.Outer));
            items.Add(Line(m, inner, f.Width - m, inner));
            for (int i = 1; i <= fr.Columns; i++)
            {
                double x = fr.ColumnX(i);
                if (i > 1) items.Add(Line(x, m, x, inner));
                items.Add(Label(FolioFrame.ColumnLabel(i), x + (fr.ColumnWidth / 2), inner - ((inner - m - FrameTextHeight) / 2)));
            }
            return items.ToValueList();
        }
        if (th.FrameBand != 0)
            foreach (var band in new[] { new Rect2(m, m, f.Width - (2 * m), inner - m), new Rect2(m, f.Height - inner, f.Width - (2 * m), inner - m),
                         new Rect2(m, inner, inner - m, f.Height - (2 * inner)), new Rect2(f.Width - inner, inner, inner - m, f.Height - (2 * inner)) })
                items.Add(new DrawPolyline(LayerFrame, th.FrameBand, 0, DashStyle.Solid, Pts(band), true, true));
        items.Add(Rect(fr.Outer));
        items.Add(Rect(fr.Inner));
        for (int i = 1; i <= fr.Columns; i++)
        {
            double x = fr.ColumnX(i);
            if (i > 1) { items.Add(Line(x, m, x, inner)); items.Add(Line(x, f.Height - inner, x, f.Height - m)); }
            items.Add(Label(FolioFrame.ColumnLabel(i), x + (fr.ColumnWidth / 2), inner - 2));
        }
        for (int j = 1; j <= fr.Rows; j++)
        {
            double y = fr.RowY(j);
            if (j > 1) { items.Add(Line(m, y, inner, y)); items.Add(Line(f.Width - inner, y, f.Width - m, y)); }
            items.Add(Label(FolioFrame.RowLabel(j), m + 2.5, y + (fr.RowHeight / 2) + 1));
        }
        return items.ToValueList();
    }
}

/// <summary>Présentation du cadre d'un folio (dessin seulement : la grille des colonnes et les renvois sont identiques).</summary>
public enum FolioFrameStyle
{
    /// <summary>Deux rectangles, colonnes et rangées repérées sur les quatre côtés (défaut historique).</summary>
    Grid,
    /// <summary>Bande de colonnes numérotées en haut, sans rangées.</summary>
    Columns,
    /// <summary>Simple rectangle intérieur, sans repères : page de garde, liste des folios et nomenclature générées d'un projet avec palette.</summary>
    Plain,
}

/// <summary>Lecture du style de cadre : <see cref="Folio.Properties"/>, sinon <see cref="ProjectInfo.Settings"/>, sinon <see cref="FolioFrameStyle.Grid"/>.</summary>
public static class FolioFrameStyles
{
    public const string SettingKey = "frame.style";

    public static FolioFrameStyle? Parse(string? v) =>
        v?.Trim() is { Length: > 0 } t && char.IsAsciiLetter(t[0]) && Enum.TryParse<FolioFrameStyle>(t, true, out var s) && Enum.IsDefined(s) ? s : null;

    public static FolioFrameStyle Of(Folio f, ProjectInfo? info) =>
        (IsPlainGenerated(f, info) ? FolioFrameStyle.Plain : (FolioFrameStyle?)null)
        ?? Parse(f.Properties.TryGetValue(SettingKey, out var fv) ? fv : null)
        ?? Parse(info != null && info.Settings.TryGetValue(SettingKey, out var pv) ? pv : null)
        ?? FolioFrameStyle.Grid;

    /// <summary>
    /// Page de garde, liste des folios et nomenclature générées d'un projet avec palette : cadre sans grille de repérage (écran, PDF, impression).
    /// Un projet sans palette garde son cadre d'origine.
    /// </summary>
    public static bool IsPlainGenerated(Folio f, ProjectInfo? info) =>
        DrawingThemes.IsStyled(info) && Reports.EndFolioMarks.GroupOf(f) is { } g
        && Reports.EndFolioMarks.KindOf(g) is Reports.EndFolioKind.Cover or Reports.EndFolioKind.Summary or Reports.EndFolioKind.Bom;
}

/// <summary>
/// Hauteurs (mm) des textes générés, réglables par projet (<see cref="ProjectInfo.Settings"/>) : repère, numéro de fil, numéro de borne.
/// Valeur absente, illisible ou hors [<see cref="Min"/>, <see cref="Max"/>] : valeur par défaut (projets existants inchangés).
/// </summary>
public sealed record TextSizes(double Tag, double WireNumber, double PinLabel)
{
    public const string TagKey = "text.tag.height", WireNumberKey = "text.wirenumber.height", PinLabelKey = "text.pin.height";
    public const double Min = 1.0, Max = 10.0;

    public static readonly TextSizes Default = new(DrawPlacement.TagHeight, DrawPlacement.SmallHeight, DrawPlacement.PinLabelHeight);

    public static TextSizes Of(ProjectInfo? info) => info == null ? Default : From(info.Settings);

    public static TextSizes From(IReadOnlyDictionary<string, string>? settings) => settings == null ? Default
        : new(Read(settings, TagKey, Default.Tag), Read(settings, WireNumberKey, Default.WireNumber), Read(settings, PinLabelKey, Default.PinLabel));

    public static double? Parse(string? v) =>
        double.TryParse(v?.Trim().Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d)
        && double.IsFinite(d) && d >= Min && d <= Max ? d : null;

    private static double Read(IReadOnlyDictionary<string, string> s, string key, double def) => s.TryGetValue(key, out var v) ? Parse(v) ?? def : def;
}

/// <summary>Texte du tableau de contacts : point de la ligne de base, à gauche ou à droite selon <paramref name="AlignRight"/>.</summary>
public readonly record struct XrefCell(string Text, Point2 Position, bool AlignRight);

/// <summary>Tableau de contacts sous une bobine : textes alignés en colonnes et traits des pictogrammes NO/NF.</summary>
public sealed record CoilXrefTable(IReadOnlyList<XrefCell> Texts, IReadOnlyList<(Point2 A, Point2 B)> Lines, Rect2? Zone = null);

/// <summary>Nœuds d'un folio (extrémités de tous les fils : jonctions, dérivations, raccordements) indexés par cellule pour <see cref="DrawPlacement.WireNumber(Wire, WireNodes?)"/>.</summary>
public sealed class WireNodes
{
    private const double Cell = 4;
    private readonly Dictionary<(long, long), List<Point2>> _cells = new();

    public WireNodes(IEnumerable<Wire> wires)
    {
        ArgumentNullException.ThrowIfNull(wires);
        foreach (var w in wires)
        {
            if (w.Points.Count < 2) continue;
            Add(w.Points[0]);
            Add(w.Points[^1]);
        }
    }

    private readonly List<Rect2> _zones = new();

    /// <summary>Ajoute des zones interdites (tableaux de contacts) : un point à l'intérieur est à distance nulle d'un nœud.</summary>
    public WireNodes WithZones(IEnumerable<Rect2> zones)
    {
        ArgumentNullException.ThrowIfNull(zones);
        _zones.AddRange(zones);
        return this;
    }

    private static (long, long) Key(Point2 p) => ((long)Math.Floor(p.X / Cell), (long)Math.Floor(p.Y / Cell));

    private void Add(Point2 p)
    {
        if (!(double.IsFinite(p.X) && double.IsFinite(p.Y))) return;
        var k = Key(p);
        if (!_cells.TryGetValue(k, out var l)) _cells[k] = l = new List<Point2>();
        l.Add(p);
    }

    /// <summary>Distance au nœud le plus proche dans le voisinage immédiat (au-delà d'une cellule : <see cref="double.PositiveInfinity"/>).</summary>
    public double Nearest(Point2 p)
    {
        if (!(double.IsFinite(p.X) && double.IsFinite(p.Y))) return double.PositiveInfinity;
        foreach (var z in _zones) if (z.Contains(p)) return 0;
        var (cx, cy) = Key(p);
        double best = double.PositiveInfinity;
        for (long dx = -1; dx <= 1; dx++)
            for (long dy = -1; dy <= 1; dy++)
                if (_cells.TryGetValue((cx + dx, cy + dy), out var l))
                    foreach (var q in l) best = Math.Min(best, p.DistanceTo(q));
        return best;
    }
}
