using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using LammeCAD.Application.Localization;
using LammeCAD.Application.Tagging;
using LammeCAD.Domain.Articles;

namespace LammeCAD.UI.ViewModels;

/// <summary>Une référence de l'appareil : quantité, référence, et ce que le catalogue en dit.</summary>
public sealed class ComponentReferenceRow(string reference, decimal quantity, Article? article) : ObservableObject
{
    private string _quantity = ArticleRefText.Quantity(quantity);

    public string Reference { get; } = reference;
    public Article? Article { get; } = article;
    public bool IsKnown => Article != null;
    public string Quantity { get => _quantity; set => SetProperty(ref _quantity, value ?? ""); }
    public string Detail => Article is { } a
        ? string.Join(" — ", new[] { a.Manufacturer.Trim(), a.Designation.Trim() }.Where(s => s.Length > 0))
        : Text.Get("equip.props.unknown");

    /// <summary>Caractéristiques principales de l'article (hors provenance) ; vide hors catalogue.</summary>
    public string Specs => Article is { } a
        ? string.Join("  ·  ", a.Characteristics.Where(c => c.Key is not (ArticleKeys.Source or ArticleKeys.Status or "EAN") && c.Value.Trim().Length is > 0 and < 60)
            .OrderBy(c => c.Key, StringComparer.CurrentCultureIgnoreCase).Take(8).Select(c => c.Key + " : " + c.Value.Trim()))
        : "";

    internal decimal? ParsedQuantity =>
        decimal.TryParse(_quantity.Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var q) && q > 0 && q <= ArticleRefText.MaxQuantity ? q : null;
}

/// <summary>
/// Formulaire de la fenêtre « Propriétés du composant » (double-clic sur un symbole) : nom, références de matériel, code fonction et aspects.
/// Seuls les champs modifiés sont écrits ; <see cref="Apply"/> rend une erreur (la fenêtre reste ouverte) ou nul.
/// </summary>
public sealed class ComponentPropertiesForm : ObservableObject
{
    private readonly ComponentProperties _before;
    private readonly Func<string?> _pick;
    private readonly Func<string, Article?> _find;
    private readonly Func<ComponentProperties, string?> _apply;
    private readonly string _articleBefore;

    public ComponentPropertiesForm(string title, ComponentProperties before, Func<string, Article?> find, Func<string?> pick, Func<ComponentProperties, string?> apply)
    {
        (Title, _before, _find, _pick, _apply) = (title, before, find, pick, apply);
        Tag = Shown(before.Tag); FunctionCode = Shown(before.FunctionCode); Function = Shown(before.Function); Location = Shown(before.Location);
        IsMixed = before.Article == null;
        var (entries, errors) = ArticleRefText.Parse(before.Article);
        InvalidReference = errors.Count > 0 ? before.Article!.Trim() : "";
        foreach (var e in entries) References.Add(new ComponentReferenceRow(e.Reference, e.Quantity, find(e.Reference)));
        _articleBefore = Format() ?? "";
    }

    private static string Shown(string? v) => v ?? Text.Get("p12.l2.mixed");

    public string Title { get; }
    public string Tag { get; set; }
    public string FunctionCode { get; set; }
    public string Function { get; set; }
    public string Location { get; set; }
    public ObservableCollection<ComponentReferenceRow> References { get; } = new();

    /// <summary>Vrai : plusieurs appareils sélectionnés portent des références différentes (une nouvelle référence les remplace toutes).</summary>
    public bool IsMixed { get; private set; }
    /// <summary>Texte de référence existant illisible (gardé tel quel tant que la liste n'est pas modifiée) ; vide sinon.</summary>
    public string InvalidReference { get; private set; }

    /// <summary>« Ajouter… » : ouvre le choix du matériel ; vrai si une référence a été ajoutée.</summary>
    public bool AddReference()
    {
        if (_pick() is not { } picked) return false;
        foreach (var e in ArticleRefText.Parse(picked).Entries)
        {
            // même référence déjà présente : les quantités s'additionnent au lieu de créer un doublon
            if (References.FirstOrDefault(r => CatalogText.Key(r.Reference) == e.Key) is { ParsedQuantity: { } q } same) same.Quantity = ArticleRefText.Quantity(q + e.Quantity);
            else References.Add(new ComponentReferenceRow(e.Reference, e.Quantity, _find(e.Reference)));
        }
        IsMixed = false; InvalidReference = "";
        OnPropertyChanged(string.Empty);
        return true;
    }

    public void RemoveReference(ComponentReferenceRow row) { References.Remove(row); OnPropertyChanged(string.Empty); }

    /// <summary>Texte de référence de la liste ; nul si une quantité est invalide.</summary>
    private string? Format() => References.Any(r => r.ParsedQuantity == null) ? null
        : string.Join("; ", References.Select(r => r.ParsedQuantity == 1 ? r.Reference : ArticleRefText.Quantity(r.ParsedQuantity!.Value) + "*" + r.Reference));

    /// <summary>Champs réellement modifiés.</summary>
    public ComponentProperties Changes()
    {
        static string? Changed(string now, string? before) => now == Shown(before) ? null : now;
        var article = Format();
        return new ComponentProperties(Changed(Tag, _before.Tag), Changed(FunctionCode, _before.FunctionCode),
            article == null || article == _articleBefore ? null : article, Changed(Function, _before.Function), Changed(Location, _before.Location));
    }

    /// <summary>Écrit les changements (une seule transaction) ; message d'erreur ou nul.</summary>
    public string? Apply()
    {
        if (Format() == null) return Text.Get("equip.props.quantity.invalid");
        var changes = Changes();
        return changes.IsEmpty ? null : _apply(changes);
    }
}
