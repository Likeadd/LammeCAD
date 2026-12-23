using LammeCAD.Application.Articles;
using LammeCAD.Application.Localization;
using LammeCAD.Application.Tools;
using LammeCAD.Domain.Entities;

namespace LammeCAD.UI.ViewModels;

/// <summary>Paramètre de <c>article.insert</c> : référence de l'article dont le symbole maître est posé.</summary>
public sealed record ArticleInsertArgs(string Reference);

/// <summary>
/// Connectivité article ↔ symboles (lot V6 2) : les canaux d'un article portent les repères de bornes du matériel ; insertion du
/// symbole maître par l'article, contrôle et application des repères de broches.
/// </summary>
public sealed partial class MainViewModel
{
    private void RegisterConnectivityCommands()
    {
        const string C = "Catalogue d'articles";
        Reg("article.insert", "Insérer par article…", C, "F-09", null, p => RunTagging(() => InsertByArticle(p as ArticleInsertArgs)), _ => ActiveFolio != null && ArticleCatalog != null);
        Reg("article.pins.check", "Contrôler les repères de broches", C, "F-09", null, _ => RunTagging(CheckPins), _ => ArticleCatalog != null);
        Reg("article.pins.apply", "Appliquer les repères de l'article", C, "F-09", null, p => RunTagging(() => ApplyPins(p)), _ => ArticleCatalog != null);
    }

    private void InsertByArticle(ArticleInsertArgs? given)
    {
        var folio = ActiveFolio ?? throw new InvalidOperationException(Text.Get("t6.place.nofolio"));
        var reference = given?.Reference;
        if (reference == null)
        {
            var text = Ui.PromptText(Text.Get("cmd.article.insert"), Text.Get("v6.art.search"), "");
            if (text == null) return;
            var found = ArticleSvc.InsertableArticles(text, 200);
            if (found.Count == 0) throw new InvalidOperationException(Text.Format("v6.art.none", text));
            var names = found.Select(a => a.Designation.Trim().Length > 0 ? $"{a.Reference} — {a.Designation.Trim()}" : a.Reference).ToList();
            if (ChooseIndex(Text.Get("cmd.article.insert"), Text.Get("v6.art.pick"), names) is not { } i) return;
            reference = found[i].Reference;
        }
        var article = ArticleCatalog?.Find(reference) ?? throw new InvalidOperationException(Text.Format("v6.art.unknown", reference));
        var key = ArticleService.MasterSymbol(article);
        if (key == null || Catalog.Find(key) == null) throw new InvalidOperationException(Text.Format("v6.art.nosymbol", article.Reference));
        var refText = article.Reference;
        folio.SetTool(new InsertSymbolTool(folio.Context, key, onPlaced: id =>
        {
            Tagging.AutoTagInserted(id);
            ArticleSvc.BindPlaced(id, refText);
            Automation.SyncReferences(new[] { id });
        }));
        Log(Text.Format("v6.art.click", article.Reference, key));
    }

    private void CheckPins()
    {
        var issues = ArticleSvc.CheckPins();
        Log(Text.Format("v6.pins.checked", issues.Count));
        foreach (var i in issues.Take(50)) Log("  " + i.Detail);
    }

    private void ApplyPins(object? p)
    {
        IReadOnlyCollection<EntityId>? only = p switch
        {
            IReadOnlyCollection<EntityId> ids => ids,
            _ when ActiveFolio != null && SelectedSymbols().Count > 0 => SelectedSymbols().ToList(),
            _ => null,
        };
        int n = ArticleSvc.ApplyPins(only);
        Log(Text.Format("v6.pins.applied", n));
    }
}
