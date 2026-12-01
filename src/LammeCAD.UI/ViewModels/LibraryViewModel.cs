using LammeCAD.Application.Localization;
using LammeCAD.Application.Navigation;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using LammeCAD.Domain.Symbols;
using LammeCAD.Infrastructure.Settings;

namespace LammeCAD.UI.ViewModels;

public abstract class LibNode : ObservableObject
{
    private bool _expanded;
    public bool IsExpanded { get => _expanded; set => SetProperty(ref _expanded, value); }
}

public enum LibraryGroupKind { Standard, Favorites, Recent }

/// <summary>Norme, catégorie, sous-catégorie ou liste personnelle (favoris, récents).</summary>
public sealed class CategoryNode : LibNode
{
    private IEnumerable<LibNode>? _children;

    public required string Name { get; init; }
    public required ObservableCollection<SymbolNode> Items { get; init; }
    public ObservableCollection<CategoryNode> Groups { get; init; } = new();
    public LibraryGroupKind Kind { get; init; }

    /// <summary>Chemin stable (sans compteurs) : mémorise l'expansion d'une reconstruction à l'autre.</summary>
    public string Path { get; init; } = "";

    public IEnumerable<LibNode> Children => _children ??= Groups.Count == 0 ? Items : Groups.Cast<LibNode>().Concat(Items).ToList();
}

public sealed class SymbolNode : LibNode
{
    private bool _favorite;

    public required string Key { get; init; }
    public required string Display { get; init; }
    public string Name { get; init; } = "";

    /// <summary>Fournisseur de vignette ; évalué à la demande, donc seulement pour les éléments réalisés.</summary>
    internal Func<string, ImageSource?>? ThumbnailSource { get; init; }

    public ImageSource? Thumbnail => ThumbnailSource?.Invoke(Key);

    public bool IsFavorite { get => _favorite; set => SetProperty(ref _favorite, value); }

    internal void InvalidateThumbnail() => OnPropertyChanged(nameof(Thumbnail));
}

/// <summary>Fiche du symbole sélectionné.</summary>
public sealed record SymbolDetails(string Name, string Key, string Standard, string Category, string Pins, string Dimensions);

/// <summary>Arbre norme → catégories → symboles de la bibliothèque, favoris, derniers insérés et recherche annulable.</summary>
public sealed class LibraryViewModel : ObservableObject
{
    private ISymbolCatalog? _catalog;
    private LibraryIndex? _index;
    private int _total;
    private string _search = "";
    private string _status = Text.Get("panelvms.024");
    private string? _selected;
    private SymbolDetails? _details;
    private CancellationTokenSource? _searchCancel;
    private IReadOnlyList<LibraryGroup> _tree = Array.Empty<LibraryGroup>();
    private LibraryPrefsStore? _store;
    private LibraryPrefs _prefs = LibraryPrefs.Empty;
    private Func<SymbolDefinition, ImageSource?>? _thumbnail;
    private Action<string>? _log;
    private readonly Dictionary<string, bool> _expansion = new(StringComparer.Ordinal);

    public ObservableCollection<CategoryNode> Categories { get; } = new();

    public string SearchText
    {
        get => _search;
        set { if (SetProperty(ref _search, value ?? "")) SearchTask = RunSearchAsync(); }
    }

    /// <summary>Recherche en cours (terminée si aucune) ; une saisie plus récente annule la précédente.</summary>
    public Task SearchTask { get; private set; } = Task.CompletedTask;

    public string StatusText { get => _status; private set => SetProperty(ref _status, value); }

    /// <summary>Clé du symbole sélectionné dans l'arbre (aperçu) ; nulle si une catégorie ou rien n'est sélectionné.</summary>
    public string? SelectedKey
    {
        get => _selected;
        set
        {
            if (_selected == value) return;
            _selected = value;
            // la fiche est à jour avant les abonnés de SelectedKey (aperçu)
            UpdateDetails();
            OnPropertyChanged();
            OnPropertyChanged(nameof(SelectedIsFavorite));
        }
    }

    public SymbolDetails? Details { get => _details; private set => SetProperty(ref _details, value); }

    public bool SelectedIsFavorite => _selected != null && IsFavorite(_selected);

    public IReadOnlyList<string> Favorites => _prefs.Favorites;
    public IReadOnlyList<string> Recent => _prefs.Recent;

    /// <summary>Cache des vignettes, posé par la fenêtre principale.</summary>
    public SymbolThumbnailCache? Thumbnails { get; private set; }

    internal void Attach(LibraryPrefsStore store, SymbolThumbnailCache cache, Func<SymbolDefinition, ImageSource?> thumbnail, Action<string> log)
    {
        _store = store;
        _prefs = store.Load();
        Thumbnails = cache;
        _thumbnail = thumbnail;
        _log = log;
    }

    public void SetCatalog(ISymbolCatalog catalog)
    {
        _catalog = catalog;
        _searchCancel?.Cancel();
        _index = new LibraryIndex(catalog.All);
        _total = _index.Count;
        Thumbnails?.Clear();
        _tree = _index.Tree(_search);
        Rebuild();
        UpdateDetails();
    }

    public void SetError(string message) => StatusText = message;

    private async Task RunSearchAsync()
    {
        _searchCancel?.Cancel();
        if (_index == null) return;
        var cancel = (_searchCancel = new CancellationTokenSource()).Token;
        try
        {
            var tree = await _index.TreeAsync(_search, cancel);
            if (cancel.IsCancellationRequested) return;
            _tree = tree;
            Rebuild();
        }
        catch (OperationCanceledException) { /* remplacée par une saisie plus récente */ }
    }

    // ---------- arbre ----------

    private void Rebuild()
    {
        bool searching = !string.IsNullOrWhiteSpace(_search);
        if (!searching) RememberExpansion(Categories);
        Categories.Clear();
        if (_catalog == null) return;
        var favorites = _prefs.Favorites.ToHashSet(StringComparer.Ordinal);
        if (!searching)
        {
            AddPersonal(LibraryGroupKind.Favorites, "library.favorites", _prefs.Favorites, favorites);
            AddPersonal(LibraryGroupKind.Recent, "library.recent", _prefs.Recent, favorites);
        }
        foreach (var g in _tree) Categories.Add(Node(g, g.Name, searching, favorites));
        StatusText = Text.Format("panelvms.023", _tree.Sum(g => g.Count), _total);
    }

    private void AddPersonal(LibraryGroupKind kind, string titleKey, IReadOnlyList<string> keys, HashSet<string> favorites)
    {
        // les clés absentes du catalogue sont conservées dans les préférences, mais masquées
        var found = keys.Select(k => _catalog!.Find(k)).Where(d => d != null).Select(d => d!).ToList();
        if (found.Count == 0) return;
        var path = "@" + kind;
        Categories.Add(new CategoryNode
        {
            Name = $"{Text.Get(titleKey)} ({found.Count})", Kind = kind, Path = path,
            IsExpanded = _expansion.GetValueOrDefault(path, kind == LibraryGroupKind.Favorites),
            Items = new ObservableCollection<SymbolNode>(found.Select(d => Leaf(d, favorites))),
        });
    }

    private CategoryNode Node(LibraryGroup g, string path, bool searching, HashSet<string> favorites) => new()
    {
        Name = $"{g.Name} ({g.Count})", Path = path,
        IsExpanded = searching || _expansion.GetValueOrDefault(path),
        Groups = new ObservableCollection<CategoryNode>(g.Groups.Select(s => Node(s, path + "/" + s.Name, searching, favorites))),
        Items = new ObservableCollection<SymbolNode>(g.Symbols.Select(s => Leaf(s, favorites))),
    };

    private SymbolNode Leaf(SymbolDefinition s, HashSet<string> favorites) => new()
    {
        Key = s.Key, Name = s.Name, Display = $"{s.Name}  [{s.Key}]", IsFavorite = favorites.Contains(s.Key),
        ThumbnailSource = key => _catalog?.Find(key) is { } d ? _thumbnail?.Invoke(d) : null,
    };

    private void RememberExpansion(IEnumerable<CategoryNode> nodes)
    {
        foreach (var n in nodes.Where(n => n.Path.Length > 0))
        {
            _expansion[n.Path] = n.IsExpanded;
            RememberExpansion(n.Groups);
        }
    }

    /// <summary>Redessine les vignettes affichées (bascule de thème, changement de DPI).</summary>
    internal void InvalidateThumbnails() => Invalidate(Categories);

    private static void Invalidate(IEnumerable<CategoryNode> nodes)
    {
        foreach (var n in nodes)
        {
            foreach (var s in n.Items) s.InvalidateThumbnail();
            Invalidate(n.Groups);
        }
    }

    // ---------- favoris, historique ----------

    public bool IsFavorite(string key) => _prefs.Favorites.Contains(key, StringComparer.Ordinal);

    public void ToggleFavorite(string key)
    {
        var list = IsFavorite(key)
            ? _prefs.Favorites.Where(k => k != key).ToList()
            : _prefs.Favorites.Prepend(key).ToList();
        _prefs = _prefs with { Favorites = list };
        Persist();
        Rebuild();
        OnPropertyChanged(nameof(SelectedIsFavorite));
    }

    public void RecordInsert(string key)
    {
        if (_prefs.Recent.Count > 0 && _prefs.Recent[0] == key) return;
        _prefs = _prefs with { Recent = _prefs.Recent.Where(k => k != key).Prepend(key).Take(LibraryPrefsStore.MaxRecent).ToList() };
        Persist();
        // la liste « Récents » est mise à jour sur place : reconstruire tout l'arbre ferait perdre le défilement pendant l'insertion
        var favorites = _prefs.Favorites.ToHashSet(StringComparer.Ordinal);
        var found = _prefs.Recent.Select(k => _catalog?.Find(k)).Where(d => d != null).Select(d => d!).ToList();
        if (found.Count == 0 || !string.IsNullOrWhiteSpace(_search)) return;
        var old = Categories.FirstOrDefault(c => c.Kind == LibraryGroupKind.Recent);
        var node = new CategoryNode
        {
            Name = $"{Text.Get("library.recent")} ({found.Count})", Kind = LibraryGroupKind.Recent, Path = "@" + LibraryGroupKind.Recent,
            IsExpanded = old?.IsExpanded ?? false,
            Items = new ObservableCollection<SymbolNode>(found.Select(d => Leaf(d, favorites))),
        };
        if (old != null) Categories[Categories.IndexOf(old)] = node;
        else Categories.Insert(Categories.Count(c => c.Kind == LibraryGroupKind.Favorites), node);
    }

    private void Persist()
    {
        try { _store?.Save(_prefs); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _log?.Invoke(Text.Get("library.err.save") + ex.Message); }
    }

    // ---------- fiche ----------

    private void UpdateDetails()
    {
        if (_selected == null || _catalog?.Find(_selected) is not { } d) { Details = null; return; }
        var labels = d.ConnectionPoints.Select(p => p.Label.Length > 0 ? p.Label : p.Id).ToList();
        var b = d.Bounds();
        Details = new SymbolDetails(d.Name, d.Key, LibraryIndex.StandardName(d.Standard), d.Category,
            labels.Count == 0 ? Text.Get("library.pins.none") : Text.Format("library.pins.list", labels.Count, string.Join(", ", labels)),
            string.Format(Text.Current, "{0:0.#} × {1:0.#} mm", b.Width, b.Height));
    }
}
