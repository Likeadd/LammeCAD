using VoltCAD.Application.Localization;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Reflection;
using CommunityToolkit.Mvvm.ComponentModel;
using VoltCAD.Domain;
using VoltCAD.Domain.Entities;
using VoltCAD.Domain.Geometry;
using VoltCAD.Domain.Tagging;
using VoltCAD.Infrastructure.Libraries;

namespace VoltCAD.UI.ViewModels;

public abstract class LibNode : ObservableObject
{
    private bool _expanded;
    public bool IsExpanded { get => _expanded; set => SetProperty(ref _expanded, value); }
}

public sealed class CategoryNode : LibNode
{
    public required string Name { get; init; }
    public required ObservableCollection<SymbolNode> Items { get; init; }
}

public sealed class SymbolNode : LibNode
{
    public required string Key { get; init; }
    public required string Display { get; init; }
}

/// <summary>Arbre catégories → symboles de la bibliothèque, filtré par la zone de recherche.</summary>
public sealed class LibraryViewModel : ObservableObject
{
    private SqliteSymbolCatalog? _catalog;
    private string _search = "";
    private string _status = Text.Get("panelvms.024");

    public ObservableCollection<CategoryNode> Categories { get; } = new();

    public string SearchText { get => _search; set { if (SetProperty(ref _search, value)) Rebuild(); } }
    public string StatusText { get => _status; private set => SetProperty(ref _status, value); }

    /// <summary>Clé du symbole sélectionné dans l'arbre (aperçu) ; nulle si une catégorie ou rien n'est sélectionné.</summary>
    public string? SelectedKey { get => _selected; set => SetProperty(ref _selected, value); }
    private string? _selected;

    public void SetCatalog(SqliteSymbolCatalog catalog) { _catalog = catalog; Rebuild(); }
    public void SetError(string message) => StatusText = message;

    private void Rebuild()
    {
        Categories.Clear();
        if (_catalog == null) return;
        bool searching = !string.IsNullOrWhiteSpace(_search);
        var found = _catalog.Search(_search);
        foreach (var g in found.GroupBy(s => s.Category).OrderBy(g => g.Key, StringComparer.CurrentCulture))
            Categories.Add(new CategoryNode
            {
                Name = $"{g.Key} ({g.Count()})", IsExpanded = searching,
                Items = new ObservableCollection<SymbolNode>(g.Select(s => new SymbolNode { Key = s.Key, Display = $"{s.Name}  [{s.Key}]" })),
            });
        StatusText = Text.Format("panelvms.023", found.Count, _catalog.Count);
    }
}
