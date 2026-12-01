using LammeCAD.Application.Documents;
using LammeCAD.Application.Localization;
using LammeCAD.Domain;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Navigation;
using LammeCAD.Domain.Reports;
using LammeCAD.Domain.Symbols;
using LammeCAD.Domain.Tagging;

namespace LammeCAD.Application.Tagging;

/// <summary>
/// Propriétés d'un ou plusieurs équipements. Lecture : champ nul = valeurs divergentes « (divers) ». Écriture : champ nul = inchangé
/// (seuls les champs modifiés sont écrits). Aspects IEC 81346 : fonction « = » (<see cref="Function"/>), emplacement « + »
/// (<see cref="Location"/>), produit « − » = le repère (<see cref="Tag"/>).
/// </summary>
public sealed record ComponentProperties(string? Tag, string? FunctionCode, string? Article, string? Function, string? Location)
{
    public static ComponentProperties Unchanged { get; } = new(null, null, null, null, null);
    public bool IsEmpty => Tag == null && FunctionCode == null && Article == null && Function == null && Location == null;
}

/// <summary>Attributs éditables d'un symbole et de son composant (clés réservées exclues, <see cref="AttributeRules"/>).</summary>
public sealed record AttributeSheet(EntityId Symbol, EntityId? Component, IReadOnlyList<KeyValuePair<string, string>> ComponentRows, IReadOnlyList<KeyValuePair<string, string>> SymbolRows);

/// <summary>
/// Propriétés et attributs du composant (spec P12 § 6 : <c>component.edit.properties</c>, <c>component.attribute.edit</c>). Chaque
/// validation = UNE transaction ; un refus (repère pris, valeur invalide, contenu généré…) lève <see cref="InvalidOperationException"/> ou
/// <see cref="ArgumentException"/> et ne laisse aucun <c>ChangeSet</c> (I1, I5). Aucun nouveau champ Domain : repère par
/// <see cref="TaggingService.RenameComponent"/>, aspects par <see cref="TaggingService.SetAspect"/>, article par le plan d'édition en masse.
/// </summary>
public sealed class ComponentPropertiesService
{
    public const int MaxText = BulkEdit.MaxValue;

    private readonly ProjectDocument _doc;
    private readonly ISymbolCatalog _catalog;
    private readonly TaggingService _tagging;
    private readonly Func<IArticleCatalog?> _articles;

    public ComponentPropertiesService(ProjectDocument doc, ISymbolCatalog catalog, TaggingService tagging, Func<IArticleCatalog?>? articles = null)
    {
        _doc = doc; _catalog = catalog; _tagging = tagging; _articles = articles ?? (() => null);
    }

    /// <summary>Symboles valides (existants, non générés) ; contenu généré → refus (I5) ; aucun → refus.</summary>
    private List<SymbolInstance> Symbols(IEnumerable<EntityId> ids)
    {
        var list = ids.Distinct().Select(_doc.Get<SymbolInstance>).OfType<SymbolInstance>().ToList();
        if (list.Count == 0) throw new InvalidOperationException(Text.Get("p12.l2.props.nosymbol"));
        if (list.Any(GeneratedContent.IsGenerated)) throw new InvalidOperationException(Text.Get("p12.edit.generated"));
        return list;
    }

    private List<Device> Devices(DeviceModel model, IEnumerable<SymbolInstance> symbols) =>
        symbols.Select(s => model.DeviceOf(s.Id)).OfType<Device>().Distinct().ToList();

    private static string Attr(ValueMap a, string key) => a.TryGetValue(key, out var v) ? v : "";

    private static string? Same(IEnumerable<string> values)
    {
        var d = values.Distinct(StringComparer.Ordinal).Take(2).ToList();
        return d.Count == 1 ? d[0] : d.Count == 0 ? "" : null;
    }

    /// <summary>Valeurs courantes (nul = divergentes entre les équipements sélectionnés).</summary>
    public ComponentProperties Read(IEnumerable<EntityId> symbols)
    {
        var syms = Symbols(symbols);
        var model = DeviceModel.Build(_doc.Entities.ToList(), _catalog);
        var devices = Devices(model, syms);
        ValueMap AspectsOf(Device d) => d.Component?.Attributes ?? d.Anchor.Symbol.Attributes;
        return new ComponentProperties(
            Same(devices.Select(d => d.Tag)),
            Same(devices.Select(d => d.Component?.FunctionCode ?? "")),
            Same(syms.Select(s => BulkEdit.Read(ArticleHolder(s), BulkEdit.Article) ?? "")),
            Same(devices.Select(d => Attr(AspectsOf(d), TagEngine.FunctionAttribute))),
            Same(devices.Select(d => Attr(AspectsOf(d), TagEngine.LocationAttribute))));
    }

    /// <summary>Porteur de l'article d'une ligne : le composant du symbole s'il existe, sinon le symbole (règle de <see cref="BulkEdit"/>).</summary>
    private Entity ArticleHolder(SymbolInstance s) => s.ComponentId is { } c && _doc.Get<Component>(c) is { } comp ? comp : s;

    private static string Checked(string value, string field)
    {
        var v = value.Trim();
        if (v.Length > MaxText || v.Any(char.IsControl)) throw new ArgumentException(Text.Format("p12.l2.props.invalid", field, MaxText));
        return v;
    }

    /// <summary>
    /// Écrit les champs non nuls en UNE transaction « Propriétés du composant ». Repère : un seul équipement (règles de
    /// <see cref="TaggingService.RenameComponent"/>). Code fonction : porté par le composant (équipement sans composant → refus).
    /// Retourne les avertissements (article inconnu ou obsolète…).
    /// </summary>
    public IReadOnlyList<string> Apply(IEnumerable<EntityId> symbols, ComponentProperties changes)
    {
        ArgumentNullException.ThrowIfNull(changes);
        var syms = Symbols(symbols);
        if (changes.IsEmpty) return Array.Empty<string>();
        var devices = Devices(DeviceModel.Build(_doc.Entities.ToList(), _catalog), syms);
        if (devices.Count == 0) throw new InvalidOperationException(Text.Get("p12.l2.props.nosymbol"));
        var warnings = new List<string>();
        string? function = changes.Function is { } f ? Checked(f, "=") : null;
        string? location = changes.Location is { } l ? Checked(l, "+") : null;
        string? code = changes.FunctionCode is { } fc ? Checked(fc, Text.Get("p12.l2.props.functioncode")) : null;
        if (changes.Tag != null && devices.Count != 1) throw new InvalidOperationException(Text.Get("p12.l2.props.tag.multi"));
        if (code != null && devices.Any(d => d.Component == null)) throw new InvalidOperationException(Text.Get("p12.l2.props.nocomponent"));

        using var tx = _doc.Begin(Text.Get("p12.tx.component.properties"));
        if (changes.Tag != null) _tagging.RenameComponent(devices[0].Anchor.Symbol.Id, changes.Tag);
        if (code != null)
            foreach (var d in devices)
                if (_doc.Get<Component>(d.Component!.Id) is { } c && c.FunctionCode != code) tx.Update(c with { FunctionCode = code });
        if (changes.Article != null)
        {
            var plan = BulkEdit.Plan(_doc.Entities.ToList(), syms.Select(s => s.Id), BulkEdit.Article, changes.Article, _articles(), _catalog);
            if (plan.Rejected.Count > 0) throw new InvalidOperationException(Text.Format("p12.l2.props.article.refused", plan.Rejected[0].Detail));
            foreach (var c in plan.Changes) tx.Update(BulkEditPlan.Apply(_doc.Get(c.Entity)!, c));
            warnings.AddRange(plan.Warnings);
        }
        foreach (var d in devices)
        {
            var aspects = (d.Component is { } comp ? _doc.Get<Component>(comp.Id)?.Attributes : _doc.Get<SymbolInstance>(d.Anchor.Symbol.Id)?.Attributes) ?? ValueMap.Empty;
            if (function != null && Attr(aspects, TagEngine.FunctionAttribute) != function) _tagging.SetAspect(d.Anchor.Symbol.Id, TagEngine.FunctionAttribute, function);
            if (location != null && Attr(aspects, TagEngine.LocationAttribute) != location) _tagging.SetAspect(d.Anchor.Symbol.Id, TagEngine.LocationAttribute, location);
        }
        tx.Commit();
        return warnings.AsReadOnly();
    }

    /// <summary>Attributs éditables d'un symbole et de son composant (s'il en a un).</summary>
    public AttributeSheet ReadAttributes(EntityId symbol)
    {
        var s = Symbols(new[] { symbol })[0];
        var comp = s.ComponentId is { } cid ? _doc.Get<Component>(cid) : null;
        return new AttributeSheet(s.Id, comp?.Id, comp == null ? Array.Empty<KeyValuePair<string, string>>() : AttributeRules.Editable(comp.Attributes), AttributeRules.Editable(s.Attributes));
    }

    /// <summary>
    /// Remplace les attributs éditables (clés réservées conservées) du composant (<paramref name="componentRows"/> nul = inchangé) et du
    /// symbole, en UNE transaction « Modifier les attributs ». Grille invalide → <see cref="ArgumentException"/>, rien n'est écrit.
    /// </summary>
    public int ApplyAttributes(EntityId symbol, IReadOnlyList<KeyValuePair<string, string>>? componentRows, IReadOnlyList<KeyValuePair<string, string>> symbolRows)
    {
        ArgumentNullException.ThrowIfNull(symbolRows);
        var s = Symbols(new[] { symbol })[0];
        var comp = s.ComponentId is { } cid ? _doc.Get<Component>(cid) : null;
        if (componentRows != null && comp == null) throw new InvalidOperationException(Text.Get("p12.l2.props.nocomponent"));
        if (componentRows != null && AttributeRules.Validate(componentRows) is { } ce) throw new ArgumentException(Describe(ce));
        if (AttributeRules.Validate(symbolRows) is { } se) throw new ArgumentException(Describe(se));
        var updates = new List<Entity>();
        if (comp != null && componentRows != null && AttributeRules.Apply(comp.Attributes, componentRows) is var ca && ca != comp.Attributes) updates.Add(comp with { Attributes = ca });
        if (AttributeRules.Apply(s.Attributes, symbolRows) is var sa && sa != s.Attributes) updates.Add(s with { Attributes = sa });
        if (updates.Count == 0) return 0;
        using var tx = _doc.Begin(Text.Get("p12.tx.component.attributes"));
        foreach (var e in updates) tx.Update(e);
        tx.Commit();
        return updates.Count;
    }

    /// <summary>Message localisé d'une erreur de grille.</summary>
    public static string Describe(AttributeError e) => Text.Format("p12.l2.attr." + e.Reason.ToString().ToLowerInvariant(), e.Row + 1, e.Key, AttributeRules.MaxKey, AttributeRules.MaxValue);
}
