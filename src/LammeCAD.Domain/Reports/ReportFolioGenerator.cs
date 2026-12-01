using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Terminals;

namespace LammeCAD.Domain.Reports;

/// <summary>
/// Insertion d'un rapport dans des folios (<see cref="FolioKind.Bom"/>) dessinés en primitives ; régénération idempotente
/// (mêmes règles que les folios de bornier : ADR-0006 § 11, calque <see cref="LayerOf"/>, identifiants dérivés).
/// </summary>
public static class ReportFolioGenerator
{
    private static readonly EntityId Namespace = new(new Guid("6f1d2c3b-4a59-4e7d-9a61-0c2b7e5d8f10"));

    /// <summary>Propriétaire stable des folios d'un rapport (dérivé de sa clé).</summary>
    public static EntityId OwnerOf(string reportKey)
    {
        ArgumentNullException.ThrowIfNull(reportKey);
        return DerivedId.Of(Namespace, "report/" + reportKey);
    }

    public static string LayerOf(EntityId owner) => $"gen.report.{owner}";

    private const double CharWidth = 2.5 * 0.6;

    /// <summary>Titre produit par le générateur (« Rapport … — page n/m ») : seul un tel titre (ou un titre blanc) est réécrit.</summary>
    private static readonly System.Text.RegularExpressions.Regex GeneratedTitle =
        new(@"^Rapport .* — page \d+/\d+$", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>
    /// Plan des folios du rapport. Mise en page : en-tête ; par groupe, une ligne de titre de groupe (jamais en dernière ligne de
    /// page), ses lignes, puis une ligne « Sous-total » si la définition agrège ; ligne « Total ». Le libellé « Total »/« Sous-total »
    /// occupe la première colonne sans agrégat. Largeurs proportionnelles à la plus longue cellule (en-têtes, lignes, sous-totaux et
    /// totaux compris) : colonnes texte bornées à [4, 40] et tronquées par « … » ; un nombre n'est jamais tronqué. Titre et clés de
    /// groupe s'étendent sur toute la largeur.
    /// </summary>
    public static GeneratedFolioPlan Plan(IEnumerable<Entity> entities, EntityId owner, ReportTable table, GeneratedFolioOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(table);
        var all = Snapshot.Index(entities);
        var b = new PageBuilder(owner, LayerOf(owner), FolioKind.Bom, options ?? new GeneratedFolioOptions());
        b.TitlesLike(t => GeneratedTitle.IsMatch(t));
        int perPage = b.Options.RowsPerPage;
        var lines = new List<(string Kind, int Index)>();
        void Line(string kind, int index)
        {
            // un titre de groupe suivi de lignes ne termine pas une page
            if (kind == "group" && perPage > 1 && lines.Count % perPage == perPage - 1) lines.Add(("blank", 0));
            lines.Add((kind, index));
        }
        if (table.Groups.Count == 0) foreach (var i in Enumerable.Range(0, table.Rows.Count)) Line("row", i);
        else
            for (int g = 0; g < table.Groups.Count; g++)
            {
                Line("group", g);
                foreach (var i in Enumerable.Range(table.Groups[g].First, table.Groups[g].Count)) Line("row", i);
                if (table.Groups[g].Subtotals.Any(v => v != null)) Line("subtotal", g);
            }
        if (table.Totals.Count > 0) Line("total", 0);
        if (lines.Count == 0 || table.Columns.Count == 0) return b.Diff(all);

        int n = table.Columns.Count;
        int LabelColumn(IReadOnlyList<ReportValue?> agg) => Enumerable.Range(0, n).FirstOrDefault(c => c >= agg.Count || agg[c] == null, -1);
        bool IsNumber(int c) => table.Columns[c].Kind != FieldKind.Text;
        double w = b.UsableWidth, x0 = b.X0, h = b.Options.RowHeight;
        var aggregates = table.Groups.Select(g => g.Subtotals).Append(table.Totals).Where(a => a.Count == n).ToList();
        var widths = Enumerable.Range(0, n).Select(c =>
        {
            int len = new[] { table.Columns[c].Header.Length }
                .Concat(table.Rows.Select(r => r.Cells[c].Text.Length))
                .Concat(aggregates.Select(a => a[c]?.Text.Length ?? 0))
                .Concat(aggregates.Where(a => LabelColumn(a) == c).Select(_ => "Sous-total".Length)).Max();
            return (double)(IsNumber(c) ? Math.Max(len, 4) : Math.Clamp(len, 4, 40));
        }).ToArray();
        double sum = widths.Sum();
        var xs = new double[n + 1];
        for (int i = 0; i < n; i++) xs[i + 1] = xs[i] + (widths[i] / sum * w);
        string Fit(string s, double width)
        {
            int max = Math.Max(1, (int)((width - 2) / CharWidth));
            return s.Length <= max ? s : s[..Math.Max(0, max - 1)] + "…";
        }
        string Cell(string s, int c) => IsNumber(c) ? s : Fit(s, xs[c + 1] - xs[c]);

        int pages = b.Options.PagesFor(lines.Count);
        var name = table.Title.Trim().Length > 0 ? table.Title.Trim() : table.Key;
        var folios = new EntityId[pages];
        for (int p = 0; p < pages; p++)
        {
            var f = folios[p] = b.NewPage($"{name} {p + 1}/{pages}", $"Rapport {name} — page {p + 1}/{pages}");
            b.Text(f, "h", "title", x0 + 2, FolioFrame.InnerMargin + 8, Fit(name, w / 2), 5);
            for (int c = 0; c < n; c++) b.Text(f, "h", $"c{c}", x0 + xs[c] + 1, FolioFrame.InnerMargin + 22, Cell(table.Columns[c].Header, c));
            b.Shape(f, "h", "rule", ShapeKind.Line, 0, false, new Point2(x0, FolioFrame.InnerMargin + 26), new Point2(x0 + w, FolioFrame.InnerMargin + 26));
        }
        for (int i = 0; i < lines.Count; i++)
        {
            var f = folios[i / perPage];
            double ym = b.RowY(i % perPage) + (h / 2);
            var slot = $"r{i % perPage}";
            var (kind, idx) = lines[i];
            switch (kind)
            {
                case "blank":
                    continue;
                case "group":
                    b.Text(f, slot, "group", x0 + 1, ym, Fit(table.Groups[idx].Key.Length > 0 ? table.Groups[idx].Key : "—", w * 2 / 3), 3);
                    continue;
                case "row":
                    for (int c = 0; c < n; c++) b.Text(f, slot, $"c{c}", x0 + xs[c] + 1, ym, Cell(table.Rows[idx].Cells[c].Text, c));
                    continue;
            }
            var agg = kind == "total" ? table.Totals : table.Groups[idx].Subtotals;
            b.Shape(f, slot, "rule", ShapeKind.Line, 0, false, new Point2(x0, ym - (h / 2)), new Point2(x0 + w, ym - (h / 2)));
            int label = LabelColumn(agg);
            for (int c = 0; c < n; c++)
                b.Text(f, slot, $"c{c}", x0 + xs[c] + 1, ym, c == label ? (kind == "total" ? "Total" : "Sous-total")
                    : c < agg.Count && agg[c] is { } v ? Cell(v.Text, c) : "");
        }
        return b.Diff(all);
    }
}
