using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using LammeCAD.Application.Localization;
using LammeCAD.Application.Navigation;

namespace LammeCAD.UI.ViewModels;

/// <summary>Identifiants des sections de l'inspecteur, dans l'ordre d'affichage (spec 18 § 6).</summary>
public static class InspectorSectionIds
{
    public const string General = "general", Tagging = "tagging", Electrical = "electrical", Material = "material",
        Connections = "connections", Attributes = "attributes", Position = "position";

    public static readonly IReadOnlyList<string> Order = new[] { General, Tagging, Electrical, Material, Connections, Attributes, Position };

    /// <summary>Sections ouvertes tant que l'utilisateur n'a rien choisi.</summary>
    public static bool OpenByDefault(string id) => id is General or Tagging;
}

/// <summary>Section repliable. <see cref="VisibleRows"/> = lignes retenues par la recherche.</summary>
public sealed class InspectorSection : ObservableObject
{
    private readonly Action<string, bool> _remember;
    private bool _expanded;
    private bool _searching;

    internal InspectorSection(string id, bool expanded, Action<string, bool> remember)
    {
        Id = id;
        _expanded = expanded;
        _remember = remember;
    }

    public string Id { get; }
    public string Title => Text.Get("inspector.section." + Id);
    public List<PropertyRow> Rows { get; } = new();
    public ObservableCollection<PropertyRow> VisibleRows { get; } = new();

    /// <summary>État mémorisé d'une sélection à l'autre ; pendant une recherche la section est ouverte sans toucher à la mémoire.</summary>
    public bool IsExpanded
    {
        get => _searching || _expanded;
        set
        {
            if (_searching || _expanded == value) return;
            _expanded = value;
            _remember(Id, value);
            OnPropertyChanged();
        }
    }

    internal void Show(IReadOnlyList<PropertyRow> rows, string search)
    {
        var words = GlobalSearchService.Fold(search).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (_searching != words.Length > 0)
        {
            _searching = words.Length > 0;
            OnPropertyChanged(nameof(IsExpanded));
        }
        Rows.Clear();
        Rows.AddRange(rows);
        var visible = words.Length == 0 ? rows : rows.Where(r =>
        {
            var hay = GlobalSearchService.Fold(r.Name + "\n" + r.Text);
            return words.All(w => hay.Contains(w, StringComparison.Ordinal));
        }).ToList();
        if (VisibleRows.SequenceEqual(visible)) return;
        VisibleRows.Clear();
        foreach (var r in visible) VisibleRows.Add(r);
    }
}

/// <summary>Rassemble les lignes d'une cible par section, dans l'ordre d'ajout au sein de chaque section.</summary>
public sealed class InspectorBuilder
{
    private readonly Dictionary<string, List<PropertyRow>> _rows = new(StringComparer.Ordinal);

    public void Add(string section, PropertyRow row)
    {
        if (!_rows.TryGetValue(section, out var list)) _rows[section] = list = new List<PropertyRow>();
        row.SectionId = section;
        list.Add(row);
    }

    /// <summary>Lignes dans l'ordre des sections.</summary>
    public IReadOnlyList<PropertyRow> Build() => InspectorSectionIds.Order.Where(_rows.ContainsKey).SelectMany(id => _rows[id]).ToList();
}
