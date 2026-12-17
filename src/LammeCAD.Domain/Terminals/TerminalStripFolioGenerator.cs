using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;

namespace LammeCAD.Domain.Terminals;

/// <summary>
/// Folio(s) d'un bornier, dessinés en primitives (ADR-0006 § 12) : une ligne par niveau de borne (cibles A/B, fils, câbles, ponts).
/// Régénération idempotente : le plan est un diff sur le calque <see cref="LayerOf"/>.
/// </summary>
public static class TerminalStripFolioGenerator
{
    public static string LayerOf(EntityId strip) => $"gen.terminal.{strip}";

    // abscisses des colonnes en fraction de la largeur utile
    private static readonly (string Head, double X)[] Cols =
    {
        ("Câble", 0.00), ("Âme", 0.07), ("Raccordement A", 0.13), ("Fil", 0.33), ("Borne", 0.40), ("Fil", 0.50),
        ("Raccordement B", 0.57), ("Âme", 0.77), ("Câble", 0.83), ("Note", 0.92),
    };
    private const double BridgeX = 0.47, BoxW = 0.06;

    /// <summary><paramref name="connections"/> : listes de raccordement du même instantané (<see cref="ConnectionLists.Build"/>).</summary>
    public static GeneratedFolioPlan Plan(IEnumerable<Entity> entities, EntityId stripId, ConnectionReport connections, GeneratedFolioOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(connections);
        var all = Snapshot.Index(entities);
        var b = new PageBuilder(stripId, LayerOf(stripId), FolioKind.Terminal, options ?? new GeneratedFolioOptions());
        b.TitlesLike(t => t.StartsWith("Bornier ", StringComparison.Ordinal) && t.Contains(" — page ", StringComparison.Ordinal));
        if (all.GetValueOrDefault(stripId) is not TerminalStrip strip) return b.Diff(all);

        var terms = TerminalNumbering.Ordered(all, all.Values.OfType<Terminal>().Where(t => t.StripId == stripId));
        var rowsOf = (connections.ForStrip(stripId)?.Rows ?? default).GroupBy(r => (r.Item, r.Level)).ToDictionary(g => g.Key, g => g.ToList());
        var lines = terms.SelectMany(t => Enumerable.Range(1, t.Levels.Count).Select(lv => (T: t, Level: lv))).ToList();
        if (lines.Count == 0) return b.Diff(all);

        int perPage = b.Options.RowsPerPage;
        int pages = b.Options.PagesFor(lines.Count);
        double w = b.UsableWidth, x0 = b.X0, h = b.Options.RowHeight;
        double X(double f) => x0 + (f * w);
        var folioOf = new EntityId[pages];
        for (int p = 0; p < pages; p++)
        {
            var f = folioOf[p] = b.NewPage($"{strip.Tag} {p + 1}/{pages}", $"Bornier {strip.Tag} — page {p + 1}/{pages}");
            b.Text(f, "h", "title", x0 + 2, FolioFrame.InnerMargin + 8, $"Bornier {strip.Tag}  {strip.Location}  {strip.Description}".TrimEnd(), 5);
            for (int c = 0; c < Cols.Length; c++) b.Text(f, "h", $"c{c}", X(Cols[c].X) + 1, FolioFrame.InnerMargin + 22, Cols[c].Head, 2.5);
            b.Shape(f, "h", "rule", ShapeKind.Line, 0, false, new Point2(x0, FolioFrame.InnerMargin + 26), new Point2(x0 + w, FolioFrame.InnerMargin + 26));
        }

        var position = new Dictionary<(EntityId, int), int>();
        for (int i = 0; i < lines.Count; i++)
        {
            var (t, lv) = lines[i];
            position[(t.Id, lv)] = i;
            var f = folioOf[i / perPage];
            double y = b.RowY(i % perPage), ym = y + (h / 2);
            var slot = $"r{i % perPage}";
            var rows = rowsOf.GetValueOrDefault((t.Id, lv)) ?? new List<ConnectionRow>();
            var a = rows.Where(r => r.Side == "A").ToList();
            var bs = rows.Where(r => r.Side == "B").ToList();
            var label = TerminalNumbering.Designation(strip, t, lv);
            label = label[(label.IndexOf(':') + 1)..];
            b.Shape(f, slot, "box", ShapeKind.Rect, 0, false, new Point2(X(0.40), y + 0.5), new Point2(X(0.40 + BoxW), y + h - 0.5));
            b.Text(f, slot, "num", X(0.40 + (BoxW / 2)), ym, label, 2.5, TextAnchor.Center);
            Side(b, f, slot, "a", a, X(0.00), X(0.07), X(0.13), X(0.33), ym);
            Side(b, f, slot, "b", bs, X(0.83), X(0.77), X(0.57), X(0.50), ym);
            b.Text(f, slot, "note", X(0.92) + 1, ym, t.Reserved ? "réserve" : "");
        }

        // ponts : point plein + trait vers le membre suivant sur la même page
        foreach (var (label, ms) in TerminalNumbering.Bridges(terms))
        {
            // emplacement (ADR-0023) : côté gauche avant la case, côté droit après, 1,5 mm d'écart par rang (L1 compris : « gauche 1 » est à gauche)
            BridgeSlots.TryParse(ms[0].Slot, out var side, out var rank);
            double bx = side == BridgeSide.Left ? X(0.40) - (Math.Max(1, rank) * 1.5) : X(BridgeX) + (rank * 1.5);
            var pos = ms.Select(m => position[(m.T.Id, m.Level)]).Order().ToList();
            for (int k = 0; k < pos.Count; k++)
            {
                int i = pos[k];
                var f = folioOf[i / perPage];
                double ym = b.RowY(i % perPage) + (h / 2);
                var slot = $"r{i % perPage}";
                b.Shape(f, slot, $"dot.{label}", ShapeKind.Circle, 0.8, true, new Point2(bx, ym));
                if (k + 1 < pos.Count && pos[k + 1] / perPage == i / perPage)
                    b.Shape(f, slot, $"bridge.{label}", ShapeKind.Line, 0, false, new Point2(bx, ym), new Point2(bx, b.RowY(pos[k + 1] % perPage) + (h / 2)));
            }
        }
        return b.Diff(all);
    }

    /// <summary>Au plus <see cref="MaxTargets"/> cibles affichées, puis « … (+n) » (la liste complète reste dans les listes de raccordement).</summary>
    internal const int MaxTargets = 4;

    private static string Abbreviate(List<string> targets) => targets.Count <= MaxTargets
        ? string.Join(", ", targets)
        : $"{string.Join(", ", targets.Take(MaxTargets))} … (+{targets.Count - MaxTargets})";

    private static void Side(PageBuilder b, EntityId f, string slot, string side, List<ConnectionRow> rows, double xCable, double xCore, double xTarget, double xWire, double y)
    {
        b.Text(f, slot, $"to.{side}", xTarget + 1, y, Abbreviate(rows.Select(r => r.To).Distinct().ToList()));
        b.Text(f, slot, $"wire.{side}", xWire + 1, y, rows.Select(r => r.WireNumber).FirstOrDefault(n => n.Length > 0) ?? "");
        var c = rows.FirstOrDefault(r => r.Cable.Length > 0);
        if (c == null) return;
        b.Text(f, slot, $"cable.{side}", xCable + 1, y, c.Cable);
        b.Text(f, slot, $"core.{side}", xCore + 1, y, $"{c.Core} {c.Color}".Trim());
    }
}
