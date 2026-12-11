using System.IO;
using LammeCAD.Application.Localization;
using LammeCAD.Application.Revisions;
using LammeCAD.Application.Variants;
using LammeCAD.Domain;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Reports;
using LammeCAD.Infrastructure.Export;
using LammeCAD.Infrastructure.Locking;
using LammeCAD.Infrastructure.Persistence;

namespace LammeCAD.UI.ViewModels;

/// <summary>Commandes des variantes : choix de la variante active, présence des éléments, matériel propre, enregistrement séparé.</summary>
public sealed partial class MainViewModel
{
    /// <summary>Service des variantes du projet ouvert (sans état : relit le projet).</summary>
    public VariantService Variants => new(Doc);

    /// <summary>Ouvre la fenêtre des variantes (remplacée dans les tests).</summary>
    public Action<MainViewModel>? VariantsOpener { get; set; } = VariantsWindow.ShowSingle;

    private void RegisterVariantCommands()
    {
        const string R = "Révisions", C = "Composants", F = "F-21";
        bool Writable() => Doc is { IsReadOnly: false };
        bool HasVariants() => Doc != null && VariantTable.Of(Doc.Info).Variants.Count > 0;
        Reg("variant.manage", "Variantes du projet…", R, F, null, _ => VariantsOpener?.Invoke(this), _ => Doc != null, sep: true);
        Reg("variant.activate", "Tout le projet (aucune variante active)", R, F, null, p => Guard(() => ActivateVariant(p as string)), _ => Writable() && HasVariants());
        Reg("variant.extract", "Enregistrer la variante en projet séparé…", R, F, null, p => Guard(() => ExtractVariant(p as string)), _ => HasVariants());
        Reg("variant.assign", "Présence dans les variantes…", C, F, null, p => Guard(() => AssignVariants(p)), _ => Writable() && ActiveFolio != null, sep: true);
        Reg("variant.article", "Matériel propre à la variante active…", C, F, null, _ => Guard(ChooseVariantArticle), _ => Writable() && Doc != null && VariantTable.Of(Doc.Info).Active != null);
    }

    /// <summary>Choisit la variante affichée, imprimée et exportée ; nul : tout le projet.</summary>
    public void ActivateVariant(string? id)
    {
        if (VariantTable.Of(Doc.Info).Active?.Id == id) return;
        Variants.Activate(id);
        Log(id == null ? Text.Get("variant.log.all") : Text.Format("variant.log.active", VariantTable.Of(Doc.Info).Active!.Name));
        if (Doc.Folios.Any(EndFolioGenerator.IsGeneratedFolio)) Log(Text.Get("variant.log.lists"));
    }

    /// <summary>Présence de la sélection (ou du folio actif si rien n'est sélectionné) ; un paramètre désigne l'élément ou le folio visé.</summary>
    private void AssignVariants(object? p)
    {
        if (VariantTable.Of(Doc.Info).Variants.Count == 0)
        {
            if (Ui.AskYesNo(Text.Get("variant.ask.first"))) VariantsOpener?.Invoke(this);
            return;
        }
        var ids = p is EntityId one ? new List<EntityId> { one } : SelectionIds();
        if (ids.Count == 0) ids.Add(ActiveFolio!.FolioId);
        var svc = Variants;
        var usable = ids.Where(svc.CanAssign).ToList();
        if (usable.Count == 0) { Ui.Warn(Text.Get("variant.warn.generated")); return; }

        var table = svc.Table;
        string yes = Text.Get("p14.f.yes"), no = Text.Get("p14.f.no");
        var first = svc.Expand(usable[0]).First();
        var present = table.Variants.ToDictionary(v => v.Id, v => !table.Members.TryGetValue(first, out var m) || m.Contains(v.Id));
        var fields = table.Variants.Select(v => new FormField(v.Name, () => present[v.Id] ? yes : no, t => present[v.Id] = t == yes, new[] { yes, no })).ToList();
        var subject = usable.Count > 1 ? Text.Format("equip.context.many", usable.Count)
            : Doc.Get(usable[0]) is Folio f ? Text.Format("variant.assign.folio", f.Name) : SelectionTitle(usable);
        if (!Ui.EditForm(Text.Format("variant.assign.title", subject), fields, () => null)) return;
        var chosen = table.Variants.Where(v => present[v.Id]).ToList();
        bool everywhere = chosen.Count == table.Variants.Count;
        int n = svc.Assign(usable, everywhere ? null : chosen.Select(v => v.Id));
        Log(Text.Format("variant.log.assigned", n, everywhere ? Text.Get("variant.everywhere")
            : chosen.Count == 0 ? Text.Get("variant.nowhere") : string.Join(", ", chosen.Select(v => v.Name))));
    }

    /// <summary>Porteurs d'article de la sélection : le composant d'un symbole, sinon l'élément.</summary>
    private List<EntityId> ArticleHolders() => SelectionIds()
        .Select(id => Doc.Get(id) is SymbolInstance { ComponentId: { } c } ? c : id)
        .Where(id => Doc.Get(id) is { } e && ProjectArticleRefs.CanHold(e)).Distinct().ToList();

    private void ChooseVariantArticle()
    {
        var table = VariantTable.Of(Doc.Info);
        if (table.Active is not { } active) { Ui.Warn(Text.Get("variant.warn.noactive")); return; }
        var holders = ArticleHolders();
        if (holders.Count == 0) throw new InvalidOperationException(Text.Get("mvm-reports.012"));
        var current = table.Articles.GetValueOrDefault((active.Id, holders[0]));
        if (current != null)
        {
            var answer = Ui.AskYesNoCancel(Text.Format("variant.ask.common", current, active.Name));
            if (answer == null) return;
            if (answer == true)
            {
                Variants.SetArticle(active.Id, holders, null);
                Log(Text.Format("variant.log.common", active.Name));
                return;
            }
        }
        string? reference;
        var selection = SelectionIds();
        if (ArticleCatalog == null) reference = Ui.PromptText(Text.Format("variant.article.title", active.Name), Text.Get("mvm-reports.010"), current ?? "");
        else
        {
            var picker = new EquipmentPickerViewModel(Equipment, HintFor(selection), Text.Format("variant.article.title", active.Name) + " · " + SelectionTitle(selection),
                current ?? CurrentReference(selection));
            reference = Ui.PickEquipment(picker) ? picker.Combined : null;
        }
        if (string.IsNullOrWhiteSpace(reference)) return;
        Variants.SetArticle(active.Id, holders, reference);
        Log(Text.Format("variant.log.article", reference, active.Name));
    }

    /// <summary>Le matériel commun vient de changer alors que la variante active a le sien : sans cet avis, la nomenclature semblerait ne pas suivre.</summary>
    private void NoteVariantArticles()
    {
        var table = VariantTable.Of(Doc.Info);
        if (table.Active is { } a && ArticleHolders().Any(id => table.Articles.ContainsKey((a.Id, id)))) Ui.Info(Text.Format("variant.info.common", a.Name));
    }

    /// <summary>Écrit la variante dans un nouveau fichier projet, sans les autres variantes ; le projet ouvert n'est pas modifié.</summary>
    public void ExtractVariant(string? id)
    {
        var table = VariantTable.Of(Doc.Info);
        var v = id == null ? table.Active : table.Variants.FirstOrDefault(x => x.Id == id);
        if (v == null) { Ui.Warn(Text.Get("variant.warn.noactive")); return; }
        var name = (Doc.Info?.Name ?? "projet") + " - " + v.Name;
        var chosen = Ui.PickSaveFile(FileFilter, Text.Get("variant.extract.title"), ".vcad", string.Join("_", name.Split(Path.GetInvalidFileNameChars())));
        if (chosen == null) return;
        if (_path != null && SamePath(chosen, _path)) { Ui.Warn(Text.Get("p14.f.copy.same")); return; }
        using var guard = ProjectFileLock.TryAcquire(chosen);
        if (guard == null) { Ui.Warn(Text.Get("p14.f.copy.locked")); return; }
        try
        {
            var view = VariantProjection.Build(Doc, v.Id);
            using (var tx = view.Begin("Variante")) { tx.Update(view.Info! with { Name = name }); tx.Commit(); }
            ProjectStore.SaveCopy(view, new RevisionLog(), chosen);
            Log(Text.Format("variant.log.extract", v.Name, chosen));
        }
        catch (Exception ex) when (Io(ex)) { Ui.Error(Text.Format("p14.f.copy.fail", ex.Message)); }
    }

    internal void ExportTable(string name, ExportSheet sheet) => RunExchange(() => Export(null, name, new[] { sheet }));
}
