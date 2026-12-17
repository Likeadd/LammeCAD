using System.Globalization;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Symbols;

namespace LammeCAD.Domain.Tagging;

/// <summary>Changement de repère proposé sur un <see cref="Component"/> ou un <see cref="SymbolInstance"/>.</summary>
public sealed record TagChange(EntityId Entity, string OldTag, string NewTag);

/// <summary>Plan de repérage : rien n'est écrit ; l'Application l'applique en une transaction.</summary>
public sealed record TagPlan(ValueList<TagChange> Changes, ValueList<TagIssue> Issues)
{
    public bool IsEmpty => Changes.Count == 0;

    public static Entity Apply(Entity e, TagChange c) => e switch
    {
        _ when e.Id != c.Entity => throw new ArgumentException($"le changement vise {c.Entity}, pas {e.Id}", nameof(c)),
        Component k => k with { Tag = c.NewTag },
        SymbolInstance s => s with { Tag = c.NewTag },
        _ => throw new ArgumentException($"entité {e.Id} sans repère", nameof(e)),
    };

    /// <summary>Toutes les entités, avec les changements appliqués.</summary>
    public IEnumerable<Entity> ApplyTo(IEnumerable<Entity> entities)
    {
        var map = Changes.ToDictionary(c => c.Entity);
        return entities.Select(e => map.TryGetValue(e.Id, out var c) ? Apply(e, c) : e);
    }
}

/// <summary>Origine de la localisation effective d'un équipement.</summary>
public enum LocationSource { None, Device, Frame, Folio, Project }

/// <summary>Repérage automatique des équipements (spec phase 4, ADR-0005). Fonction pure, sans état.</summary>
public static class TagEngine
{
    /// <summary>Attribut (composant ou symbole) qui verrouille le repère de tout l'équipement.</summary>
    public const string LockedAttribute = "tagLocked";
    /// <summary>Aspects IEC 81346 portés par le composant ou l'ancre.</summary>
    public const string FunctionAttribute = "function", LocationAttribute = "location";

    /// <param name="entities">Tout le document (seuls ProjectInfo, Folio, Component, SymbolInstance sont lus).</param>
    /// <param name="catalog">Définitions de symboles (rôles, lettres).</param>
    /// <param name="settings">Nul : lus dans <see cref="ProjectInfo.Settings"/> (défaut si pas de <see cref="ProjectInfo"/>).</param>
    /// <param name="renumberExisting">Faux : les repères existants libres sont conservés, seuls les autres sont attribués.</param>
    public static TagPlan Plan(IEnumerable<Entity> entities, ISymbolCatalog catalog, TagSettings? settings = null, bool renumberExisting = true) =>
        Plan(DeviceModel.Build(entities, catalog), settings, renumberExisting);

    public static TagPlan Plan(DeviceModel model, TagSettings? settings = null, bool renumberExisting = true)
    {
        ArgumentNullException.ThrowIfNull(model);
        settings ??= model.Info is { } info ? TagSettings.FromSettings(info.Settings) : new TagSettings();
        var template = TagSettings.Validate(settings.EffectiveTemplate, TagSettings.Fields, TagSettings.TemplateKey);

        var taggable = model.Devices.Where(d => Letter(d, settings).Length > 0).ToList();
        var alloc = new NumberAllocator();
        // repères intouchables : équipements verrouillés ou non repérables (sans lettre)
        // (+ repères non vides de leurs symboles : le rendu affiche celui du symbole quand le composant n'en a pas)
        foreach (var d in model.Devices.Where(d => d.Locked || Letter(d, settings).Length == 0))
        {
            if (d.Tag.Length > 0) alloc.TryTake(d.Tag);
            foreach (var m in d.Members) if (m.Symbol.Tag.Trim() is { Length: > 0 } t) alloc.TryTake(t);
        }
        // un composant sans symbole capterait par son repère le symbole qui le recevrait (regroupement modifié)
        foreach (var c in model.UnusedComponents) if (c.Tag.Trim() is { Length: > 0 } t) alloc.TryTake(t);

        var final = new Dictionary<Device, string>();
        if (!renumberExisting)
            foreach (var d in taggable.Where(d => !d.Locked && d.Tag.Length > 0))
                if (alloc.TryTake(d.Tag)) final[d] = d.Tag;

        foreach (var d in taggable.Where(d => !d.Locked && !final.ContainsKey(d)))
        {
            var a = d.Anchor;
            string Value(string f) => f switch
            {
                "L" => Letter(d, settings),
                "F" => a.Location.FolioNumber.ToString(CultureInfo.InvariantCulture),
                "C" => a.Location.Column.ToString(CultureInfo.InvariantCulture),
                _ => a.Location.RowLetter, // "R"
            };
            final[d] = alloc.Allocate(settings.Scheme == TagScheme.Iec81346 ? AspectPrefix(d, settings, model) : "", template, Value);
        }

        var changes = new List<TagChange>();
        foreach (var (d, tag) in final)
        {
            if (d.Component is { } c && c.Tag != tag) changes.Add(new TagChange(c.Id, c.Tag, tag));
            foreach (var m in d.Members)
                if (m.Symbol.Tag != tag && !(d.Component != null && m.Symbol.Tag.Length == 0))
                    changes.Add(new TagChange(m.Symbol.Id, m.Symbol.Tag, tag));
        }
        changes.Sort((x, y) => x.Entity.Value.CompareTo(y.Entity.Value));
        return new TagPlan(changes.ToValueList(), model.Issues.ToValueList());
    }

    /// <summary><c>FunctionCode</c> tel quel, sinon lettre de définition traduite.</summary>
    private static string Letter(Device d, TagSettings s) =>
        d.FunctionCode.Length > 0 ? d.FunctionCode : d.DefinitionLetter.Length > 0 ? s.MapLetter(d.DefinitionLetter) : "";

    /// <summary><c>=fonction+localisation-</c>, segments vides omis ; localisation : entité > cadre de localisation > folio de l'ancre > projet.</summary>
    private static string AspectPrefix(Device d, TagSettings s, DeviceModel model)
    {
        var (ff, _) = s.FolioAspects(d.Anchor.Symbol.FolioId);
        var func = Attr(d, FunctionAttribute) ?? ff;
        var loc = EffectiveLocation(d, s, model).Value;
        return s.AspectPrefix(func, loc);
    }

    /// <summary>
    /// Localisation effective d'un équipement et son origine : saisie sur l'équipement, sinon cadre de localisation contenant son ancre, sinon folio
    /// de l'ancre, sinon projet ; vide si rien n'est renseigné.
    /// </summary>
    public static (string Value, LocationSource Source) EffectiveLocation(Device d, TagSettings s, DeviceModel model)
    {
        if (Attr(d, LocationAttribute) is { } own) return (own, LocationSource.Device);
        if (model.FrameLocation(d.Anchor.Symbol.FolioId, d.Anchor.Symbol.Position) is { Length: > 0 } frame) return (frame, LocationSource.Frame);
        if (s.FolioLocation(d.Anchor.Symbol.FolioId) is { } folio) return (folio, LocationSource.Folio);
        var (_, project) = s.FolioAspects(d.Anchor.Symbol.FolioId);
        return project.Length == 0 ? ("", LocationSource.None) : (project, LocationSource.Project);
    }

    /// <summary>Fonction effective d'un équipement : saisie sur l'équipement, sinon celle du folio de l'ancre, sinon du projet ; vide si rien.</summary>
    public static string EffectiveFunction(Device d, TagSettings s) => Attr(d, FunctionAttribute) ?? s.FolioAspects(d.Anchor.Symbol.FolioId).Function;

    private static string? Attr(Device d, string key) =>
        d.Component?.Attributes is { } ca && ca.TryGetValue(key, out var v) && v.Trim().Length > 0 ? v.Trim()
        : d.Anchor.Symbol.Attributes.TryGetValue(key, out var w) && w.Trim().Length > 0 ? w.Trim()
        : null;
}
