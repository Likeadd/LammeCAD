using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace LammeCAD.UI.ViewModels;

/// <summary>Un résultat de la recherche rapide de symbole.</summary>
public sealed record SymbolHit(string Key, string Name, string Detail);

/// <summary>
/// Recherche rapide de symbole au curseur (touche S) : sans saisie, les symboles récents ; avec saisie, tous les mots doivent figurer dans le nom, la clé, la catégorie
/// ou les mots-clés (casse et accents ignorés), noms commençant par le premier mot en tête. Aucun accès disque : lit le catalogue déjà chargé.
/// </summary>
public sealed class SymbolQuickSearchViewModel : ObservableObject
{
    public const int MaxResults = 12;
    private readonly MainViewModel _main;
    private string _query = "";
    private int _selected;

    public SymbolQuickSearchViewModel(MainViewModel main) { _main = main; Results = Compute(); }

    public string Query
    {
        get => _query;
        set { if (SetProperty(ref _query, value ?? "")) { Results = Compute(); Selected = 0; OnPropertyChanged(nameof(Results)); } }
    }

    public IReadOnlyList<SymbolHit> Results { get; private set; }

    public int Selected { get => _selected; set => SetProperty(ref _selected, Results.Count == 0 ? -1 : Math.Clamp(value, 0, Results.Count - 1)); }

    public void Move(int delta) => Selected = _selected + delta;

    private IReadOnlyList<SymbolHit> Compute()
    {
        var catalog = _main.VisibleSymbols;   // bases actives du projet
        var words = _query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (words.Length == 0)
            return _main.Library.Recent.Select(k => catalog.Find(k)).Where(d => d != null).Take(MaxResults)
                .Select(d => new SymbolHit(d!.Key, d.Name.Length > 0 ? d.Name : d.Key, d.Category)).ToList();
        var cmp = CultureInfo.CurrentCulture.CompareInfo;
        const CompareOptions o = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;
        bool Has(string text, string w) => text.Length > 0 && cmp.IndexOf(text, w, o) >= 0;
        return catalog.All
            .Where(d => words.All(w => Has(d.Name, w) || Has(d.Key, w) || Has(d.Category, w) || d.Keywords.Any(k => Has(k, w))))
            .OrderBy(d => cmp.IsPrefix(d.Name, words[0], o) ? 0 : 1).ThenBy(d => d.Name, StringComparer.CurrentCulture)
            .Take(MaxResults).Select(d => new SymbolHit(d.Key, d.Name.Length > 0 ? d.Name : d.Key, d.Category)).ToList();
    }

    /// <summary>Choisit le résultat courant : l'outil d'insertion est posé sur ce symbole. Faux si rien n'est sélectionné.</summary>
    public bool Accept() => _selected >= 0 && _selected < Results.Count && _main.StartSymbolInsertion(Results[_selected].Key);
}
