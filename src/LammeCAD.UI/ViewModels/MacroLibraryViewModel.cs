using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using LammeCAD.Application.Localization;
using LammeCAD.Application.Macros;
using LammeCAD.Domain.Macros;
using LammeCAD.Rendering;

namespace LammeCAD.UI.ViewModels;

/// <summary>Macro affichée dans le panneau : en-tête, origine (départ ou bibliothèque), favori, vignette générée à la demande.</summary>
public sealed class MacroItem : ObservableObject
{
    private bool _favorite;
    private readonly Func<MacroItem, ImageSource?> _thumbnail;

    internal MacroItem(MacroHeader header, bool isStarter, bool favorite, Func<MacroItem, ImageSource?> thumbnail, bool isProject = false, string baseName = "")
    {
        Header = header; IsStarter = isStarter; IsProject = isProject; BaseName = baseName; _favorite = favorite; _thumbnail = thumbnail;
    }

    public MacroHeader Header { get; }
    public string Name => Header.Name;
    public string Category => Header.Category;
    public string Description => Header.Description;
    public bool IsStarter { get; }

    /// <summary>Source « Projet » : macro embarquée dans le fichier du projet (P23).</summary>
    public bool IsProject { get; }

    /// <summary>Base d'où vient la macro, quand plusieurs bases de l'utilisateur sont actives.</summary>
    public string BaseName { get; }

    /// <summary>Ligne secondaire : catégorie, puis « Macro de départ » pour les macros livrées.</summary>
    public string Subtitle => IsStarter ? $"{Category} · {Text.Get("p20.panel.starter")}" : IsProject ? $"{Category} · {Text.Get("p23.panel.project")}"
        : string.Join(" · ", new[] { Category, BaseName }.Where(t => t.Length > 0));

    /// <summary>Infobulle : description et variables.</summary>
    public string ToolTip => Header.Variables.Count == 0 ? Description
        : Description + Environment.NewLine + Text.Format("p20.panel.variables", string.Join(", ", Header.Variables.Select(v => v.Label.Length > 0 ? v.Label : v.Name)));

    public bool IsFavorite { get => _favorite; internal set => SetProperty(ref _favorite, value); }

    /// <summary>Vignette Skia (évaluée seulement pour les éléments affichés).</summary>
    public ImageSource? Thumbnail => _thumbnail(this);
}

/// <summary>
/// Panneau Macros (spec 20 § 6) : macros de la bibliothèque utilisateur puis macros de départ non masquées, recherche (nom, catégorie,
/// description ; casse et accents ignorés), filtre des favoris, favoris en tête. Les vignettes sont générées par <see cref="FragmentPreview"/>.
/// </summary>
public sealed class MacroLibraryViewModel : ObservableObject
{
    public const int ThumbWidth = 96, ThumbHeight = 72;

    private readonly MainViewModel _owner;
    private readonly Dictionary<string, ImageSource?> _thumbs = new(StringComparer.Ordinal);
    private string _search = "";
    private bool _favoritesOnly;
    private MacroItem? _selected;
    private string _status = "";

    internal MacroLibraryViewModel(MainViewModel owner)
    {
        _owner = owner;
        Refresh();
    }

    public ObservableCollection<MacroItem> Items { get; } = new();

    public string SearchText { get => _search; set { if (SetProperty(ref _search, value ?? "")) Refresh(); } }

    public bool FavoritesOnly { get => _favoritesOnly; set { if (SetProperty(ref _favoritesOnly, value)) Refresh(); } }

    private string _filter = "";
    /// <summary>Filtre de macros (V6) : vide = toutes, sinon seules les macros qui portent ce filtre.</summary>
    public string Filter { get => _filter; set { if (SetProperty(ref _filter, (value ?? "").Trim())) Refresh(); } }

    public MacroItem? Selected { get => _selected; set => SetProperty(ref _selected, value); }

    public string StatusText { get => _status; private set => SetProperty(ref _status, value); }

    private List<string> Favorites => _owner.UiPrefs.MacroFavorites ?? new List<string>();

    public bool IsFavorite(string name) => Favorites.Contains(name, StringComparer.OrdinalIgnoreCase);

    /// <summary>Ajoute ou retire des favoris (préférence d'interface, enregistrée aussitôt).</summary>
    public void ToggleFavorite(string name)
    {
        var list = Favorites;
        if (list.RemoveAll(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase)) == 0) list.Add(name);
        _owner.UiPrefs.MacroFavorites = list.Count == 0 ? null : list;
        _owner.SaveUiPrefs();
        Refresh();
    }

    private static bool Matches(MacroHeader h, string query)
    {
        if (query.Length == 0) return true;
        var cmp = CultureInfo.InvariantCulture.CompareInfo;
        const CompareOptions o = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;
        return cmp.IndexOf(h.Name, query, o) >= 0 || cmp.IndexOf(h.Category, query, o) >= 0 || cmp.IndexOf(h.Description, query, o) >= 0;
    }

    /// <summary>Relit la bibliothèque (fichiers modifiés seulement) et refiltre ; la sélection est conservée par nom.</summary>
    public void Refresh()
    {
        bool baseNames = _owner.ShowBaseNames;
        var project = _owner.ProjectMacros.List();
        var projectNames = project.Select(h => h.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var user = _owner.MacroEntries().Where(e => !projectNames.Contains(e.Entry.Header.Name)).ToList();
        var names = user.Select(e => e.Entry.Header.Name).Concat(projectNames).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var all = project.Select(h => (Header: h, Starter: false, Project: true, Base: ""))
            .Concat(user.Select(e => (Header: e.Entry.Header, Starter: false, Project: false, Base: baseNames ? e.Base.Name : "")))
            .Concat(StarterMacros.All.Where(m => _owner.OffersStarterMacros && !names.Contains(m.Header.Name)).Select(m => (Header: m.Header, Starter: true, Project: false, Base: ""))).ToList();
        var query = SearchText.Trim();
        var keep = _selected?.Name;
        var shown = all.Where(x => Matches(x.Header, query) && (!FavoritesOnly || IsFavorite(x.Header.Name)) && MacroRules.HasFilter(x.Header, Filter))
            .OrderByDescending(x => IsFavorite(x.Header.Name)).ThenBy(x => x.Starter).ThenBy(x => !x.Project).ThenBy(x => x.Header.Category, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(x => x.Header.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        Items.Clear();
        foreach (var x in shown) Items.Add(new MacroItem(x.Header, x.Starter, IsFavorite(x.Header.Name), Thumb, x.Project, x.Base));
        Selected = Items.FirstOrDefault(i => string.Equals(i.Name, keep, StringComparison.OrdinalIgnoreCase));
        StatusText = Items.Count == 0 ? Text.Get("p20.panel.empty") : Text.Format("p20.panel.status", Items.Count);
    }

    private ImageSource? Thumb(MacroItem item)
    {
        // clé = nom + version du fichier (taille, date d'écriture) + thème : un fichier remplacé hors de l'application est redessiné (M5)
        var key = string.Join("|", item.Name, item.IsStarter ? "starter" : _owner.MacroStamp(item.Name), _owner.Options.Theme.GetHashCode());
        if (_thumbs.TryGetValue(key, out var cached)) return cached;
        ImageSource? image = null;
        Macro? macro = item.IsStarter ? StarterMacros.Find(item.Name) : _owner.FindMacro(item.Name) is { IsOk: true } r ? r.Value : null;
        if (macro != null)
        {
            try
            {
                var png = FragmentPreview.RenderMacroPng(macro, _owner.Catalog, ThumbWidth * 2, ThumbHeight * 2, _owner.Options.Theme);
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.StreamSource = new MemoryStream(png);
                bmp.EndInit();
                bmp.Freeze();
                image = bmp;
            }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or IOException or NotSupportedException)
            {
                image = null;
            }
        }
        _thumbs[key] = image;
        return image;
    }
}
