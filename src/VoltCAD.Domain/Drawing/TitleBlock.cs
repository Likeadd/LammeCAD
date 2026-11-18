using System.Globalization;
using VoltCAD.Domain.Entities;
using VoltCAD.Domain.Geometry;

namespace VoltCAD.Domain.Drawing;

/// <summary>
/// Cellule de texte d'un cartouche. <see cref="Box"/> : (X, Y) = point d'ancrage (ligne de base) relatif au coin haut-gauche du cartouche.
/// Texte = <see cref="Label"/> + valeur du <see cref="Field"/> tronquée à <see cref="MaxChars"/> (« … ») ; sans champ, c'est un libellé (grisé).
/// </summary>
public sealed record TitleBlockCell(Rect2 Box, string Label, string Field, double TextHeight, bool Bold, TextAnchor Anchor, int MaxChars);

/// <summary>Modèle de cartouche. <see cref="Lines"/> : segments (X, Y, Width, Height) = de (X, Y) à (X + Width, Y + Height), relatifs au cartouche.</summary>
public sealed record TitleBlockTemplate(string Id, double Width, double Height, double RightOffset, double BottomOffset, ValueList<Rect2> Lines, ValueList<TitleBlockCell> Cells);

/// <summary>Cartouches intégrés (propres à VoltCAD) et dessin partagé par l'écran, le PDF, le DXF et l'impression.</summary>
public static class TitleBlocks
{
    public const string Layer = "VC_TITLEBLOCK";
    public const string SettingTemplate = "titleblock.template";
    public static readonly string[] UserFields = { "titleblock.company", "titleblock.drawnBy", "titleblock.checkedBy", "titleblock.date", "titleblock.projectNumber" };

    private static TitleBlockCell L(double x, double y, string label, double h = 2.2) => new(new Rect2(x, y, 0, 0), label, "", h, false, TextAnchor.BottomLeft, 0);
    private static TitleBlockCell V(double x, double y, string label, string field, double h, bool bold, TextAnchor a, int max) => new(new Rect2(x, y, 0, 0), label, field, h, bold, a, max);

    private static readonly Rect2[] StandardLines =
    {
        new(0, 9, 180, 0), new(120, 0, 0, 28), new(150, 9, 0, 19),
    };

    private static readonly TitleBlockCell[] StandardCells =
    {
        L(1.5, 3, "Projet"), V(3, 7.3, "", "project.name", 3.4, false, TextAnchor.BottomLeft, 34),
        V(123, 5.5, "Client : ", "project.client", 2.2, false, TextAnchor.BottomLeft, 24),
        L(1.5, 12, "Titre"), V(3, 22, "", "folio.title", 5, true, TextAnchor.BottomLeft, 24),
        L(122, 12, "Folio"), V(135, 22, "", "folio.number", 5, true, TextAnchor.BottomCenter, 0),
        L(152, 12, "Ind."), V(165, 22, "", "folio.revision", 3.4, false, TextAnchor.BottomCenter, 0),
    };

    /// <summary>Reproduit exactement le cartouche d'origine : 180 × 28 mm à 15 mm des bords bas et droit.</summary>
    public static TitleBlockTemplate Standard { get; } = new("standard", 180, 28, 15, 15, StandardLines.ToValueList(), StandardCells.ToValueList());

    /// <summary>180 × 40 : ajoute une rangée « Dessiné », « Vérifié », « Date », « Folio n/N ».</summary>
    public static TitleBlockTemplate Extended { get; } = new("extended", 180, 40, 15, 15,
        StandardLines.Concat(new Rect2[] { new(0, 28, 180, 0), new(45, 28, 0, 12), new(90, 28, 0, 12), new(135, 28, 0, 12) }).ToValueList(),
        StandardCells.Concat(new[]
        {
            L(1.5, 31, "Dessiné"), V(3, 37, "", "titleblock.drawnBy", 3.4, false, TextAnchor.BottomLeft, 20),
            L(46.5, 31, "Vérifié"), V(48, 37, "", "titleblock.checkedBy", 3.4, false, TextAnchor.BottomLeft, 20),
            L(91.5, 31, "Date"), V(93, 37, "", "titleblock.date", 3.4, false, TextAnchor.BottomLeft, 20),
            V(136.5, 37, "Folio ", "folio.of", 3.4, false, TextAnchor.BottomLeft, 12),
        }).ToValueList());

    /// <summary>Modèle choisi par <c>titleblock.template</c> (<c>standard</c> / <c>extended</c>) ; valeur absente ou illisible → <see cref="Standard"/>.</summary>
    public static TitleBlockTemplate Resolve(ProjectInfo? info) =>
        info != null && info.Settings.TryGetValue(SettingTemplate, out var v) && v.Trim().Equals("extended", StringComparison.OrdinalIgnoreCase) ? Extended : Standard;

    /// <summary>Champs : projet, client, titre (sinon nom), numéro, nombre de folios, indice (« - » si vide), saisies <c>titleblock.*</c>. Jamais l'horloge.</summary>
    public static ValueMap Fields(ProjectInfo? info, Folio folio, int folioCount)
    {
        ArgumentNullException.ThrowIfNull(folio);
        var inv = CultureInfo.InvariantCulture;
        var m = ValueMap.Empty
            .With("project.name", info?.Name ?? "").With("project.client", info?.Client ?? "")
            .With("folio.title", folio.Title.Length > 0 ? folio.Title : folio.Name)
            .With("folio.number", folio.Number.ToString(inv)).With("folio.count", folioCount.ToString(inv))
            .With("folio.of", folio.Number.ToString(inv) + "/" + folioCount.ToString(inv))
            .With("folio.revision", string.IsNullOrEmpty(folio.Revision) ? "-" : folio.Revision);
        foreach (var k in UserFields) m = m.With(k, info != null && info.Settings.TryGetValue(k, out var v) ? v : "");
        return m;
    }

    /// <summary>Troncature au nombre de caractères (« … » en dernier), sans métrique de police.</summary>
    public static string Fit(string s, int max) => max <= 0 || s.Length <= max ? s : s[..(max - 1)] + "…";

    /// <summary>Éléments du cartouche en coordonnées papier du folio (coin haut-gauche du cartouche à (W − droite − largeur, H − bas − hauteur)).</summary>
    public static ValueList<DrawItem> Draw(TitleBlockTemplate t, ValueMap fields, double folioW, double folioH)
    {
        ArgumentNullException.ThrowIfNull(t);
        double x = folioW - t.RightOffset - t.Width, y = folioH - t.BottomOffset - t.Height;
        var items = new List<DrawItem>();
        const double w = 0.35;
        items.Add(new DrawPolyline(Layer, DrawPlacement.InkColor, w, DashStyle.Solid,
            ValueList.Of(new Point2(x, y), new Point2(x + t.Width, y), new Point2(x + t.Width, y + t.Height), new Point2(x, y + t.Height)), true, false));
        foreach (var l in t.Lines)
            items.Add(new DrawLine(Layer, DrawPlacement.InkColor, w, DashStyle.Solid, new Point2(x + l.X, y + l.Y), new Point2(x + l.X + l.Width, y + l.Y + l.Height)));
        foreach (var c in t.Cells)
        {
            string text = c.Field.Length == 0 ? c.Label : c.Label + Fit(fields.TryGetValue(c.Field, out var v) ? v : "", c.MaxChars);
            text = DrawPlacement.OneLine(text);
            if (text.Length == 0) continue;
            items.Add(new DrawText(Layer, c.Field.Length == 0 ? DrawPlacement.MutedColor : DrawPlacement.InkColor, 0, DashStyle.Solid,
                new Point2(x + c.Box.X, y + c.Box.Y), text, c.TextHeight, 0, c.Anchor, c.Bold));
        }
        return items.ToValueList();
    }
}
