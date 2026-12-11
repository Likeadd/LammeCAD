using System.Globalization;
using System.Text.RegularExpressions;

namespace LammeCAD.Domain.Articles;

/// <summary>Article classé, prêt à filtrer : catégorie, critères lisibles et texte de recherche plié.</summary>
public sealed record EquipmentItem(Article Article, string Category, IReadOnlyDictionary<EquipmentFacet, string> Values, string Haystack, string Compact)
{
    public static EquipmentItem From(Article a)
    {
        var cat = EquipmentCategories.Of(a);
        var hay = CatalogText.Fold(string.Join(' ', new[] { a.Reference, a.Manufacturer, a.Family, a.Designation, a.Supplier, a.SupplierReference }
            .Concat(a.Characteristics.Where(kv => kv.Key != ArticleKeys.Source && kv.Key != ArticleKeys.Status).Select(kv => kv.Value))));
        return new EquipmentItem(a, cat, EquipmentCategories.Read(a, cat), hay, hay.Replace(" ", "", StringComparison.Ordinal));
    }

    /// <summary>Index du catalogue (articles obsolètes exclus), trié par fabricant puis référence. Coûteux (pliage) : à garder tant que le catalogue ne change pas.</summary>
    public static IReadOnlyList<EquipmentItem> Index(IEnumerable<Article> articles) =>
        articles.Where(a => !a.Obsolete).AsParallel().AsOrdered().Select(From).ToList()
            .OrderBy(i => i.Article.Manufacturer, StringComparer.OrdinalIgnoreCase).ThenBy(i => i.Article.Key, StringComparer.Ordinal).ToList();
}

/// <summary>Valeur proposée pour un critère et nombre de matériels correspondants.</summary>
public sealed record EquipmentOption(string Value, int Count);

/// <summary>Critère de la catégorie courante : valeurs encore possibles (compte tenu des AUTRES critères) et valeur choisie.</summary>
public sealed record EquipmentFacetState(EquipmentFacet Facet, IReadOnlyList<EquipmentOption> Options, string? Selected);

/// <summary>
/// Choix guidé d'un matériel : catégorie, critères en cascade et recherche libre. Les valeurs proposées pour un critère sont celles des matériels qui
/// respectent tous les autres choix : une combinaison proposée donne toujours au moins un résultat. Un matériel dont la valeur est inconnue
/// n'apparaît plus dès que ce critère est choisi.
/// </summary>
public sealed partial class EquipmentPicker
{
    private readonly IReadOnlyList<EquipmentItem> _items;
    private readonly Dictionary<EquipmentFacet, string> _choices = new();
    private string[] _words = Array.Empty<string>();
    private string _folded = "";

    public EquipmentPicker(IReadOnlyList<EquipmentItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        _items = items;
    }

    /// <summary>Catégorie (nul = tout le catalogue).</summary>
    public string? Category { get; private set; }
    public string Text { get; private set; } = "";
    public IReadOnlyDictionary<EquipmentFacet, string> Choices => _choices;
    public int Total => _items.Count;

    /// <summary>Change de catégorie ; les choix communs aux deux catégories sont gardés s'ils donnent encore un résultat.</summary>
    public void SetCategory(string? id)
    {
        var cat = EquipmentCategories.Find(id);
        Category = cat?.Id;
        var kept = _choices.Where(c => cat != null && cat.Facets.Contains(c.Key)).ToList();
        _choices.Clear();
        foreach (var (f, v) in kept)
        {
            _choices[f] = v;
            if (!Matches(null).Any()) _choices.Remove(f);
        }
    }

    public void SetText(string? text)
    {
        Text = text ?? "";
        _folded = CatalogText.Fold(Text);
        _words = _folded.Split(' ', StringSplitOptions.RemoveEmptyEntries);
    }

    /// <summary>Choisit (ou retire : nul) la valeur d'un critère.</summary>
    public void Choose(EquipmentFacet facet, string? value)
    {
        if (string.IsNullOrEmpty(value)) _choices.Remove(facet);
        else _choices[facet] = value;
    }

    /// <summary>Choix initial d'après l'élément du schéma : les pôles ne sont retenus que si la base en contient.</summary>
    public void Apply(EquipmentHint? hint)
    {
        if (hint == null) return;
        SetCategory(hint.CategoryId);
        if (hint.Poles == null || Facets().FirstOrDefault(f => f.Facet == EquipmentFacet.Poles) is not { } poles) return;
        if (poles.Options.Any(o => o.Value == hint.Poles)) Choose(EquipmentFacet.Poles, hint.Poles);
    }

    public void Clear()
    {
        _choices.Clear();
        SetText("");
    }

    private bool MatchesText(EquipmentItem i)
    {
        foreach (var w in _words)
            if (!i.Haystack.Contains(w, StringComparison.Ordinal) && !(w.Any(char.IsAsciiDigit) && i.Compact.Contains(w, StringComparison.Ordinal))) return false;
        return true;
    }

    private IEnumerable<EquipmentItem> Matches(EquipmentFacet? except)
    {
        foreach (var i in _items)
        {
            if (Category != null && i.Category != Category) continue;
            bool ok = true;
            foreach (var (f, v) in _choices)
                if (f != except && (!i.Values.TryGetValue(f, out var x) || x != v)) { ok = false; break; }
            if (ok && MatchesText(i)) yield return i;
        }
    }

    /// <summary>Matériels retenus : référence exacte, puis références commençant par le texte, puis le reste.</summary>
    public IReadOnlyList<Article> Results()
    {
        var hits = Matches(null).Select(i => i.Article);
        if (_folded.Length == 0) return hits.ToList();
        return hits.OrderBy(a => a.Key == _folded ? 0 : a.Key.StartsWith(_folded, StringComparison.Ordinal) ? 1 : 2).ToList();   // tri stable
    }

    /// <summary>Résultats du texte seul dans tout le catalogue (pour proposer d'élargir une recherche vide).</summary>
    public int EverywhereCount() => _words.Length == 0 ? _items.Count : _items.Count(MatchesText);

    /// <summary>Nombre de matériels par catégorie pour le texte saisi (catégories vides comprises, à 0).</summary>
    public IReadOnlyDictionary<string, int> CategoryCounts()
    {
        var d = EquipmentCategories.All.ToDictionary(c => c.Id, _ => 0, StringComparer.Ordinal);
        foreach (var i in _items)
            if (MatchesText(i)) d[i.Category]++;
        return d;
    }

    /// <summary>Critères de la catégorie courante ayant au moins une valeur, dans l'ordre de la catégorie ; toutes catégories : fabricant seul.</summary>
    public IReadOnlyList<EquipmentFacetState> Facets()
    {
        var list = new List<EquipmentFacetState>();
        foreach (var f in EquipmentCategories.Find(Category)?.Facets ?? new[] { EquipmentFacet.Manufacturer })
        {
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var i in Matches(f))
            {
                var v = i.Values.GetValueOrDefault(f);
                if (v != null) counts[v] = counts.GetValueOrDefault(v) + 1;
            }
            var sel = _choices.GetValueOrDefault(f);
            if (counts.Count == 0 && sel == null) continue;
            if (sel != null) counts.TryAdd(sel, 0);
            list.Add(new EquipmentFacetState(f, counts.Select(c => new EquipmentOption(c.Key, c.Value)).Order(OptionOrder).ToList(), sel));
        }
        return list;
    }

    /// <summary>Ordre naturel : « 6 A » avant « 10 A », « 0,16…0,25 A » avant « 1…1,6 A » ; à nombre égal, ordre alphabétique.</summary>
    private static readonly IComparer<EquipmentOption> OptionOrder = Comparer<EquipmentOption>.Create((x, y) =>
    {
        int c = First(x.Value).CompareTo(First(y.Value));
        return c != 0 ? c : string.Compare(x.Value, y.Value, StringComparison.OrdinalIgnoreCase);
    });

    private static double First(string s)
    {
        var m = NumberRx().Match(s);
        return m.Success ? double.Parse(m.Value.Replace(',', '.'), CultureInfo.InvariantCulture) : double.MaxValue;
    }

    [GeneratedRegex(@"\d+(?:[.,]\d+)?", RegexOptions.CultureInvariant)]
    private static partial Regex NumberRx();
}
