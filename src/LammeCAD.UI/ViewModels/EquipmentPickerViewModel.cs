using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using LammeCAD.Application.Localization;
using LammeCAD.Domain.Articles;

namespace LammeCAD.UI.ViewModels;

/// <summary>Ligne de la liste des catégories : titre de groupe (<see cref="IsGroup"/>), ou catégorie et son nombre de matériels (<see cref="Id"/> nul = tout le catalogue).</summary>
public sealed record EquipmentCategoryRow(string? Id, string Label, int Count, bool IsGroup);

/// <summary>Résultat affiché : article et résumé de ses critères (« 3P · 16 A · C »).</summary>
public sealed record EquipmentResultRow(Article Article, string Reference, string Manufacturer, string Designation, string Summary);

/// <summary>
/// Choix guidé d'un matériel (fenêtre « Choisir le matériel ») : catégorie, critères en cascade, recherche par référence ou mots-clés, ou référence
/// libre absente du catalogue. Ne touche pas au document : <see cref="Result"/> est le texte de référence à affecter.
/// </summary>
public sealed class EquipmentPickerViewModel : ObservableObject
{
    private readonly EquipmentPicker _picker;
    private readonly IReadOnlyDictionary<string, EquipmentItem> _byKey;
    private EquipmentResultRow? _selected;
    private string _quantity = "1";

    /// <param name="items">Index du catalogue.</param>
    /// <param name="hint">Catégorie et pôles suggérés par la sélection (nul = tout le catalogue).</param>
    /// <param name="context">Élément concerné (« Q1 · Disjoncteur 3P ») ; vide = consultation, sans affectation.</param>
    /// <param name="current">Référence déjà portée par l'élément (vide : aucune).</param>
    public EquipmentPickerViewModel(IReadOnlyList<EquipmentItem> items, EquipmentHint? hint = null, string context = "", string current = "")
    {
        _picker = new EquipmentPicker(items);
        _byKey = items.ToDictionary(i => i.Article.Key, StringComparer.Ordinal);
        Context = context;
        Current = current.Trim();
        _picker.Apply(hint);
        Refresh();
    }

    public string Context { get; }
    public string Current { get; }
    public bool IsBrowsing => Context.Length == 0;
    public int Total => _picker.Total;

    public IReadOnlyList<EquipmentCategoryRow> Categories { get; private set; } = [];
    public IReadOnlyList<EquipmentFacetState> Facets { get; private set; } = [];
    public IReadOnlyList<EquipmentResultRow> Results { get; private set; } = [];
    public string? Category => _picker.Category;
    public bool HasChoices => _picker.Choices.Count > 0 || _picker.Text.Length > 0;

    public string SearchText
    {
        get => _picker.Text;
        set { if (value == _picker.Text) return; _picker.SetText(value); Refresh(); }
    }

    public EquipmentResultRow? Selected
    {
        get => _selected;
        set { if (SetProperty(ref _selected, value)) { OnPropertyChanged(nameof(Sheet)); OnPropertyChanged(nameof(CanAccept)); } }
    }

    /// <summary>Quantité (décimale, virgule ou point ; 1 par défaut).</summary>
    public string Quantity { get => _quantity; set { if (SetProperty(ref _quantity, value ?? "")) OnPropertyChanged(nameof(CanAccept)); } }

    /// <summary>Vrai si l'utilisateur a demandé de remplacer la référence en place au lieu d'ajouter la nouvelle à la suite.</summary>
    public bool Replace { get; set; }

    public void SelectCategory(string? id)
    {
        if (id == _picker.Category) return;
        _picker.SetCategory(id);
        Refresh();
    }

    public void Choose(EquipmentFacet facet, string? value) { _picker.Choose(facet, value); Refresh(); }
    public void Clear() { _picker.Clear(); Refresh(); OnPropertyChanged(nameof(SearchText)); }

    private void Refresh()
    {
        var keep = _selected?.Article.Key;
        var counts = _picker.CategoryCounts();
        var cats = new List<EquipmentCategoryRow> { new(null, Text.Get("equip.cat.all"), counts.Values.Sum(), false) };
        foreach (var g in EquipmentCategories.All.GroupBy(c => c.Group))
        {
            cats.Add(new(null, Text.Get("equip.group." + g.Key), 0, true));
            cats.AddRange(g.Select(c => new EquipmentCategoryRow(c.Id, Text.Get("equip.cat." + c.Id), counts[c.Id], false)));
        }
        Categories = cats;
        Facets = _picker.Facets();
        Results = _picker.Results().Select(a => new EquipmentResultRow(a, a.Reference.Trim(), a.Manufacturer.Trim(), a.Designation.Trim(), Summary(a))).ToList();
        // une référence saisie exactement est sélectionnée d'office : Entrée suffit
        _selected = Results.FirstOrDefault(r => r.Article.Key == keep)
            ?? (Results.Count > 0 && _picker.Text.Length > 0 && Results[0].Article.Key == CatalogText.Key(_picker.Text) ? Results[0] : null)
            ?? (Results.Count == 1 ? Results[0] : null);
        OnPropertyChanged(string.Empty);
    }

    private string Summary(Article a)
    {
        var item = _byKey[a.Key];
        return string.Join("  ·  ", item.Values.Where(v => v.Key is not (EquipmentFacet.Manufacturer or EquipmentFacet.Series)).Take(6)
            .Select(v => v.Key is EquipmentFacet.Conductors or EquipmentFacet.Levels or EquipmentFacet.PoleCount or EquipmentFacet.Curve or EquipmentFacet.RcdType or EquipmentFacet.Channels or EquipmentFacet.Width or EquipmentFacet.Height or EquipmentFacet.Depth
                ? FacetLabel(v.Key) + " " + v.Value : v.Value));
    }

    public static string FacetLabel(EquipmentFacet f) => Text.Get("equip.facet." + f.ToString().ToLowerInvariant());

    /// <summary>Nombre de résultats, ou explication quand il n'y en a aucun.</summary>
    public string Status
    {
        get
        {
            if (Results.Count > 0) return Text.Format("equip.status.count", Results.Count);
            if (Total == 0) return Text.Get("equip.status.nocatalog");
            if (!HasChoices) return Text.Get("equip.status.emptycategory");
            int all = _picker.EverywhereCount();
            return all > 0 && _picker.Text.Length > 0 ? Text.Format("equip.status.elsewhere", all) : Text.Get("equip.status.none");
        }
    }

    /// <summary>Vrai si le texte saisi ne donne rien ici mais trouve du matériel dans d'autres catégories ou sans les filtres.</summary>
    public bool CanWiden => Results.Count == 0 && _picker.Text.Length > 0 && _picker.EverywhereCount() > 0;

    /// <summary>Même texte dans tout le catalogue, sans catégorie ni critère.</summary>
    public void Widen()
    {
        var text = _picker.Text;
        _picker.Clear();
        _picker.SetCategory(null);
        _picker.SetText(text);
        Refresh();
    }

    /// <summary>Texte saisi utilisable tel quel comme référence absente du catalogue (une seule référence bien formée) ; sinon nul.</summary>
    public string? FreeReference
    {
        get
        {
            var t = _picker.Text.Trim();
            if (t.Length == 0 || t.Contains(' ') || _byKey.ContainsKey(CatalogText.Key(t))) return null;
            var (entries, errors) = ArticleRefText.Parse(t);
            return errors.Count == 0 && entries.Count == 1 ? t : null;
        }
    }

    /// <summary>Fiche du matériel sélectionné : caractéristiques non vides, sans les champs de provenance.</summary>
    public IReadOnlyList<(string Name, string Value)> Sheet => Selected is not { } s ? [] :
        s.Article.Characteristics.Where(c => c.Key != ArticleKeys.Source).OrderBy(c => c.Key == ArticleKeys.Status ? 1 : 0).ThenBy(c => c.Key, StringComparer.CurrentCultureIgnoreCase)
            .Select(c => (c.Key, c.Value))
            .Append((Text.Get("equip.sheet.size"), s.Article.Size is { } z ? string.Create(CultureInfo.CurrentCulture, $"{z.Width:0.#} × {z.Height:0.#} × {z.Depth:0.#} mm") : ""))
            .Append((Text.Get("equip.sheet.weight"), s.Article.Weight is { } w ? string.Create(CultureInfo.CurrentCulture, $"{w:0.###} kg") : ""))
            .Where(c => c.Item2.Length > 0).ToList();

    private decimal? ParsedQuantity =>
        decimal.TryParse(_quantity.Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var q) && q > 0 && q <= ArticleRefText.MaxQuantity ? q : null;

    public bool CanAccept => Selected != null && ParsedQuantity != null;

    /// <summary>Texte de référence choisi (« 2*A9F74216 ») ; nul tant que rien n'est validé.</summary>
    public string? Result { get; private set; }

    /// <summary>Valide le matériel sélectionné.</summary>
    public bool Accept()
    {
        if (!CanAccept) return false;
        Result = WithQuantity(Selected!.Reference);
        return true;
    }

    /// <summary>Valide la référence saisie telle quelle, hors catalogue.</summary>
    public bool AcceptFree()
    {
        if (FreeReference is not { } r || ParsedQuantity == null) return false;
        Result = r.Contains('*') ? r : WithQuantity(r);
        return true;
    }

    private string WithQuantity(string reference) => ParsedQuantity is { } q && q != 1 ? ArticleRefText.Quantity(q) + "*" + reference : reference;

    /// <summary>Référence complète de l'élément : la nouvelle seule (remplacement, ou aucune en place), sinon ajoutée à la suite.</summary>
    public string? Combined => Result == null ? null : Replace || Current.Length == 0 ? Result : Current + "; " + Result;
}
