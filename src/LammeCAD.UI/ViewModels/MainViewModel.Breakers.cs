using System.Globalization;
using LammeCAD.Application.Localization;
using LammeCAD.Domain.Articles;

namespace LammeCAD.UI.ViewModels;

/// <summary>Choix sans formulaire (tests, macros) : fabricant (vide = tous), pôles, calibre, courbe ; référence imposée parmi les candidats.</summary>
public sealed record BreakerChoiceArgs(string Manufacturer, string Poles, double Rating, string Curve, string? Reference = null);

/// <summary>
/// Choix d'un disjoncteur modulaire par ses caractéristiques (fabricant, pôles, calibre, courbe) dans la base d'articles : la référence trouvée
/// est affectée aux symboles sélectionnés comme par « Affecter un article », donc reprise par la nomenclature.
/// </summary>
public sealed partial class MainViewModel
{
    private void RegisterBreakerCommands()
    {
        RegisterEquipmentCommands();
        Reg("component.breaker.choose", "Choisir un disjoncteur (fabricant, pôles, calibre, courbe)…", "Composants", "F-09", null,
            p => Guard(() => ChooseBreaker(p as BreakerChoiceArgs)), _ => ArticleCatalog != null && SelectionIds().Count > 0);
    }

    /// <summary>Sans paramètre : choix guidé ouvert sur les disjoncteurs ; avec (tests, macros) : premier article correspondant, par fabricant puis référence.</summary>
    private void ChooseBreaker(BreakerChoiceArgs? given)
    {
        if (given == null) { ChooseEquipment("breaker"); return; }
        var cat = ArticleCatalog ?? throw new InvalidOperationException(Text.Get("breaker.err.nocatalog"));
        if (SelectionIds().Count == 0) throw new InvalidOperationException(Text.Get("mvm-reports.012"));
        var all = cat.Search(new ArticleQuery(IncludeObsolete: false, Limit: 10_000)).Where(BreakerSelector.IsModularBreaker).ToList();
        var any = Text.Get("breaker.any");
        string man = given.Manufacturer, poles = given.Poles, curve = given.Curve, rating = given.Rating.ToString(CultureInfo.InvariantCulture);
        var spec = new BreakerSpec(BreakerSelector.NormalizePoles(poles) ?? throw new ArgumentException(Text.Get("breaker.err.poles")),
            BreakerSelector.ParseAmps(rating) ?? throw new ArgumentException(Text.Get("breaker.err.rating")),
            BreakerSelector.NormalizeCurve(curve) ?? throw new ArgumentException(Text.Get("breaker.err.curve")));
        var matches = BreakerSelector.Find(all, spec, man);
        string label = Text.Format("breaker.spec", spec.Poles, spec.Rating.ToString(CultureInfo.CurrentCulture), spec.Curve, man.Length == 0 ? any : man);
        if (matches.Count == 0) { Ui.Warn(Text.Format("breaker.none", label)); return; }

        string reference = given.Reference ?? matches[0].Reference;
        if (!matches.Any(a => string.Equals(a.Reference, reference, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException(Text.Format("breaker.err.notmatch", reference, label));
        AssignArticle(reference);
    }
}
