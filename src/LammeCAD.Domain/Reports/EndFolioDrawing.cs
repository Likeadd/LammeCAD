using LammeCAD.Domain.CrossRef;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Tagging;
using LammeCAD.Domain.Terminals;

namespace LammeCAD.Domain.Reports;

/// <summary>
/// Tableau neutre à dessiner : en-têtes, colonnes centrées, largeur utile maximale (caractères) de chaque colonne, lignes.
/// <see cref="Continued"/> : la ligne prolonge la précédente (cellule sur plusieurs lignes), sans trait de séparation au-dessus.
/// </summary>
internal sealed record EndTable(IReadOnlyList<string> Headers, IReadOnlyList<bool> Centered, IReadOnlyList<int> MaxChars, IReadOnlyList<IReadOnlyList<string>> Rows,
    IReadOnlyList<bool>? Continued = null);

/// <summary>
/// Dessin des folios de fin de dossier en primitives (mêmes règles que les autres folios générés : calque <c>gen.*</c>, identifiants
/// dérivés, régénération idempotente). Le cadre et le cartouche du projet sont ceux du rendu de tout folio : rien n'est redessiné ici.
/// </summary>
internal static class EndFolioDrawing
{
    private const double CharWidth = 2.5 * 0.6;
    private const double HeaderTop = FolioFrame.InnerMargin + 11, HeaderBottom = FolioFrame.InnerMargin + 21;
    private const double CellHeight = 3, CellCharWidth = CellHeight * 0.6;
    /// <summary>Marge basse des tableaux : les lignes s'arrêtent au-dessus du cartouche.</summary>
    private const double BottomMargin = 47;

    private static string Fit(string s, int maxChars) => s.Length <= maxChars ? s : s[..Math.Max(0, maxChars - 1)] + "…";

    private static int Chars(double width, double charWidth = CharWidth) => Math.Max(1, (int)((width - 2) / charWidth));

    /// <summary>Lignes d'un tableau par page de ce format (au moins 2 sont nécessaires : sommaire et pagination).</summary>
    public static int RowsPerPage(GeneratedFolioOptions o) => (int)Math.Clamp(Math.Floor((o.Height - BottomMargin - (HeaderBottom)) / o.RowHeight), 0, int.MaxValue);

    /// <summary>
    /// Tableau quadrillé paginé : en-têtes répétés sur chaque page, colonnes proportionnelles au contenu (bornées par
    /// <see cref="EndTable.MaxChars"/>), lignes tronquées par « … ». Retourne le nombre de pages (0 si aucune ligne et <paramref name="allowEmpty"/> faux).
    /// </summary>
    public static int DrawTable(PageBuilder b, string label, string nameBase, EndTable t, bool allowEmpty = false, DrawingTheme? style = null)
    {
        if (style != null) return DrawMinimalTable(b, label, nameBase, t, allowEmpty, style);
        if (t.Rows.Count == 0 && !allowEmpty) return 0;
        double w = b.UsableWidth, x0 = b.X0, h = b.Options.RowHeight;
        int perPage = Math.Max(1, RowsPerPage(b.Options)), n = t.Headers.Count;
        // une ligne continuée reste sur la page de sa ligne de tête
        var pageRows = new List<(int First, int Count)>();
        for (int i = 0; i < t.Rows.Count;)
        {
            int count = Math.Min(perPage, t.Rows.Count - i);
            int cut = count;
            while (cut > 1 && i + cut < t.Rows.Count && t.Continued?[i + cut] == true) cut--;
            if (i + cut < t.Rows.Count && t.Continued?[i + cut] == true) cut = count;   // une seule ligne logique plus longue qu'une page
            pageRows.Add((i, cut));
            i += cut;
        }
        if (pageRows.Count == 0) pageRows.Add((0, 0));
        int pages = pageRows.Count;
        var weights = Enumerable.Range(0, n).Select(c =>
            (double)Math.Max(4, Math.Max(t.Headers[c].Length, t.Rows.Count == 0 ? 0 : Math.Min(t.MaxChars[c], t.Rows.Max(r => r[c].Length))))).ToArray();
        double sum = weights.Sum();
        var xs = new double[n + 1];
        for (int i = 0; i < n; i++) xs[i + 1] = xs[i] + (weights[i] / sum * w);

        for (int p = 0; p < pages; p++)
        {
            var f = b.NewPage($"{nameBase} {p + 1}/{pages}", EndFolioGenerator.PageTitle(label, p + 1, pages));
            var (first, count) = pageRows[p];
            double bottom = HeaderBottom + (count * h);
            b.Text(f, "h", "title", x0 + 2, FolioFrame.InnerMargin + 5, label, 4.5);
            b.Shape(f, "g", "top", ShapeKind.Line, 0, false, new Point2(x0, HeaderTop), new Point2(x0 + w, HeaderTop));
            b.Shape(f, "g", "head", ShapeKind.Line, 0, false, new Point2(x0, HeaderBottom), new Point2(x0 + w, HeaderBottom));
            for (int c = 0; c <= n; c++)
                b.Shape(f, "g", $"v{c}", ShapeKind.Line, 0, false, new Point2(x0 + xs[c], HeaderTop), new Point2(x0 + xs[c], bottom));
            for (int c = 0; c < n; c++)
                b.Text(f, "h", $"c{c}", x0 + ((xs[c] + xs[c + 1]) / 2), (HeaderTop + HeaderBottom) / 2, Fit(t.Headers[c].ToUpperInvariant(), Chars(xs[c + 1] - xs[c], CellCharWidth)), 3, TextAnchor.Center);
            for (int i = 0; i < count; i++)
            {
                var row = t.Rows[first + i];
                double top = HeaderBottom + (i * h), ym = top + (h / 2);
                bool lineAfter = first + i + 1 >= t.Rows.Count || t.Continued?[first + i + 1] != true || i + 1 == count;
                if (lineAfter) b.Shape(f, $"r{i}", "line", ShapeKind.Line, 0, false, new Point2(x0, top + h), new Point2(x0 + w, top + h));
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

    /// <summary>Pages d'un tableau : une ligne continuée reste sur la page de sa ligne de tête (au moins une page).</summary>
    private static List<(int First, int Count)> Paginate(EndTable t, int perPage)
    {
        var pageRows = new List<(int First, int Count)>();
        for (int i = 0; i < t.Rows.Count;)
        {
            int count = Math.Min(perPage, t.Rows.Count - i);
            int cut = count;
            while (cut > 1 && i + cut < t.Rows.Count && t.Continued?[i + cut] == true) cut--;
            if (i + cut < t.Rows.Count && t.Continued?[i + cut] == true) cut = count;
            pageRows.Add((i, cut));
            i += cut;
        }
        if (pageRows.Count == 0) pageRows.Add((0, 0));
        return pageRows;
    }

    /// <summary>
    /// Tableau « minimal » (style F, projets avec palette) : même pagination et mêmes colonnes que <see cref="DrawTable"/>, mais titre en grand,
    /// pagination discrète à droite, liseré d'accent, en-têtes en couleur d'accent, aucun trait vertical, séparateurs fins de la couleur des séparateurs
    /// du thème (pas d'aplat : lisible aussi sur le canevas sombre).
    /// </summary>
    private static int DrawMinimalTable(PageBuilder b, string label, string nameBase, EndTable t, bool allowEmpty, DrawingTheme th)
    {
        if (t.Rows.Count == 0 && !allowEmpty) return 0;
        double w = b.UsableWidth, x0 = b.X0, h = b.Options.RowHeight;
        int perPage = Math.Max(1, RowsPerPage(b.Options)), n = t.Headers.Count;
        var pageRows = Paginate(t, perPage);
        int pages = pageRows.Count;
        var weights = Enumerable.Range(0, n).Select(c =>
            (double)Math.Max(4, Math.Max(t.Headers[c].Length, t.Rows.Count == 0 ? 0 : Math.Min(t.MaxChars[c], t.Rows.Max(r => r[c].Length))))).ToArray();
        double sum = weights.Sum();
        var xs = new double[n + 1];
        for (int i = 0; i < n; i++) xs[i + 1] = xs[i] + (weights[i] / sum * w);
        var accent = new Stroke(0.35, th.Accent);
        for (int p = 0; p < pages; p++)
        {
            var f = b.NewPage($"{nameBase} {p + 1}/{pages}", EndFolioGenerator.PageTitle(label, p + 1, pages));
            var (first, count) = pageRows[p];
            double bottom = HeaderBottom + (count * h);
            b.Text(f, "h", "title", x0 + 2, FolioFrame.InnerMargin + 5, label, 5.5, TextAnchor.MiddleLeft, 0, th.Ink);
            b.Text(f, "h", "page", x0 + w - 2, FolioFrame.InnerMargin + 5, $"{p + 1} / {pages}", 3, TextAnchor.MiddleRight, 0, th.Label);
            b.Shape(f, "g", "top", ShapeKind.Line, new Stroke(1.2, th.Accent), false, new Point2(x0, HeaderTop - 0.6), new Point2(x0 + w, HeaderTop - 0.6));
            b.Shape(f, "g", "head", ShapeKind.Line, accent, false, new Point2(x0, HeaderBottom), new Point2(x0 + w, HeaderBottom));
            for (int c = 0; c < n; c++)
            {
                var head = Fit(t.Headers[c].ToUpperInvariant(), Chars(xs[c + 1] - xs[c], CellCharWidth));
                if (t.Centered[c]) b.Text(f, "h", $"c{c}", x0 + ((xs[c] + xs[c + 1]) / 2), (HeaderTop + HeaderBottom) / 2, head, 2.8, TextAnchor.Center, 0, th.Accent);
                else b.Text(f, "h", $"c{c}", x0 + xs[c] + 1.5, (HeaderTop + HeaderBottom) / 2, head, 2.8, TextAnchor.MiddleLeft, 0, th.Accent);
            }
            for (int i = 0; i < count; i++)
            {
                var row = t.Rows[first + i];
                double top = HeaderBottom + (i * h), ym = top + (h / 2);
                bool lineAfter = first + i + 1 >= t.Rows.Count || t.Continued?[first + i + 1] != true || i + 1 == count;
                if (lineAfter && i + 1 < count)
                    b.Shape(f, $"r{i}", "line", ShapeKind.Line, new Stroke(0.18, th.Grid), false, new Point2(x0, top + h), new Point2(x0 + w, top + h));
                for (int c = 0; c < n; c++)
                {
                    var text = Fit(row[c], Math.Min(t.MaxChars[c], Chars(xs[c + 1] - xs[c], CellCharWidth)));
                    if (t.Centered[c]) b.Text(f, $"r{i}", $"c{c}", x0 + ((xs[c] + xs[c + 1]) / 2), ym, text, CellHeight, TextAnchor.Center, 0, th.Ink);
                    else b.Text(f, $"r{i}", $"c{c}", x0 + xs[c] + 1.5, ym, text, CellHeight, TextAnchor.MiddleLeft, 0, th.Ink);
                }
            }
            b.Shape(f, "g", "bottom", ShapeKind.Line, accent, false, new Point2(x0, bottom), new Point2(x0 + w, bottom));
        }
        return pages;
    }

    // ---------------------------------------------------------------- plan de bornier

    private const double Pitch = 6, LevelH = 8, LabelZone = 26, TagBox = 18, StageRow = 4;
    private const int MaxStages = 16;
    private const double MinSide = 36, MinLevelH = 4.5, MinTargetBand = 16;
    private const double WireBand = 18, CoreBand = 12, CableBand = 8, TargetBand = 44, SideHeight = WireBand + CoreBand + CableBand + TargetBand;

    /// <summary>Désignation affichable : un repère inconnu (« ?:1 ») devient « —:1 », jamais « ? ».</summary>
    internal static string Clean(string designation) => designation.StartsWith('?') ? "—" + designation[1..] : designation;

    /// <summary>Bornes par folio d'un plan de bornier à cette largeur pour des bornes à un seul étage (au moins 1).</summary>
    public static int TerminalsPerPage(GeneratedFolioOptions o) => Math.Max(1, (int)((o.Width - (2 * FolioFrame.InnerMargin) - LabelZone) / Pitch));

    /// <summary>
    /// Plan d'un bornier au pas de 6 mm : réglette (une boîte par niveau, numéro, « RES. » des réserves, ponts), au-dessus (amont, côté A) et
    /// en dessous (aval, côté B) quatre bandes à partir de la réglette — n° de fil, âme (n° + couleur), câble (accolade : repère, type, section),
    /// renvoi (cible et « /folio.colonne », texte vertical de 2,5 mm). Une borne à étages (plusieurs niveaux) occupe une colonne de 6 mm PAR
    /// ÉTAGE : fils, âmes, câbles et cibles de chaque étage sont lus dans leur colonne, sous une ligne « Étage » qui nomme l'étage. Un pont
    /// qui franchit un changement de page est dessiné jusqu'au bord de la page (trait et renvoi de page) puis repris sur la page suivante.
    /// </summary>
    public static int DrawTerminalPlan(PageBuilder b, Dictionary<EntityId, Entity> all, TerminalStrip strip, ConnectionList? connections, EndFolioLabels l)
    {
        var terms = TerminalNumbering.Ordered(all, all.Values.OfType<Terminal>().Where(t => t.StripId == strip.Id));
        if (terms.Count == 0) return 0;
        double w = b.UsableWidth, x0 = b.X0, height = b.Options.Height;
        double left = x0 + LabelZone;
        int levels = Math.Clamp(terms.Max(t => t.Levels.Count), 1, MaxStages);
        bool multi = levels > 1;
        double hdr = multi ? StageRow : 0;
        int Stages(Terminal t) => Math.Clamp(t.Levels.Count, 1, levels);

        // pages : bornes remplies tant que la largeur le permet (au moins une borne par page) ; xOff = décalage de la borne dans sa page
        var pageSpans = new List<(int First, int Count)>();
        var pageOf = new int[terms.Count];
        var xOff = new double[terms.Count];
        for (int i = 0; i < terms.Count;)
        {
            double used = 0;
            int j = i;
            while (j < terms.Count)
            {
                double tw = Stages(terms[j]) * Pitch;
                if (j > i && used + tw > w - LabelZone + 1e-9) break;
                xOff[j] = used; pageOf[j] = pageSpans.Count;
                used += tw; j++;
            }
            pageSpans.Add((i, j - i));
            i = j;
        }
        int pages = pageSpans.Count;
        double bottomLimit = height - 45, top = FolioFrame.InnerMargin + 10;
        // hauteurs adaptées au format : réglette resserrée si beaucoup d'étages (4,5 mm au plus petit), puis bande des renvois comprimée
        // (16 mm au plus petit) et, en dernier recours, toutes les bandes au prorata : le plan tient toujours entre la marge haute et la limite basse
        double avail = bottomLimit - top;
        double lh = Math.Clamp((avail - (2 * MinSide)) / levels, MinLevelH, LevelH);
        double sideAvail = Math.Max(10, (avail - (lh * levels)) / 2);
        double wireB = WireBand, coreB = CoreBand, cableB = CableBand, targetB = TargetBand;
        if (sideAvail < SideHeight)
        {
            targetB = Math.Max(MinTargetBand, sideAvail - (WireBand + CoreBand + CableBand));
            double sc = Math.Min(1, sideAvail / (WireBand + CoreBand + CableBand + targetB));
            wireB *= sc; coreB *= sc; cableB *= sc; targetB *= sc;
        }
        double sideH = wireB + coreB + cableB + targetB, braceK = Math.Min(1, cableB / CableBand);
        double mid = (top + bottomLimit) / 2, stripTop = mid - (lh * levels / 2), stripBottom = stripTop + (lh * levels);
        var byTerm = (connections?.Rows ?? default).GroupBy(r => r.Item).ToDictionary(g => g.Key, g => g.ToList());
        var bridges = TerminalNumbering.Bridges(terms);
        var cables = all.Values.OfType<Cable>().GroupBy(c => c.Tag.Trim(), StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.OrderBy(c => c.Id.Value).First(), StringComparer.Ordinal);

        var xfmt = CrossRefFormats.Of(all.Values);
        var flabels = LammeCAD.Domain.Dossier.FolioNumbering.LabelsOf(all.Values);
        string Where(ConnectionRow r)
        {
            if (r.Target is not { } node || all.GetValueOrDefault(node.Entity) is not SymbolInstance s) return "";
            return CrossRefText.Location(FolioGrid.Locate(all.GetValueOrDefault(s.FolioId) as Folio, s.FolioId, s.Position), xfmt, flabels);
        }

        for (int p = 0; p < pages; p++)
        {
            var f = b.NewPage($"{strip.Tag} {p + 1}/{pages}", EndFolioGenerator.PageTitle($"{l.TerminalPlan} {strip.Tag}".TrimEnd(), p + 1, pages));
            var (first, count) = pageSpans[p];
            double pageW = xOff[first + count - 1] + (Stages(terms[first + count - 1]) * Pitch);
            double right = left + pageW;
            var sub = $"{strip.Location}  {strip.Description}".Trim();
            if (sub.Length > 0) b.Text(f, "h", "sub", x0 + 2, FolioFrame.InnerMargin + 6, sub, 3.5);
            b.Shape(f, "tag", "box", ShapeKind.Rect, 0, false, new Point2(x0, stripTop), new Point2(x0 + TagBox, stripBottom));
            b.Text(f, "tag", "text", x0 + (TagBox / 2), (stripTop + stripBottom) / 2, strip.Tag, Math.Clamp((TagBox - 2) / Math.Max(1, strip.Tag.Length) / 0.6, 2.5, 4), TextAnchor.Center);

            // colonnes de données : une par étage de chaque borne (6 mm)
            var cells = new List<(int Term, int Stage, double X)>();
            for (int i = first; i < first + count; i++)
                for (int s = 1; s <= Stages(terms[i]); s++) cells.Add((i, s, left + xOff[i] + ((s - 1) * Pitch)));

            // bandes : (nom, début, fin) à partir de la réglette, côté amont (−1) et aval (+1)
            var bands = new (string Name, string Label, double From, double To)[]
            {
                ("wire", l.Wire, 0, wireB), ("core", l.Core, wireB, wireB + coreB),
                ("cable", l.CableBand, wireB + coreB, wireB + coreB + cableB), ("target", l.Target, wireB + coreB + cableB, sideH),
            };
            double Y(int dir, double d) => dir < 0 ? stripTop - d : stripBottom + d;
            foreach (var dir in new[] { -1, 1 })
            {
                var side = dir < 0 ? "u" : "d";
                b.Text(f, "lbl", side, x0 + 1, Y(dir, sideH + 3), dir < 0 ? l.Upstream : l.Downstream, 3);
                foreach (var (name, label, from, to) in bands)
                {
                    b.Text(f, "lbl", side + name, x0 + 1, Y(dir, (from + to) / 2), label, 2.5);
                    b.Shape(f, "band", side + name + "e", ShapeKind.Line, 0, false, new Point2(left, Y(dir, to)), new Point2(right, Y(dir, to)));
                    if (name != "cable")
                        for (int i = 0; i <= cells.Count; i++)
                        {
                            double vx = i < cells.Count ? cells[i].X : right;
                            b.Shape(f, "band", $"{side}{name}v{i}", ShapeKind.Line, 0, false, new Point2(vx, Y(dir, from)), new Point2(vx, Y(dir, to)));
                        }
                }
                if (multi)
                {
                    // ligne d'étage : nom de l'étage de chaque colonne, en tête de la bande des fils
                    b.Text(f, "lbl", side + "stage", x0 + 1, Y(dir, StageRow / 2), l.Stage, 2.5);
                    b.Shape(f, "band", side + "stagee", ShapeKind.Line, 0, false, new Point2(left, Y(dir, StageRow)), new Point2(right, Y(dir, StageRow)));
                    for (int k = 0; k < cells.Count; k++)
                    {
                        var t = terms[cells[k].Term];
                        if (cells[k].Stage <= t.Levels.Count)
                            b.Text(f, $"c{k}", "stage." + side, cells[k].X + (Pitch / 2), Y(dir, StageRow / 2), TerminalNumbering.LevelName(t, cells[k].Stage), 2.5, TextAnchor.Center);
                    }
                }
            }

            for (int i = 0; i < count; i++)
            {
                var t = terms[first + i];
                int st = Stages(t);
                double x = left + xOff[first + i], tw = st * Pitch, cxT = x + (tw / 2);
                var slot = $"t{i}";
                for (int lv = 1; lv <= t.Levels.Count && lv <= levels; lv++)
                {
                    double ry = stripTop + ((lv - 1) * lh);
                    var label = TerminalNumbering.Designation(strip, t, lv);
                    label = label[(label.IndexOf(':') + 1)..];
                    b.Shape(f, slot, $"box{lv}", ShapeKind.Rect, 0, false, new Point2(x, ry), new Point2(x + tw, ry + lh));
                    b.Text(f, slot, $"num{lv}", cxT, ry + 3.6, label, label.Length > 3 ? 2.5 : 3.2, TextAnchor.Center);
                }
                if (t.Reserved) b.Text(f, slot, "res", cxT, stripTop + (lh * Math.Min(t.Levels.Count, levels)) - 1.6, l.Reserved, 2.5, TextAnchor.Center);

                var all0 = byTerm.GetValueOrDefault(t.Id) ?? new List<ConnectionRow>();
                for (int s = 1; s <= st; s++)
                {
                    // un étage lit ses propres raccordements ; jusqu'à 16 étages, chacun dans sa colonne
                    var rows = all0.Where(r => Math.Clamp(r.Level, 1, st) == s).ToList();
                    double cx = x + ((s - 1) * Pitch) + (Pitch / 2);
                    var cell = st == 1 ? slot : $"{slot}s{s}";
                    foreach (var dir in new[] { -1, 1 })
                    {
                        var side = dir < 0 ? "a" : "b";
                        var sr = rows.Where(r => r.Side == (dir < 0 ? "A" : "B")).ToList();
                        if (sr.Count == 0) continue;
                        double angle = dir < 0 ? 270 : 90;
                        void Vertical(string part, double xx, double from, double to, string text)
                        {
                            if (text.Length == 0) return;
                            b.Text(f, cell, part, xx, Y(dir, from + 1.2), Fit(text, (int)((to - from - 1.5) / CharWidth)), 2.5, TextAnchor.MiddleLeft, angle);
                        }
                        Vertical($"wire.{side}", cx, hdr, wireB, sr.Select(r => r.WireNumber).FirstOrDefault(n => n.Length > 0) ?? "");
                        if (sr.FirstOrDefault(r => r.Cable.Length > 0) is { } c) Vertical($"core.{side}", cx, wireB, wireB + coreB, $"{c.Core} {c.Color}".Trim());
                        var targets = sr.Select(r => Clean(r.To) + (Where(r) is { Length: > 0 } loc ? " " + loc : "")).Distinct().ToList();
                        double from0 = wireB + coreB + cableB;
                        if (targets.Count == 1) Vertical($"to1.{side}", cx, from0, sideH, targets[0]);
                        else
                        {
                            Vertical($"to1.{side}", cx - 1.4, from0, sideH, targets[0]);
                            Vertical($"to2.{side}", cx + 1.4, from0, sideH, targets.Count == 2 ? targets[1] : $"{targets[1]} +{targets.Count - 2}");
                        }
                    }
                }
            }

            // accolades de câble : suites de colonnes (étages compris) du même câble, repère + type + section
            foreach (var dir in new[] { -1, 1 })
            {
                var side = dir < 0 ? "A" : "B";
                string? Cable(int k)
                {
                    var (ti, s, _) = cells[k];
                    int st = Stages(terms[ti]);
                    return (byTerm.GetValueOrDefault(terms[ti].Id) ?? new List<ConnectionRow>()).Where(r => r.Side == side && Math.Clamp(r.Level, 1, st) == s)
                        .Select(r => r.Cable).FirstOrDefault(c => c.Length > 0);
                }
                for (int i = 0; i < cells.Count;)
                {
                    var tag = Cable(i);
                    int j = i + 1;
                    while (tag != null && j < cells.Count && Cable(j) == tag) j++;
                    if (tag != null)
                    {
                        double xa = cells[i].X + 0.6, xb = cells[j - 1].X + Pitch - 0.6;
                        double yl = Y(dir, wireB + coreB + (2.2 * braceK));
                        var slot = $"c{dir}.{i}";
                        b.Shape(f, "brace", slot + "l", ShapeKind.Line, 0, false, new Point2(xa, yl), new Point2(xb, yl));
                        b.Shape(f, "brace", slot + "a", ShapeKind.Line, 0, false, new Point2(xa, yl), new Point2(xa, Y(dir, wireB + coreB + (0.4 * braceK))));
                        b.Shape(f, "brace", slot + "b", ShapeKind.Line, 0, false, new Point2(xb, yl), new Point2(xb, Y(dir, wireB + coreB + (0.4 * braceK))));
                        var text = cables.TryGetValue(tag, out var cable) ? $"{tag} {cable.Type} {CableCheck(cable)}".Trim() : tag;
                        b.Text(f, "brace", slot + "t", (xa + xb) / 2, Y(dir, wireB + coreB + (5.6 * braceK)), Fit(text, Math.Max(26, (int)((j - i) * Pitch / CharWidth))), 2.5, TextAnchor.Center);
                    }
                    i = j;
                }
            }

            // ponts : points et traits sur la page ; un trait qui franchit la limite de page va jusqu'au bord, avec le numéro de la page voisine
            double BoxCx(int pos) => left + xOff[pos] + (Stages(terms[pos]) * Pitch / 2);
            double BoxY(int level) => stripTop + ((level - 1) * lh) + 1.2;
            // emplacements de pont (ADR-0023) : décalés vers le bas par rang, côté droit à mi-pas ; L1 inchangé
            double BY((int Pos, Terminal T, int Level, string Slot) m) =>
                BoxY(m.Level) + (BridgeSlots.TryParse(m.Slot, out var sd, out var rk) ? (((rk - 1) * 2) + (sd == BridgeSide.Right ? 1 : 0)) * Math.Min(0.6, lh / 9) : 0);   // reste dans l'étage (revue m2)
            foreach (var (label, members) in bridges)
            {
                var ordered = members.OrderBy(m => m.Pos).ThenBy(m => m.Level).ToList();
                bool labelled = false;
                for (int k = 0; k < ordered.Count; k++)
                {
                    var m = ordered[k];
                    int pm = pageOf[m.Pos];
                    var slot = $"t{m.Pos - first}";
                    if (pm == p)
                    {
                        double mx = BoxCx(m.Pos), my = BY(m);
                        b.Shape(f, slot, $"dot.{label}.{m.Level}", ShapeKind.Circle, 0.6, true, new Point2(mx, my));
                        if (!labelled) { b.Text(f, slot, $"lbl.{label}.{m.Level}", mx + 1.2, my, label, 2.5); labelled = true; }
                    }
                    if (k + 1 >= ordered.Count) continue;
                    var nx = ordered[k + 1];
                    int pn = pageOf[nx.Pos];
                    if (pm == p && pn == p)
                        b.Shape(f, slot, $"bridge.{label}.{m.Level}", ShapeKind.Line, 0, false, new Point2(BoxCx(m.Pos), BY(m)), new Point2(BoxCx(nx.Pos), BY(nx)));
                    else if (pm == p)
                    {
                        // le pont continue sur la page suivante
                        double y = BY(m);
                        b.Shape(f, slot, $"bridge.{label}.{m.Level}", ShapeKind.Line, 0, false, new Point2(BoxCx(m.Pos), y), new Point2(right, y));
                        b.Text(f, "bridgepage", $"{label}.{k}.r", right - 0.5, y - 1.8, $"{label} → {pn + 1}", 2.5, TextAnchor.MiddleRight);
                    }
                    else if (pn == p)
                    {
                        // le pont vient de la page précédente
                        double y = BY(nx);
                        b.Shape(f, $"t{nx.Pos - first}", $"bridgein.{label}.{nx.Level}", ShapeKind.Line, 0, false, new Point2(left, y), new Point2(BoxCx(nx.Pos), y));
                        b.Text(f, "bridgepage", $"{label}.{k}.l", left + 0.5, y - 1.8, $"← {pm + 1} {label}", 2.5, TextAnchor.MiddleLeft);
                    }
                    else if (pm < p && pn > p)
                    {
                        // le pont traverse toute la page
                        double y = BY(m);
                        b.Shape(f, "bridgethru", $"{label}.{k}", ShapeKind.Line, 0, false, new Point2(left, y), new Point2(right, y));
                        b.Text(f, "bridgepage", $"{label}.{k}.t", (left + right) / 2, y - 1.8, $"← {pm + 1}  {label}  → {pn + 1}", 2.5, TextAnchor.Center);
                    }
                }
            }
        }
        return pages;
    }

    private static string CableCheck(Cable c) => LammeCAD.Domain.Cables.CableCheck.Designation(c);

    // ---------------------------------------------------------------- page de garde

    /// <summary>Coupe un texte aux mots en au plus <paramref name="lines"/> lignes de <paramref name="width"/> caractères (« … » si tronqué).</summary>
    internal static List<string> WrapWords(string text, int width, int lines)
    {
        var result = new List<string>();
        var current = "";
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var w = word.Length > width ? word[..(width - 1)] + "…" : word;
            if (current.Length > 0 && current.Length + 1 + w.Length > width) { result.Add(current); current = w; }
            else current = current.Length == 0 ? w : current + " " + w;
        }
        if (current.Length > 0) result.Add(current);
        if (result.Count > lines)
        {
            result = result.Take(lines).ToList();
            result[^1] = Fit(result[^1] + "…", width);
        }
        return result;
    }

    /// <summary>
    /// Page de garde : nom du projet en grand, puis client, affaire, adresse, auteur, date, indice de révision et description ; le logo du
    /// projet est celui du cartouche (rendu de tout folio, aucun logo n'est redessiné ici). Toujours une page ; date vide : ligne omise.
    /// Projet avec palette (<paramref name="style"/>) : page vide, dessinée au rendu par le modèle de page de garde du projet (champs, logo, images).
    /// </summary>
    public static int DrawCover(PageBuilder b, ProjectInfo? info, string label, EndFolioLabels l, string today, DrawingTheme? style = null)
    {
        var f = b.NewPage(label, label);
        // projet avec palette : la page est dessinée par son modèle de page de garde (TitleBlocks.Cover, personnalisable) ; rien n'est généré ici
        if (style != null) return 1;
        double w = b.UsableWidth, x0 = b.X0, h = b.Options.Height, cx = x0 + (w / 2);
        string Setting(string key) => info != null && info.Settings.TryGetValue(key, out var v) ? v.Trim() : "";
        double y = FolioFrame.InnerMargin + (h * 0.18);
        int titleChars = Math.Max(10, (int)(w * 0.8 / (12 * 0.6)));
        var title = WrapWords(info?.Name ?? "", titleChars, 2);
        for (int i = 0; i < title.Count; i++) b.Text(f, "t", $"name{i}", cx - (w * 0.3), y + (i * 16), title[i], 12);
        y += (title.Count * 16) + 8;
        b.Shape(f, "t", "rule", ShapeKind.Line, 0, false, new Point2(cx - (w * 0.3), y), new Point2(cx + (w * 0.3), y));
        y += 16;
        var rows = new (string Key, string Label, string Value)[]
        {
            ("client", l.Client, info?.Client.Trim() ?? ""), ("job", l.Job, info?.Job.Trim() ?? ""), ("address", l.Address, Setting("project.address")),
            ("author", l.Author, Setting("project.author")), ("date", l.Date, today),
            ("rev", l.Revision, info is { Revisions.Count: > 0 } ? DrawingRevisions.Current(info) : ""),
        };
        double labelX = cx - (w * 0.22), valueX = cx - (w * 0.22) + 45;
        int valueChars = Math.Max(10, (int)((w * 0.22 + (w * 0.22) - 45) / (5 * 0.6)));
        foreach (var r in rows.Where(r => r.Value.Length > 0))
        {
            b.Text(f, "r", "l" + r.Key, labelX, y, r.Label.ToUpperInvariant(), 3.5);
            b.Text(f, "r", "v" + r.Key, valueX, y, Fit(r.Value, valueChars), 5);
            y += 11;
        }
        var description = Setting("project.description");
        if (description.Length > 0)
        {
            y += 6;
            var lines = WrapWords(description, valueChars + 12, 4);
            for (int i = 0; i < lines.Count; i++) b.Text(f, "d", "line" + i, labelX, y + (i * 6), lines[i], 4);
        }
        return 1;
    }
}
