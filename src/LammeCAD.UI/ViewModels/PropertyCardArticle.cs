using LammeCAD.Application.Localization;
using LammeCAD.Domain.Articles;

namespace LammeCAD.UI.ViewModels;

/// <summary>État de l'indicateur « référence affectée » de la carte de propriétés.</summary>
public enum ArticleIndicatorState { None, Known, Unknown, NoCatalog }

/// <summary>Résumé de l'article affecté à l'élément sélectionné, résolu dans la base d'articles (fabricant, référence, désignation).</summary>
public sealed record ArticleIndicator(ArticleIndicatorState State, string Message)
{
    public static ArticleIndicator Describe(string? refText, IArticleCatalog? catalog)
    {
        var (entries, _) = ArticleRefText.Parse(refText);
        if (entries.Count == 0) return new(ArticleIndicatorState.None, Text.Get("p19.card.article.none"));
        if (catalog == null) return new(ArticleIndicatorState.NoCatalog, Text.Get("p19.card.article.nocatalog"));
        var lines = new List<string>();
        var unknown = false;
        foreach (var e in entries)
        {
            if (catalog.Find(e.Reference) is not { } a) { unknown = true; lines.Add(Text.Format("p19.card.article.unknown", e.Reference)); continue; }
            var head = string.Join(" ", new[] { a.Manufacturer.Trim(), a.Reference.Trim() }.Where(s => s.Length > 0));
            var text = a.Designation.Trim().Length > 0 ? head + " — " + a.Designation.Trim() : head;
            lines.Add(Text.Format("p19.card.article.ok", e.Quantity == 1 ? text : ArticleRefText.Quantity(e.Quantity) + " × " + text));
        }
        var associated = ArticleAssociates.Suggest(entries, catalog);
        if (associated.Count > 0) lines.Add(Text.Format("p22.card.associated", string.Join(", ", associated.Take(6).Select(s => s.Reference)) + (associated.Count > 6 ? ", …" : "")));
        return new(unknown ? ArticleIndicatorState.Unknown : ArticleIndicatorState.Known, string.Join(Environment.NewLine, lines));
    }
}
