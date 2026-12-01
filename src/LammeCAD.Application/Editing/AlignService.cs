using LammeCAD.Application.Documents;
using LammeCAD.Application.Localization;
using LammeCAD.Application.Scene;
using LammeCAD.Application.Tools;
using LammeCAD.Domain.Reports;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;

namespace LammeCAD.Application.Editing;

public enum AlignMode { Left, Right, Top, Bottom, CenterHorizontal, CenterVertical }

public enum DistributeAxis { Horizontal, Vertical }

/// <summary>
/// Alignement et répartition (P23) des symboles, textes et formes du folio sur leurs enveloppes. Une transaction par opération ; les fils non
/// sélectionnés reliés aux broches déplacées suivent (<see cref="WireRubberBand"/>), comme au déplacement à la souris. Le contenu généré est refusé.
/// </summary>
public sealed class AlignService
{
    private readonly ProjectDocument _doc;
    private readonly SceneIndex _index;

    public AlignService(ProjectDocument doc, SceneIndex index) { _doc = doc; _index = index; }

    private List<(FolioEntity E, Rect2 Box)> Items(EntityId folio, IEnumerable<EntityId> ids) =>
        ids.Distinct().Select(_doc.Get).OfType<FolioEntity>()
            .Where(e => e.FolioId == folio && e is SymbolInstance or TextItem or GraphicShape)
            .Select(e => (e, _index.BoundsOf(e.Id))).Where(x => !x.Item2.IsEmpty).ToList();

    public EditResult Align(EntityId folio, IEnumerable<EntityId> ids, AlignMode mode)
    {
        var items = Items(folio, ids);
        if (items.Count < 2) return new EditResult(false, Text.Get("p23.align.min"), 0);
        var union = items.Aggregate(Rect2.Empty, (u, x) => u.Union(x.Box));
        Vector2 Delta(Rect2 b) => mode switch
        {
            AlignMode.Left => new Vector2(union.X - b.X, 0),
            AlignMode.Right => new Vector2(union.Right - b.Right, 0),
            AlignMode.Top => new Vector2(0, union.Y - b.Y),
            AlignMode.Bottom => new Vector2(0, union.Bottom - b.Bottom),
            AlignMode.CenterHorizontal => new Vector2(union.Center.X - b.Center.X, 0),
            _ => new Vector2(0, union.Center.Y - b.Center.Y),
        };
        return Apply(folio, items, items.Select(x => Delta(x.Box)).ToList(), Text.Format("p23.tx.align", Text.Get("p23.align." + mode)));
    }

    public EditResult Distribute(EntityId folio, IEnumerable<EntityId> ids, DistributeAxis axis)
    {
        var items = Items(folio, ids);
        if (items.Count < 3) return new EditResult(false, Text.Get("p23.distribute.min"), 0);
        bool h = axis == DistributeAxis.Horizontal;
        double Lo(Rect2 b) => h ? b.X : b.Y;
        double Size(Rect2 b) => h ? b.Width : b.Height;
        var order = items.Select((x, i) => (x, i)).OrderBy(t => Lo(t.x.Box) + Size(t.x.Box) / 2).ToList();
        double start = Lo(order[0].x.Box), end = Lo(order[^1].x.Box) + Size(order[^1].x.Box);
        double gap = (end - start - order.Sum(t => Size(t.x.Box))) / (order.Count - 1);
        var deltas = new Vector2[items.Count];
        double cursor = start;
        foreach (var (x, i) in order)
        {
            double d = cursor - Lo(x.Box);
            deltas[i] = h ? new Vector2(d, 0) : new Vector2(0, d);
            cursor += Size(x.Box) + gap;
        }
        return Apply(folio, items, deltas, Text.Format("p23.tx.distribute", Text.Get("p23.distribute." + axis)));
    }

    private EditResult Apply(EntityId folio, List<(FolioEntity E, Rect2 Box)> items, IReadOnlyList<Vector2> deltas, string name)
    {
        if (_doc.InTransaction) return new EditResult(false, Text.Get("p12.edit.nothing"), 0);
        if (items.Any(x => GeneratedContent.IsGenerated(x.E))) return new EditResult(false, Text.Get("p12.edit.generated"), 0);
        var moves = new List<(FolioEntity Before, FolioEntity After)>();
        for (int i = 0; i < items.Count; i++)
        {
            var d = deltas[i];
            if (Math.Abs(d.X) < 1e-9 && Math.Abs(d.Y) < 1e-9) continue;
            moves.Add((items[i].E, (FolioEntity)items[i].E.Translate(d)));
        }
        if (moves.Count == 0) return new EditResult(true, Text.Get("p23.align.nothing"), 0);
        var pairs = new List<(Point2, Point2)>();
        var pins = new List<Point2>();
        foreach (var (before, after) in moves)
        {
            if (before is not SymbolInstance s || _index.Catalog.Find(s.SymbolKey) is not { } def) continue;
            var s2 = (SymbolInstance)after;
            foreach (var cp in def.ConnectionPoints)
            {
                var a = s.Transform.Apply(cp.Position);
                pins.Add(a);
                pairs.Add((a, s2.Transform.Apply(cp.Position)));
            }
        }
        var rubber = WireRubberBand.Compute(_doc, _index, folio, items.Select(x => x.E.Id).ToHashSet(), pins, WireRubberBand.FromPairs(pairs));
        using var tx = _doc.Begin(name);
        foreach (var (_, after) in moves) tx.Update(after);
        foreach (var w in rubber.Moved) tx.Update(w);
        tx.Commit();
        return new EditResult(true, rubber.Disconnected > 0 ? Text.Format("p12.edit.disconnected", rubber.Disconnected) : null, rubber.Disconnected);
    }
}
