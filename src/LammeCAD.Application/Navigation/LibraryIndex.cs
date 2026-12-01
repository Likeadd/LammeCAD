using LammeCAD.Domain.Symbols;

namespace LammeCAD.Application.Navigation;

/// <summary>Nœud de l'arbre de la bibliothèque : norme, catégorie ou sous-catégorie. <see cref="Count"/> compte aussi les descendants.</summary>
public sealed record LibraryGroup(string Name, IReadOnlyList<LibraryGroup> Groups, IReadOnlyList<SymbolDefinition> Symbols)
{
    public int Count => Symbols.Count + Groups.Sum(g => g.Count);
}

/// <summary>
/// Index de la bibliothèque (spec 18 § 6), pur : norme &gt; catégorie &gt; sous-catégorie (« / »), recherche sans casse ni diacritiques,
/// tous les mots requis, annulable. Le texte cherché est préparé une fois à la construction.
/// </summary>
public sealed class LibraryIndex
{
    private sealed record Indexed(SymbolDefinition Symbol, string Haystack, string[] Path);

    private readonly List<Indexed> _items;

    public LibraryIndex(IEnumerable<SymbolDefinition> symbols)
    {
        _items = symbols
            .OrderBy(s => s.Standard).ThenBy(s => s.Key, StringComparer.Ordinal)
            .Select(s => new Indexed(s,
                GlobalSearchService.Fold(string.Join('\n', new[] { s.Key, s.Name, s.Category, s.FunctionLetter }.Concat(s.Keywords))),
                s.Category.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)))
            .ToList();
    }

    public int Count => _items.Count;

    /// <summary>Nom affiché d'une norme.</summary>
    public static string StandardName(SymbolStandard standard) => standard.ToString().ToUpperInvariant();

    public IReadOnlyList<SymbolDefinition> Search(string? query, CancellationToken cancel = default) =>
        Matches(query, cancel).Select(i => i.Symbol).ToList();

    /// <summary>Arbre des symboles répondant à la recherche (requête vide : toute la bibliothèque).</summary>
    public IReadOnlyList<LibraryGroup> Tree(string? query, CancellationToken cancel = default) =>
        Matches(query, cancel)
            .GroupBy(i => i.Symbol.Standard)
            .Select(g => Build(StandardName(g.Key), g.ToList(), 0))
            .ToList();

    public Task<IReadOnlyList<LibraryGroup>> TreeAsync(string? query, CancellationToken cancel) => Task.Run(() => Tree(query, cancel), cancel);

    private List<Indexed> Matches(string? query, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        var words = GlobalSearchService.Fold(query ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return _items;
        var found = new List<Indexed>();
        for (int i = 0; i < _items.Count; i++)
        {
            if (i % 128 == 0) cancel.ThrowIfCancellationRequested();
            var item = _items[i];
            if (words.All(w => item.Haystack.Contains(w, StringComparison.Ordinal))) found.Add(item);
        }
        return found;
    }

    private static LibraryGroup Build(string name, List<Indexed> items, int depth) => new(
        name,
        items.Where(i => i.Path.Length > depth)
            .GroupBy(i => i.Path[depth], StringComparer.CurrentCultureIgnoreCase)
            .OrderBy(g => g.Key, StringComparer.CurrentCulture)
            .Select(g => Build(g.Key, g.ToList(), depth + 1))
            .ToList(),
        items.Where(i => i.Path.Length == depth).Select(i => i.Symbol).ToList());
}
