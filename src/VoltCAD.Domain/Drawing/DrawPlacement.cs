using System.Text;
using VoltCAD.Domain.CrossRef;
using VoltCAD.Domain.Entities;
using VoltCAD.Domain.Geometry;

namespace VoltCAD.Domain.Drawing;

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

    /// <summary>Numéro de fil : milieu du plus long segment ; au-dessus d'un segment horizontal (centré), à droite d'un segment vertical. Nul si moins de 2 points.</summary>
    public static (Point2 Position, bool Horizontal)? WireNumber(Wire w)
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
        double mx = (pts[best].X + pts[best + 1].X) / 2, my = (pts[best].Y + pts[best + 1].Y) / 2;
        bool horizontal = Math.Abs(pts[best].Y - pts[best + 1].Y) <= Math.Abs(pts[best].X - pts[best + 1].X);
        return horizontal ? (new Point2(mx, my - 0.8), true) : (new Point2(mx + 0.8, my + 0.8), false);
    }

    /// <summary>Repère d'un symbole : à gauche de sa boîte, aligné à droite, centré verticalement sur la boîte.</summary>
    public static Point2 TagPosition(Rect2 bounds) => new(bounds.X - 1.5, bounds.Center.Y + (TagHeight * 0.35));

    /// <summary>Emplacement de la bobine d'un contact : sous le repère, aligné à droite (convention usuelle des folios).</summary>
    public static Point2 ContactXrefPosition(Rect2 bounds) => new(bounds.X - 1.5, TagPosition(bounds).Y + SmallHeight + 0.8);

    /// <summary>Renvoi à côté d'un renvoi de potentiel.</summary>
    public static Point2 SideXrefPosition(Rect2 bounds) => new(bounds.Right + 1.2, bounds.Y + 3.5);

    /// <summary>
    /// Point bas-gauche (repère local du symbole) du numéro d'une borne, texte jamais miroité : à droite du conducteur pour une borne
    /// en haut (sous l'extrémité) ou en bas (au-dessus), au-dessus du conducteur pour une borne latérale (côté intérieur). Le côté est
    /// évalué tel qu'il apparaît à l'écran (miroir compris), pour que le texte ne chevauche jamais le conducteur.
    /// </summary>
    public static Point2 PinLabelAnchor(Rect2 symbolBounds, Point2 pin, string label, bool mirror)
    {
        const double gap = 0.7, eps = 1e-6;
        double s = mirror ? -1 : 1, h = PinLabelHeight, w = label.Length * h * CharWidthRatio;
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
    public static CoilXrefTable CoilXrefs(CoilEntry e, Rect2 bounds)
    {
        var rows = new List<(string A, string B, ContactKind? Kind, string Loc)>();
        foreach (var k in e.Contacts)
        {
            var loc = CrossRefText.Location(k.Location);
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
        double y = bounds.Bottom + 3.4;
        for (int n = 0; n < rows.Count; n++, y += XrefRowPitch)
        {
            if (n == MaxXrefLines) { texts.Add(new XrefCell("…", new Point2(colA, y), true)); break; }
            var (a, b, kind, loc) = rows[n];
            if (a.Length > 0) texts.Add(new XrefCell(a, new Point2(colA, y), true));
            if (kind is { } kd) Glyph(lines, kd, glyph, y - (h * 0.36));
            if (b.Length > 0) texts.Add(new XrefCell(b, new Point2(colB, y), false));
            texts.Add(new XrefCell(loc, new Point2(colLoc, y), false));
        }
        return new CoilXrefTable(texts, lines);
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

    /// <summary>Cadre : deux rectangles, repères de colonnes (1…N) et de rangées (A…), à partir de <see cref="FolioFrame"/>.</summary>
    public static ValueList<DrawItem> Frame(Folio f)
    {
        var fr = FolioFrame.Of(f);
        double m = FolioFrame.OuterMargin, inner = FolioFrame.InnerMargin;
        var items = new List<DrawItem>();
        DrawItem Line(double x1, double y1, double x2, double y2) => new DrawLine(LayerFrame, InkColor, FrameWidth, DashStyle.Solid, new Point2(x1, y1), new Point2(x2, y2));
        DrawItem Rect(Rect2 r) => new DrawPolyline(LayerFrame, InkColor, FrameWidth, DashStyle.Solid,
            ValueList.Of(new Point2(r.X, r.Y), new Point2(r.Right, r.Y), new Point2(r.Right, r.Bottom), new Point2(r.X, r.Bottom)), true, false);
        DrawItem Label(string t, double x, double y) => new DrawText(LayerFrame, InkColor, 0, DashStyle.Solid, new Point2(x, y), t, FrameTextHeight, 0, TextAnchor.BottomCenter, false);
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

/// <summary>Texte du tableau de contacts : point de la ligne de base, à gauche ou à droite selon <paramref name="AlignRight"/>.</summary>
public readonly record struct XrefCell(string Text, Point2 Position, bool AlignRight);

/// <summary>Tableau de contacts sous une bobine : textes alignés en colonnes et traits des pictogrammes NO/NF.</summary>
public sealed record CoilXrefTable(IReadOnlyList<XrefCell> Texts, IReadOnlyList<(Point2 A, Point2 B)> Lines);
