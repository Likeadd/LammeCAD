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
    public const double TagHeight = 3, SmallHeight = 2.2, PinLabelHeight = 1.8, JunctionRadius = 1.0, LineSpacing = 1.2;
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

    /// <summary>Repère d'un symbole : à gauche de sa boîte, aligné à droite.</summary>
    public static Point2 TagPosition(Rect2 bounds) => new(bounds.X - 1.2, bounds.Y + 3.5);

    /// <summary>Renvoi à côté d'un contact ou d'un renvoi de potentiel.</summary>
    public static Point2 SideXrefPosition(Rect2 bounds) => new(bounds.Right + 1.2, bounds.Y + 3.5);

    /// <summary>Contacts sous la bobine (au plus <see cref="MaxXrefLines"/>, puis « … »), du haut vers le bas.</summary>
    public static IReadOnlyList<(string Text, Point2 Position)> CoilXrefs(CoilEntry e, Rect2 bounds)
    {
        var list = new List<(string, Point2)>();
        double y = bounds.Bottom + 3.2;
        int n = 0;
        foreach (var k in e.Contacts)
        {
            if (n++ == MaxXrefLines) { list.Add(("…", new Point2(bounds.X, y))); break; }
            list.Add((CrossRefText.Contact(k), new Point2(bounds.X, y)));
            y += 2.8;
        }
        return list;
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
