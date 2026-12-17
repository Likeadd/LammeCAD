namespace LammeCAD.Domain.Articles;

/// <summary>
/// Critères de recherche. <see cref="Text"/> : mots (pliés, séparés par des espaces) tous présents dans la référence, le fabricant,
/// la famille, la désignation, le fournisseur ou les caractéristiques. Filtres <see cref="Family"/>, <see cref="Manufacturer"/>,
/// <see cref="Supplier"/> : égalité pliée (vide = tous). <see cref="Limit"/> borné à [1, 10 000].
/// <see cref="SymbolKey"/> : ne garde que les articles dont <c>SymbolKeys</c> ou un canal citent cette clé exacte (vide = tous).
/// </summary>
public sealed record ArticleQuery(string Text = "", string Family = "", string Manufacturer = "", string Supplier = "",
    bool IncludeObsolete = true, int Limit = 200, string SymbolKey = "");

/// <summary>Catalogue d'articles (le domaine ne connaît pas le stockage : mémoire, <c>.vlib</c>).</summary>
public interface IArticleCatalog
{
    /// <summary>Article de clé <see cref="CatalogText.Key"/>(<paramref name="reference"/>), sinon nul.</summary>
    Article? Find(string? reference);
    /// <summary>Tous les articles, triés par clé ordinale.</summary>
    IEnumerable<Article> All { get; }
    /// <summary>Résultats classés : référence exacte, puis préfixe de référence, puis autres ; à égalité, clé ordinale.</summary>
    IReadOnlyList<Article> Search(ArticleQuery query);
    /// <summary>Devise des prix (« » : non précisée). Deux nomenclatures de devises différentes ne se comparent pas.</summary>
    string Currency => "";
}

/// <summary>Recherche commune aux implémentations (balayage linéaire).</summary>
public static class ArticleSearch
{
    public static IReadOnlyList<Article> Run(IEnumerable<Article> articles, ArticleQuery query)
    {
        ArgumentNullException.ThrowIfNull(articles);
        ArgumentNullException.ThrowIfNull(query);
        var text = CatalogText.Fold(query.Text);
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        string fam = CatalogText.Fold(query.Family), man = CatalogText.Fold(query.Manufacturer), sup = CatalogText.Fold(query.Supplier);
        var symbolKey = (query.SymbolKey ?? "").Trim();
        var hits = new List<(int Rank, Article A)>();
        // ponytail: balayage linéaire avec pliage à la volée ; index plein texte (FTS5 du .vlib) si le catalogue dépasse ~100 000 articles
        foreach (var a in articles)
        {
            if (!query.IncludeObsolete && a.Obsolete) continue;
            if (fam.Length > 0 && CatalogText.Fold(a.Family) != fam) continue;
            if (man.Length > 0 && CatalogText.Fold(a.Manufacturer) != man) continue;
            if (sup.Length > 0 && CatalogText.Fold(a.Supplier) != sup) continue;
            if (symbolKey.Length > 0 && !(a.SymbolKeys.Contains(symbolKey) || a.Channels.Any(c => c.SymbolKey == symbolKey))) continue;
            var key = a.Key;
            int rank = 2;
            if (text.Length > 0 && key == text) rank = 0;
            else if (text.Length > 0 && key.StartsWith(text, StringComparison.Ordinal)) rank = 1;
            else if (words.Length > 0)
            {
                var hay = CatalogText.Fold(string.Join(' ', new[] { a.Reference, a.Manufacturer, a.Family, a.Designation, a.Supplier, a.SupplierReference }
                    .Concat(a.Characteristics.SelectMany(kv => new[] { kv.Key, kv.Value }))));
                if (!words.All(w => hay.Contains(w, StringComparison.Ordinal))) continue;
            }
            hits.Add((rank, a));
        }
        return hits.OrderBy(h => h.Rank).ThenBy(h => h.A.Key, StringComparer.Ordinal)
            .Take(Math.Clamp(query.Limit, 1, 10_000)).Select(h => h.A).ToList().AsReadOnly();
    }
}

/// <summary>
/// Catalogue en mémoire. Clés uniques ; chaque article est validé (<see cref="ArticleValidator"/>).
/// Non thread-safe : <see cref="All"/> est une vue vivante ; un <see cref="Upsert"/> pendant un calcul en arrière-plan est interdit
/// (l'appelant passe un catalogue figé, p. ex. une copie construite à partir de <see cref="All"/>).
/// </summary>
public sealed class InMemoryArticleCatalog : IArticleCatalog
{
    private readonly SortedDictionary<string, Article> _d = new(StringComparer.Ordinal);
    private readonly TimeProvider _clock;

    /// <param name="articles">Articles initiaux, conservés tels quels (date comprise) ; clé en double ou article invalide → <see cref="ArgumentException"/>.</param>
    /// <param name="clock">Horloge des mises à jour (défaut : système).</param>
    /// <param name="currency">Devise des prix (« » : non précisée).</param>
    public InMemoryArticleCatalog(IEnumerable<Article>? articles = null, TimeProvider? clock = null, string currency = "")
    {
        ArgumentNullException.ThrowIfNull(currency);
        Currency = currency;
        _clock = clock ?? TimeProvider.System;
        foreach (var a in articles ?? Enumerable.Empty<Article>())
        {
            Check(a);
            if (!_d.TryAdd(a.Key, a)) throw new ArgumentException($"référence en double : {a.Reference}", nameof(articles));
        }
    }

    public Article? Find(string? reference) => reference == null ? null : _d.GetValueOrDefault(CatalogText.Key(reference));
    public IEnumerable<Article> All => _d.Values;
    public int Count => _d.Count;
    public string Currency { get; }
    public IReadOnlyList<Article> Search(ArticleQuery query) => ArticleSearch.Run(_d.Values, query);

    /// <summary>
    /// Ajoute ou remplace l'article de même clé. Contenu identique (date ignorée) : rien ne change, l'article stocké est rendu.
    /// Sinon <see cref="Article.Updated"/> = maintenant (UTC). Article invalide → <see cref="ArgumentException"/>.
    /// </summary>
    public Article Upsert(Article article)
    {
        Check(article);
        if (_d.TryGetValue(article.Key, out var ex) && ex with { Updated = null } == article with { Updated = null }) return ex;
        var stored = article with { Updated = _clock.GetUtcNow() };
        _d[article.Key] = stored;
        return stored;
    }

    public bool Remove(string reference) => _d.Remove(CatalogText.Key(reference));

    private static void Check(Article a)
    {
        ArgumentNullException.ThrowIfNull(a);
        if (ArticleValidator.Error(a) is { } e) throw new ArgumentException($"article invalide ({a.Reference}) : {e}");
    }
}

/// <summary>Règles de validité d'un article (catalogue, fichiers <c>lammecad-articles/1</c>).</summary>
public static class ArticleValidator
{
    public const int MaxReference = 128, MaxText = 200, MaxDesignation = 500, MaxUrl = 2000, MaxCharacteristics = 200,
        MaxCharacteristicKey = 64, MaxCharacteristicValue = 500, MaxSymbolKeys = 64, MaxChannels = 256, MaxChannelCount = 1024, MaxAccessories = 64, MaxChannelPins = 256;
    public const decimal MaxPrice = 1_000_000_000m;
    public const double MaxWeight = 1_000_000, MaxDimension = 100_000;

    /// <summary>Message d'erreur, ou nul si l'article est valide.</summary>
    public static string? Error(Article a)
    {
        if (a == null) return "article nul";
        if (Text(a.Reference, MaxReference, "référence") is { } r) return r;
        if (ArticleRefText.ReferenceError(a.Reference.Trim()) is { } re) return $"référence invalide : {re}";
        foreach (var (v, n) in new[] { (a.Manufacturer, "fabricant"), (a.Family, "famille"), (a.Supplier, "fournisseur"),
            (a.SupplierReference, "référence fournisseur"), (a.LayoutKey, "vue d'implantation"), (a.Replacement, "remplacement") })
            if (Text(v, MaxText, n) is { } e) return e;
        if (Text(a.Designation, MaxDesignation, "désignation") is { } d) return d;
        if (!Enum.IsDefined(a.Unit)) return $"unité inconnue : {a.Unit}";
        if (a.Price is { } p && (p < 0 || p > MaxPrice)) return $"prix hors [0, {MaxPrice}] : {p}";
        if (a.Weight is { } w && !(double.IsFinite(w) && w >= 0 && w <= MaxWeight)) return $"poids invalide : {w}";
        if (a.Size is { } s && !new[] { s.Width, s.Height, s.Depth }.All(x => double.IsFinite(x) && x >= 0 && x <= MaxDimension))
            return "dimensions invalides";
        if (Text(a.DatasheetUrl, MaxUrl, "URL") is { } u) return u;
        if (a.DatasheetUrl.Length > 0 && !(Uri.TryCreate(a.DatasheetUrl, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
                && uri.UserInfo.Length == 0 && !a.DatasheetUrl.Any(char.IsWhiteSpace)))
            return $"URL de fiche technique non http(s) : {a.DatasheetUrl}";
        if (a.Characteristics.Count > MaxCharacteristics) return $"plus de {MaxCharacteristics} caractéristiques";
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (k, v) in a.Characteristics)
        {
            if (Text(k, MaxCharacteristicKey, "clé de caractéristique") is { } e) return e;
            if (k.Trim().Length == 0) return "clé de caractéristique vide";
            if (!keys.Add(k)) return $"caractéristique en double (casse ignorée) : {k}";
            if (Text(v, MaxCharacteristicValue, $"caractéristique {k}") is { } e2) return e2;
        }
        if (a.SymbolKeys.Count > MaxSymbolKeys) return $"plus de {MaxSymbolKeys} symboles";
        foreach (var k in a.SymbolKeys)
            if (Text(k, MaxReference, "clé de symbole") is { } e) return e;
            else if (k.Trim().Length == 0) return "clé de symbole vide";
        if (a.Channels.Count > MaxChannels) return $"plus de {MaxChannels} canaux";
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var c in a.Channels)
        {
            if (c == null) return "canal nul";
            if (Text(c.Id, 64, "canal") is { } e) return e;
            if (c.Id.Trim().Length == 0) return "identifiant de canal vide";
            if (!ids.Add(c.Id)) return $"canal en double : {c.Id}";
            if (Text(c.SymbolKey, MaxReference, "symbole de canal") is { } e2) return e2;
            if (c.Role is { } role && !Enum.IsDefined(role)) return $"rôle de canal inconnu : {role}";
            if (c.SymbolKey.Trim().Length == 0 && c.Role == null) return $"canal {c.Id} sans symbole ni rôle";
            if (c.Count is < 1 or > MaxChannelCount) return $"canal {c.Id} : nombre hors [1, {MaxChannelCount}]";
            if (c.Pins.Count > MaxChannelPins) return $"canal {c.Id} : plus de {MaxChannelPins} repères de bornes";
            foreach (var pin in c.Pins)
                if (pin == null || pin.Trim().Length == 0 || pin.Length > Symbols.PinLabelOverrides.MaxLabel || pin.Any(char.IsControl))
                    return $"canal {c.Id} : repère de borne vide, trop long ({Symbols.PinLabelOverrides.MaxLabel} au plus) ou avec caractère de contrôle";
        }
        if (a.Channels.Count(c => c.Master) > 1) return "plus d'un canal maître";
        if (a.Accessories.Count > MaxAccessories) return $"plus de {MaxAccessories} accessoires";
        foreach (var x in a.Accessories)
        {
            if (x == null) return "accessoire nul";
            if (Text(x.Reference, MaxReference, "accessoire") is { } e) return e;
            if (ArticleRefText.ReferenceError(x.Reference.Trim()) is { } xe) return $"accessoire invalide : {xe}";
            if (CatalogText.Key(x.Reference) == a.Key) return "un article ne peut pas être son propre accessoire";
            if (x.Quantity <= 0 || x.Quantity > ArticleRefText.MaxQuantity) return $"quantité d'accessoire hors ]0, {ArticleRefText.MaxQuantity}] : {x.Quantity}";
        }
        if (a.Associated.Count > MaxAccessories) return $"plus de {MaxAccessories} articles associés";
        foreach (var x in a.Associated)
        {
            if (x == null) return "article associé nul";
            if (Text(x.Reference, MaxReference, "article associé") is { } e) return e;
            if (ArticleRefText.ReferenceError(x.Reference.Trim()) is { } xe) return $"article associé invalide : {xe}";
            if (CatalogText.Key(x.Reference) == a.Key) return "un article ne peut pas être son propre article associé";
            if (x.Quantity <= 0 || x.Quantity > ArticleRefText.MaxQuantity) return $"quantité d'article associé hors ]0, {ArticleRefText.MaxQuantity}] : {x.Quantity}";
        }
        if (a.Replacement.Trim().Length > 0 && ArticleRefText.ReferenceError(a.Replacement.Trim()) is { } rr) return $"remplacement invalide : {rr}";
        if (a.Replacement.Trim().Length > 0 && CatalogText.Key(a.Replacement) == a.Key) return "un article ne peut pas se remplacer lui-même";
        return null;
    }

    private static string? Text(string? v, int max, string name) =>
        v == null ? $"{name} nul" : v.Length > max ? $"{name} > {max} caractères" : CatalogText.HasControl(v) ? $"{name} : caractère de contrôle" : null;
}
