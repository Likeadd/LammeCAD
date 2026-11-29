using System.Globalization;
using VoltCAD.Domain.CrossRef;
using VoltCAD.Domain.Entities;
using VoltCAD.Domain.Geometry;
using VoltCAD.Domain.Tagging;
using VoltCAD.Domain.Terminals;

namespace VoltCAD.Domain.Reports;

/// <summary>Tableau neutre à dessiner : en-têtes, colonnes centrées, largeur utile maximale (caractères) de chaque colonne, lignes.</summary>
internal sealed record EndTable(IReadOnlyList<string> Headers, IReadOnlyList<bool> Centered, IReadOnlyList<int> MaxChars, IReadOnlyList<IReadOnlyList<string>> Rows);

/// <summary>
/// Dessin des folios de fin de dossier en primitives (mêmes règles que les autres folios générés : calque <c>gen.*</c>, identifiants
/// dérivés, régénération idempotente). Le cadre et le cartouche du projet sont ceux du rendu de tout folio : rien n'est redessiné ici.
/// </summary>
internal static class EndFolioDrawing
{
    private const double CharWidth = 2.5 * 0.6;
    private const double HeaderTop = FolioFrame.InnerMargin + 13, HeaderBottom = FolioFrame.InnerMargin + 30;

    private static string Fit(string s, int maxChars) => s.Length <= maxChars ? s : s[..Math.Max(0, maxChars - 1)] + "…";

    private static int Chars(double width, double charWidth = CharWidth) => Math.Max(1, (int)((width - 2) / charWidth));
    private const double CellHeight = 3, CellCharWidth = CellHeight * 0.6;

    /// <summary>
    /// Tableau quadrillé paginé : titre et en-têtes répétés sur chaque page, colonnes proportionnelles au contenu (bornées par
    /// <see cref="EndTable.MaxChars"/>), lignes tronquées par « … ». Retourne le nombre de pages (0 si aucune ligne et <paramref name="allowEmpty"/> faux).
    /// </summary>
    public static int DrawTable(PageBuilder b, string label, string nameBase, EndTable t, bool allowEmpty = false)
    {
        if (t.Rows.Count == 0 && !allowEmpty) return 0;
        double w = b.UsableWidth, x0 = b.X0, h = b.Options.RowHeight;
        // les lignes s'arrêtent au-dessus du cartouche (hauteur − 47 mm), plus haut que RowsPerPage ne le suppose
        int perPage = Math.Max(1, (int)Math.Floor((b.Options.Height - 47 - b.RowY(0)) / h)), n = t.Headers.Count;
        int pages = ((Math.Max(1, t.Rows.Count) - 1) / perPage) + 1;
        var weights = Enumerable.Range(0, n).Select(c =>
            (double)Math.Max(4, Math.Max(t.Headers[c].Length, t.Rows.Count == 0 ? 0 : Math.Min(t.MaxChars[c], t.Rows.Max(r => r[c].Length))))).ToArray();
        double sum = weights.Sum();
        var xs = new double[n + 1];
        for (int i = 0; i < n; i++) xs[i + 1] = xs[i] + (weights[i] / sum * w);

        for (int p = 0; p < pages; p++)
        {
            var f = b.NewPage($"{nameBase} {p + 1}/{pages}", EndFolioGenerator.PageTitle(label, p + 1, pages));
            int first = p * perPage, count = Math.Min(perPage, Math.Max(0, t.Rows.Count - first));
            double bottom = b.RowY(count);
            b.Text(f, "h", "title", x0 + 2, FolioFrame.InnerMargin + 7, label, 5);
            b.Shape(f, "g", "top", ShapeKind.Line, 0, false, new Point2(x0, HeaderTop), new Point2(x0 + w, HeaderTop));
            b.Shape(f, "g", "head", ShapeKind.Line, 0, false, new Point2(x0, HeaderBottom), new Point2(x0 + w, HeaderBottom));
            for (int c = 0; c <= n; c++)
                b.Shape(f, "g", $"v{c}", ShapeKind.Line, 0, false, new Point2(x0 + xs[c], HeaderTop), new Point2(x0 + xs[c], bottom));
            for (int c = 0; c < n; c++)
                b.Text(f, "h", $"c{c}", x0 + ((xs[c] + xs[c + 1]) / 2), (HeaderTop + HeaderBottom) / 2, Fit(t.Headers[c].ToUpperInvariant(), Chars(xs[c + 1] - xs[c], CellCharWidth)), 3, TextAnchor.Center);
            for (int i = 0; i < count; i++)
            {
                var row = t.Rows[first + i];
                double top = b.RowY(i), ym = top + (h / 2);
                b.Shape(f, $"r{i}", "line", ShapeKind.Line, 0, false, new Point2(x0, top + h), new Point2(x0 + w, top + h));
                for (int c = 0; c < n; c++)
                {
                    var text = Fit(row[c], Math.Min(t.MaxChars[c], Chars(xs[c + 1] - xs[c], CellCharWidth)));
                    if (t.Centered[c]) b.Text(f, $"r{i}", $"c{c}", x0 + ((xs[c] + xs[c + 1]) / 2), ym, text, CellHeight, TextAnchor.Center);
                    else b.Text(f, $"r{i}", $"c{c}", x0 + xs[c] + 1.5, ym, text, CellHeight);
                }
            }
        }
        return pages;
    }

    // ---------------------------------------------------------------- plan de bornier

    private const double TagBox = 18, Pitch = 16, LevelH = 10;

    /// <summary>
    /// Plan d'un bornier : réglette (une boîte par niveau de borne : numéro, « RES. » des réserves), ponts (points reliés), raccordements
    /// amont (côté A, au-dessus) et aval (côté B, en dessous) en trois colonnes verticales par borne — cible avec « /folio.colonne », n° de
    /// fil, câble/âme. Les niveaux d'une borne partagent ses raccordements. Retourne le nombre de pages.
    /// </summary>
    public static int DrawTerminalPlan(PageBuilder b, Dictionary<EntityId, Entity> all, TerminalStrip strip, ConnectionList? connections, EndFolioLabels l)
    {
        var terms = TerminalNumbering.Ordered(all, all.Values.OfType<Terminal>().Where(t => t.StripId == strip.Id));
        if (terms.Count == 0) return 0;
        double w = b.UsableWidth, x0 = b.X0, height = b.Options.Height;
        double left = x0 + TagBox + 6;
        int perPage = Math.Max(1, (int)((w - TagBox - 6) / Pitch));
        int pages = ((terms.Count - 1) / perPage) + 1;
        int levels = Math.Clamp(terms.Max(t => t.Levels.Count), 1, 4);
        double top = FolioFrame.InnerMargin + 16, bottom = height - 45;
        double mid = (top + bottom) / 2, stripTop = mid - (LevelH * levels / 2), stripBottom = stripTop + (LevelH * levels);
        double room = Math.Clamp(stripTop - top - 6, 12, 90);
        int roomChars = Math.Max(4, (int)(room / CharWidth));
        var byTerm = (connections?.Rows ?? default).GroupBy(r => r.Item).ToDictionary(g => g.Key, g => g.ToList());
        var bridges = TerminalNumbering.Bridges(terms);

        string Where(ConnectionRow r)
        {
            if (r.Target is not { } node || all.GetValueOrDefault(node.Entity) is not SymbolInstance s) return "";
            return CrossRefText.Location(FolioGrid.Locate(all.GetValueOrDefault(s.FolioId) as Folio, s.FolioId, s.Position));
        }
        string Targets(List<ConnectionRow> rows)
        {
            var list = rows.Select(r => r.To + (Where(r) is { Length: > 0 } loc ? " " + loc : "")).Distinct().ToList();
            return list.Count <= 3 ? string.Join(", ", list) : $"{string.Join(", ", list.Take(3))} … (+{list.Count - 3})";
        }

        for (int p = 0; p < pages; p++)
        {
            var f = b.NewPage($"{strip.Tag} {p + 1}/{pages}", EndFolioGenerator.PageTitle($"{l.TerminalPlan} {strip.Tag}".TrimEnd(), p + 1, pages));
            int first = p * perPage, count = Math.Min(perPage, terms.Count - first);
            b.Text(f, "h", "title", x0 + 2, FolioFrame.InnerMargin + 8, $"{l.TerminalPlan} {strip.Tag}  {strip.Location}  {strip.Description}".TrimEnd(), 5);
            b.Text(f, "h", "page", x0 + w - 2, FolioFrame.InnerMargin + 8, $"{p + 1}/{pages}", 3, TextAnchor.MiddleRight);
            b.Shape(f, "tag", "box", ShapeKind.Rect, 0, false, new Point2(x0, mid - 14), new Point2(x0 + TagBox, mid + 14));
            b.Text(f, "tag", "text", x0 + (TagBox / 2), mid, strip.Tag, 4, TextAnchor.Center, 270);
            b.Text(f, "tag", "up", x0 + 1, stripTop - (room / 2), l.Upstream, 2.5);
            b.Text(f, "tag", "down", x0 + 1, stripBottom + (room / 2), l.Downstream, 2.5);

            for (int i = 0; i <= count; i++)
            {
                double x = left + (i * Pitch);
                b.Shape(f, "sep", $"u{i}", ShapeKind.Line, 0, false, new Point2(x, stripTop - room - 4), new Point2(x, stripTop));
                b.Shape(f, "sep", $"d{i}", ShapeKind.Line, 0, false, new Point2(x, stripBottom), new Point2(x, stripBottom + room + 4));
            }
            for (int i = 0; i < count; i++)
            {
                var t = terms[first + i];
                double x = left + (i * Pitch), cx = x + (Pitch / 2);
                var slot = $"t{i}";
                for (int lv = 1; lv <= t.Levels.Count && lv <= levels; lv++)
                {
                    double ry = stripTop + ((lv - 1) * LevelH);
                    var label = TerminalNumbering.Designation(strip, t, lv);
                    b.Shape(f, slot, $"box{lv}", ShapeKind.Rect, 0, false, new Point2(x, ry), new Point2(x + Pitch, ry + LevelH));
                    b.Text(f, slot, $"num{lv}", cx, ry + 5.5, label[(label.IndexOf(':') + 1)..], 3.2, TextAnchor.Center);
                }
                if (t.Reserved) b.Text(f, slot, "res", cx, stripTop + (LevelH * Math.Min(t.Levels.Count, levels)) - 1.5, l.Reserved, 1.8, TextAnchor.Center);

                var rows = byTerm.GetValueOrDefault(t.Id) ?? new List<ConnectionRow>();
                Side(b, f, slot, "a", rows.Where(r => r.Side == "A").ToList(), x, stripTop - 4, -1, roomChars, Targets);
                Side(b, f, slot, "b", rows.Where(r => r.Side == "B").ToList(), x, stripBottom + 4, 1, roomChars, Targets);
            }

            foreach (var (label, members) in bridges)
            {
                var onPage = members.Where(m => m.Pos >= first && m.Pos < first + count).OrderBy(m => m.Pos).ThenBy(m => m.Level).ToList();
                for (int k = 0; k < onPage.Count; k++)
                {
                    var m = onPage[k];
                    double mx = left + ((m.Pos - first) * Pitch) + (Pitch / 2), my = stripTop + ((m.Level - 1) * LevelH) + 2;
                    var slot = $"t{m.Pos - first}";
                    b.Shape(f, slot, $"dot.{label}.{m.Level}", ShapeKind.Circle, 0.8, true, new Point2(mx, my));
                    if (k == 0) b.Text(f, slot, $"lbl.{label}.{m.Level}", mx + 1.6, my, label, 1.8);
                    if (k + 1 < onPage.Count)
                    {
                        var nx = onPage[k + 1];
                        b.Shape(f, slot, $"bridge.{label}.{m.Level}", ShapeKind.Line, 0, false, new Point2(mx, my),
                            new Point2(left + ((nx.Pos - first) * Pitch) + (Pitch / 2), stripTop + ((nx.Level - 1) * LevelH) + 2));
                    }
                }
            }
        }
        return pages;
    }

    /// <summary>Trois colonnes verticales (cible, fil, câble/âme) ; texte qui part de la réglette et s'en éloigne (<paramref name="dir"/> −1 : vers le haut).</summary>
    private static void Side(PageBuilder b, EntityId f, string slot, string side, List<ConnectionRow> rows, double x, double y0, int dir, int roomChars, Func<List<ConnectionRow>, string> targets)
    {
        if (rows.Count == 0) return;
        double angle = dir < 0 ? 270 : 90;
        string Fit2(string s) => Fit(s, roomChars);
        b.Text(f, slot, $"to.{side}", x + 3.5, y0, Fit2(targets(rows)), 2.5, TextAnchor.MiddleLeft, angle);
        if (rows.Select(r => r.WireNumber).FirstOrDefault(n => n.Length > 0) is { } wire) b.Text(f, slot, $"wire.{side}", x + 8, y0, Fit2(wire), 2.5, TextAnchor.MiddleLeft, angle);
        if (rows.FirstOrDefault(r => r.Cable.Length > 0) is { } c)
            b.Text(f, slot, $"cable.{side}", x + 12.5, y0, Fit2($"{c.Cable}/{c.Core} {c.Color}".Trim()), 2.5, TextAnchor.MiddleLeft, angle);
    }

    internal static string Num(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);
}
