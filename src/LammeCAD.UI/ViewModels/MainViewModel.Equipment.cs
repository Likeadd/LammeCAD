using LammeCAD.Application.Localization;
using LammeCAD.Application.Tagging;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;

namespace LammeCAD.UI.ViewModels;

/// <summary>Choix guidé du matériel (<c>component.article.choose</c>) et propriétés du composant ouvertes par un double-clic.</summary>
public sealed partial class MainViewModel
{
    private IReadOnlyList<EquipmentItem>? _equipment;

    /// <summary>Catalogue classé, calculé à la première demande et gardé jusqu'à la prochaine modification de la base.</summary>
    private IReadOnlyList<EquipmentItem> Equipment => _equipment ??= ArticleCatalog == null ? [] : EquipmentItem.Index(ArticleCatalog.All);

    private void RegisterEquipmentCommands() =>
        Reg("component.article.choose", "Choisir le matériel (catégories, filtres)…", "Composants", "F-09", null, p => Guard(() => ChooseEquipment(p as string)), _ => ArticleCatalog != null);

    /// <summary>Nom affiché des éléments concernés : « Q1 · Disjoncteur 3P », ou leur nombre.</summary>
    private string SelectionTitle(IReadOnlyList<EntityId> ids)
    {
        if (ids.Count == 0) return "";
        if (ids.Count > 1) return Text.Format("equip.context.many", ids.Count);
        if (Doc.Get(ids[0]) is not SymbolInstance s) return Text.Get("equip.context.one");
        var title = string.Join(" · ", new[] { TagOf(s), Catalog.Find(s.SymbolKey)?.Name ?? "" }.Where(t => t.Length > 0));
        return title.Length > 0 ? title : Text.Get("equip.context.one");
    }

    /// <summary>Référence déjà portée (composant d'abord, sinon l'entité), comme l'affectation et la nomenclature.</summary>
    private string CurrentReference(IReadOnlyList<EntityId> ids)
    {
        if (ids.Count != 1 || Doc.Get(ids[0]) is not { } e) return "";
        if (e is SymbolInstance { ComponentId: { } c } && Doc.Get<Component>(c) is { } comp) e = comp;
        return ProjectArticleRefs.Read(e) ?? "";
    }

    private EquipmentHint? HintFor(IReadOnlyList<EntityId> ids)
    {
        var hints = ids.Select(id => EquipmentCategories.ForEntity(Doc.Get(id))).Distinct().ToList();
        return hints.Count == 1 ? hints[0] : null;
    }

    /// <param name="categoryId">Catégorie imposée (nul : d'après la sélection).</param>
    private void ChooseEquipment(string? categoryId)
    {
        if (ArticleCatalog == null) throw new InvalidOperationException(Text.Get("breaker.err.nocatalog"));
        var rows = SelectionIds().Where(id => Doc.Get(id) is { } e && ProjectArticleRefs.CanHold(e)).ToList();
        var hint = categoryId != null ? new EquipmentHint(categoryId, HintFor(rows)?.Poles) : HintFor(rows);
        var picker = new EquipmentPickerViewModel(Equipment, hint, SelectionTitle(rows), CurrentReference(rows));
        if (Ui.PickEquipment(picker) && rows.Count > 0 && picker.Combined is { } reference) { AssignArticle(reference); NoteVariantArticles(); }
    }

    /// <summary>Formulaire des propriétés du ou des symboles sélectionnés.</summary>
    private ComponentPropertiesForm NewPropertiesForm(IReadOnlyList<EntityId> symbols)
    {
        var title = SelectionTitle(symbols);
        string? Pick()
        {
            if (ArticleCatalog == null) { Ui.Warn(Text.Get("breaker.err.nocatalog")); return null; }
            var picker = new EquipmentPickerViewModel(Equipment, HintFor(symbols), title);
            return Ui.PickEquipment(picker) && picker.Result is { } r ? OfferAssociates(r) : null;
        }
        string? Apply(ComponentProperties changes)
        {
            try
            {
                IReadOnlyList<string> warnings;
                using (var tx = Doc.Begin(Text.Get("p12.tx.component.properties")))
                {
                    warnings = ComponentProps.Apply(symbols, changes);
                    if (changes.Article != null) Automation.SyncReferences(symbols);
                    tx.Commit();
                }
                Log(Text.Get("p12.l2.props.done"));
                foreach (var w in warnings) Log(w);
                return null;
            }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException) { return ex.Message; }
        }
        return new ComponentPropertiesForm(title, ComponentProps.Read(symbols), r => ArticleCatalog?.Find(r), Pick, Apply);
    }

    /// <summary>
    /// Double-clic sur le folio : sélectionne l'objet visé et ouvre ses propriétés (fenêtre du composant pour un symbole, inspecteur sinon).
    /// Faux s'il n'y a rien sous le curseur.
    /// </summary>
    public bool OpenPropertiesAt(FolioViewModel folio, Domain.Geometry.Point2 world)
    {
        if (Index.HitTest(folio.FolioId, world, folio.Context.PickToleranceMm) is not { } id) return false;
        folio.Selection.Set(new[] { id });
        folio.RaiseRedraw();
        if (Doc.Get(id) is SymbolInstance) Registry.Execute("component.edit.properties");
        else ShowPanel?.Invoke("properties");
        return true;
    }
}
