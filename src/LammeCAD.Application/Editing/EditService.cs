using LammeCAD.Application.Documents;
using LammeCAD.Application.Localization;
using LammeCAD.Application.Scene;
using LammeCAD.Application.Tools;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Layers;
using LammeCAD.Domain.Reports;

namespace LammeCAD.Application.Editing;

/// <summary>Résultat d'une transformation : <see cref="Ok"/> faux = refus (aucun <c>ChangeSet</c>), extrémités de fil laissées en place.</summary>
public sealed record EditResult(bool Ok, string? Message, int Disconnected);

/// <summary>
/// Pivoter, miroir, inverser la sélection (spec P12 § 4). Chaque transformation = une transaction ; les fils non sélectionnés
/// reliés aux broches déplacées suivent (<see cref="WireRubberBand"/>).
/// </summary>
public sealed class EditService
{
    private readonly ProjectDocument _doc;
    private readonly SceneIndex _index;

    public EditService(ProjectDocument doc, SceneIndex index) { _doc = doc; _index = index; }

    /// <summary>Quarts de tour horaires (négatif = anti-horaire) autour du centre de l'enveloppe accroché à la grille.</summary>
    public EditResult Rotate(EntityId folio, IEnumerable<EntityId> ids, int quarterTurns) =>
        Transform(folio, ids, Text.Get("p12.tx.rotate"), (e, c) => e.RotateAround(c, quarterTurns));

    /// <summary>Miroir horizontal autour de l'axe vertical du centre de l'enveloppe accroché à la grille.</summary>
    public EditResult Mirror(EntityId folio, IEnumerable<EntityId> ids) =>
        Transform(folio, ids, Text.Get("p12.tx.mirror"), (e, c) => e.MirrorAcross(c.X));

    private EditResult Transform(EntityId folioId, IEnumerable<EntityId> ids, string name, Func<Entity, Point2, Entity> f)
    {
        var folio = _doc.Get<Folio>(folioId);
        if (folio == null || _doc.InTransaction) return new EditResult(false, Text.Get("p12.edit.nothing"), 0);
        var items = ids.Select(_doc.Get).OfType<FolioEntity>().Where(e => e.FolioId == folioId && e is GraphicShape or TextItem or SymbolInstance or Wire or FolioImage).ToList();
        if (items.Count == 0) return new EditResult(false, Text.Get("p12.edit.nothing"), 0);
        if (items.Any(GeneratedContent.IsGenerated)) return new EditResult(false, Text.Get("p12.edit.generated"), 0);
        var box = Rect2.Empty;
        // texte : son point d'insertion seul (il garde son sens de lecture au miroir ; sa boîte ne serait pas symétrique et l'axe dériverait)
        foreach (var e in items) box = box.Union(e is TextItem t ? new Rect2(t.Position.X, t.Position.Y, 0, 0) : _index.BoundsOf(e.Id));
        var center = Snapper.ToGrid(box.IsEmpty ? Point2.Origin : box.Center, folio.GridSpacing);

        var after = items.Select(e => (FolioEntity)f(e, center)).ToList();
        var pairs = new List<(Point2, Point2)>();
        var pins = new List<Point2>();
        for (int i = 0; i < items.Count; i++)
        {
            if (items[i] is not SymbolInstance s || _index.Catalog.Find(s.SymbolKey) is not { } def) continue;
            var s2 = (SymbolInstance)after[i];
            foreach (var cp in def.ConnectionPoints)
            {
                var a = s.Transform.Apply(cp.Position);
                pins.Add(a);
                pairs.Add((a, s2.Transform.Apply(cp.Position)));
            }
        }
        var rubber = WireRubberBand.Compute(_doc, _index, folioId, items.Select(e => e.Id).ToHashSet(), pins, WireRubberBand.FromPairs(pairs));
        using var tx = _doc.Begin(name);
        foreach (var e in after) tx.Update(e);
        foreach (var w in rubber.Moved) tx.Update(w);
        tx.Commit();
        return new EditResult(true, rubber.Disconnected > 0 ? Text.Format("p12.edit.disconnected", rubber.Disconnected) : null, rubber.Disconnected);
    }

    /// <summary>Toutes les entités sélectionnables du folio : calques masqués et verrouillés exclus (P14 L4-e). Aucune transaction.</summary>
    public IReadOnlyList<EntityId> SelectAll(EntityId folio)
    {
        var layers = LayerTable.Build(_doc.Entities);
        return _doc.EntitiesOf(folio).Where(layers.IsPickable).Select(e => e.Id).ToList();
    }

    /// <summary>Entités sélectionnables du folio (hors contenu généré) qui ne sont pas dans <paramref name="current"/>. Aucune transaction.</summary>
    public IReadOnlyList<EntityId> InvertSelection(EntityId folio, IEnumerable<EntityId> current)
    {
        var cur = current.ToHashSet();
        var layers = LayerTable.Build(_doc.Entities);
        return _doc.EntitiesOf(folio).Where(e => !GeneratedContent.IsGenerated(e) && !cur.Contains(e.Id) && layers.IsPickable(e)).Select(e => e.Id).OrderBy(i => i.Value).ToList();
    }

    /// <summary>Remplace le texte d'un <see cref="TextItem"/> (une transaction ; refus du contenu généré). Faux si rien n'a changé.</summary>
    public bool EditText(EntityId id, string text)
    {
        if (_doc.Get<TextItem>(id) is not { } t || text == null) return false;
        if (GeneratedContent.IsGenerated(t)) throw new InvalidOperationException(Text.Get("p12.edit.generated"));
        if (t.Text == text) return false;
        using var tx = _doc.Begin(Text.Get("p12.tx.text"));
        tx.Update(t with { Text = text });
        tx.Commit();
        return true;
    }
}
