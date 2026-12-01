using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using LammeCAD.Application.Tagging;
using LammeCAD.Domain.Tagging;

namespace LammeCAD.UI.ViewModels;

/// <summary>Ligne éditable de la grille d'attributs (constructeur sans paramètre : ajout de ligne par la grille).</summary>
public sealed class AttributeRow : ObservableObject
{
    private string _key = "", _value = "";
    public string Key { get => _key; set => SetProperty(ref _key, value ?? ""); }
    public string Value { get => _value; set => SetProperty(ref _value, value ?? ""); }
}

/// <summary>
/// Grille « Modifier les attributs » (<c>component.attribute.edit</c>) : attributs éditables du composant (s'il existe) et du symbole ;
/// les clés réservées n'y figurent pas (<see cref="AttributeRules.Reserved"/>). Aucune écriture : la commande applique le résultat.
/// </summary>
public sealed class AttributeGridViewModel
{
    public AttributeGridViewModel(AttributeSheet sheet)
    {
        HasComponent = sheet.Component != null;
        foreach (var kv in sheet.ComponentRows) ComponentRows.Add(new AttributeRow { Key = kv.Key, Value = kv.Value });
        foreach (var kv in sheet.SymbolRows) SymbolRows.Add(new AttributeRow { Key = kv.Key, Value = kv.Value });
    }

    public bool HasComponent { get; }
    public ObservableCollection<AttributeRow> ComponentRows { get; } = new();
    public ObservableCollection<AttributeRow> SymbolRows { get; } = new();

    /// <summary>Lignes saisies (lignes entièrement vides ignorées).</summary>
    public IReadOnlyList<KeyValuePair<string, string>> Pairs(IEnumerable<AttributeRow> rows) =>
        rows.Where(r => !(string.IsNullOrWhiteSpace(r.Key) && string.IsNullOrEmpty(r.Value)))
            .Select(r => new KeyValuePair<string, string>(r.Key ?? "", r.Value ?? "")).ToList().AsReadOnly();

    /// <summary>Message d'erreur localisé de la première ligne invalide, nul si la grille est valide.</summary>
    public string? Validate()
    {
        if (HasComponent && AttributeRules.Validate(Pairs(ComponentRows)) is { } c) return ComponentPropertiesService.Describe(c);
        return AttributeRules.Validate(Pairs(SymbolRows)) is { } s ? ComponentPropertiesService.Describe(s) : null;
    }
}
