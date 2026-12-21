using System.Security.Cryptography;
using System.Text;
using LammeCAD.Domain.Clipboard;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Reports;

namespace LammeCAD.Domain.Layers;

/// <summary>Changement proposé par un plan de calques : insertion (Before nul), suppression (After nul) ou mise à jour.</summary>
public sealed record LayerChange(EntityId Id, Entity? Before, Entity? After);

/// <summary>Plan pur (ADR-0017 § 1) : <see cref="Revision"/> = révision du document au calcul (plan périmé si elle change). Refusé = aucun changement.</summary>
public sealed record LayerPlan(ValueList<LayerChange> Changes, ValueList<string> Refusals, ValueList<string> Notes)
{
    public long Revision { get; init; }
    public bool IsRefused => Refusals.Count > 0;
}

/// <summary>
/// Plans de calques (spec P14 L4-e [CRITIQUE]). Fonctions pures : aucune écriture ; un plan = une transaction.
/// Un plan identique à l'état courant ne contient aucun changement.
/// </summary>
public static class LayerPlans
{
    private const int MaxDescription = 256;

    private static LayerPlan Refuse(string why) => new(ValueList<LayerChange>.Empty, ValueList.Of(why), ValueList<string>.Empty);
    private static LayerPlan Ok(List<LayerChange> changes, params string[] notes) =>
        new(new ValueList<LayerChange>(changes), ValueList<string>.Empty, new ValueList<string>(notes));

    /// <summary>Identifiant déterministe de la définition d'un calque (plans purs : aucun GUID aléatoire).</summary>
    /// <summary>
    /// Fonction pure de <paramref name="all"/> : le sel augmente tant que l'identifiant est pris (un calque renommé garde l'identifiant
    /// dérivé de son ancien nom, qui ne doit pas empêcher de redéfinir ce nom).
    /// </summary>
    private static EntityId DefinitionId(IReadOnlyList<Entity> all, string name)
    {
        var used = all.Select(e => e.Id).ToHashSet();
        for (int salt = 0; ; salt++)
        {
            var h = SHA256.HashData(Encoding.UTF8.GetBytes("layer:" + name.ToUpperInvariant() + (salt == 0 ? "" : ":" + salt)));
            var id = new EntityId(new Guid(h.AsSpan(0, 16)));
            if (!used.Contains(id)) return id;
        }
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static LayerDefinition? DefinitionOf(IReadOnlyList<Entity> all, LayerTable t, string name) =>
        t.Get(name).Definition is { } id ? all.OfType<LayerDefinition>().FirstOrDefault(d => d.Id == id) : null;

    public static LayerPlan Define(IReadOnlyList<Entity> all, string name, bool visible, bool locked, uint? color, string description)
    {
        ArgumentNullException.ThrowIfNull(all);
        if (LayerTable.CheckName(name) is { } bad) return Refuse(bad);
        if (description == null || description.Length > MaxDescription || description.Any(char.IsControl))
            return Refuse($"la description du calque dépasse {MaxDescription} caractères ou contient un caractère de contrôle");
        var t = LayerTable.Build(all);
        if (Same(name, LayerTable.Default)) return Refuse("le calque « 0 » existe toujours");
        if (t.Get(name).Definition != null) return Refuse($"le calque « {name} » existe déjà");
        if (all.OfType<LayerDefinition>().Count() >= LayerTable.MaxLayers) return Refuse($"plus de {LayerTable.MaxLayers} calques");
        // un nom déjà utilisé par des entités garde l'orthographe des entités
        var canonical = t.Contains(name) ? t.Get(name).Name : name;
        var def = new LayerDefinition { Id = DefinitionId(all, canonical), Name = canonical, Visible = visible, Locked = locked, Color = color, Description = description };
        return Ok(new List<LayerChange> { new(def.Id, null, def) });
    }

    public static LayerPlan Update(IReadOnlyList<Entity> all, string name, bool? visible, bool? locked, uint? color, bool clearColor)
    {
        ArgumentNullException.ThrowIfNull(all);
        if (clearColor && color != null) return Refuse("couleur à définir et à effacer en même temps");
        var t = LayerTable.Build(all);
        if (name == null || !t.Contains(name)) return Refuse($"calque inconnu : « {name} »");
        var s = t.Get(name);
        var nv = visible ?? s.Visible;
        var nl = locked ?? s.Locked;
        var nc = clearColor ? null : color ?? s.Color;
        if (DefinitionOf(all, t, name) is { } d)
        {
            var after = d with { Visible = nv, Locked = nl, Color = nc };
            return after == d ? Ok(new List<LayerChange>()) : Ok(new List<LayerChange> { new(d.Id, d, after) });
        }
        if (nv == s.Visible && nl == s.Locked && nc == s.Color) return Ok(new List<LayerChange>());
        var def = new LayerDefinition { Id = DefinitionId(all, s.Name), Name = s.Name, Visible = nv, Locked = nl, Color = nc };
        return Ok(new List<LayerChange> { new(def.Id, null, def) });
    }

    public static LayerPlan Rename(IReadOnlyList<Entity> all, string from, string to)
    {
        ArgumentNullException.ThrowIfNull(all);
        var t = LayerTable.Build(all);
        if (from == null || !t.Contains(from)) return Refuse($"calque inconnu : « {from} »");
        if (Same(from, LayerTable.Default)) return Refuse("le calque « 0 » ne se renomme pas");
        // nom tel qu'écrit dans la table (« GEN.STRIP » saisi désigne « gen.strip »)
        if (GeneratedContent.IsGenerated(new TextItem { Id = default, FolioId = default, Layer = t.Get(from).Name })) return Refuse("un calque de contenu généré ne se renomme pas");
        if (to == from) return Ok(new List<LayerChange>());
        if (LayerTable.CheckName(to) is { } bad) return Refuse(bad);
        if (!Same(from, to) && t.Contains(to)) return Refuse($"le calque « {to} » existe déjà (pas de fusion silencieuse)");
        var changes = new List<LayerChange>();
        foreach (var d in all.OfType<LayerDefinition>().Where(d => Same(d.Name ?? "", from)))
            if (d.Name != to) changes.Add(new LayerChange(d.Id, d, d with { Name = to }));
        var moved = 0;
        foreach (var e in all.OfType<FolioEntity>().Where(e => Same(e.Layer, from)))
        {
            if (e.Layer == to) continue;
            changes.Add(new LayerChange(e.Id, e, Relayer(e, to)));
            moved++;
        }
        if (Same(t.Current, from) && t.Current != to && CurrentChange(all, to) is { } cur) changes.Add(cur);
        return Ok(changes, $"{moved} entité(s) suivent le calque");
    }

    public static LayerPlan Delete(IReadOnlyList<Entity> all, string name, string moveTo = LayerTable.Default)
    {
        ArgumentNullException.ThrowIfNull(all);
        var t = LayerTable.Build(all);
        if (name == null || !t.Contains(name)) return Refuse($"calque inconnu : « {name} »");
        if (Same(name, LayerTable.Default)) return Refuse("le calque « 0 » ne se supprime pas");
        if (GeneratedContent.IsGenerated(new TextItem { Id = default, FolioId = default, Layer = t.Get(name).Name })) return Refuse("un calque de contenu généré ne se supprime pas");
        if (moveTo == null || !t.Contains(moveTo)) return Refuse($"calque de réaffectation inconnu : « {moveTo} »");
        if (Same(name, moveTo)) return Refuse("le calque de réaffectation doit être différent");
        if (LayerTable.IsReserved(moveTo) || LayerTable.IsReserved(t.Get(moveTo).Name)) return Refuse($"« {moveTo} » est un calque réservé (système ou contenu généré) : choisissez un autre calque de réaffectation");
        var target = t.Get(moveTo).Name;
        var changes = new List<LayerChange>();
        foreach (var d in all.OfType<LayerDefinition>().Where(d => Same(d.Name ?? "", name)))
            changes.Add(new LayerChange(d.Id, d, null));
        var moved = 0;
        foreach (var e in all.OfType<FolioEntity>().Where(e => Same(e.Layer, name)))
        {
            changes.Add(new LayerChange(e.Id, e, Relayer(e, target)));
            moved++;
        }
        if (Same(t.Current, name) && CurrentChange(all, target) is { } cur) changes.Add(cur);
        return Ok(changes, $"{moved} entité(s) réaffectée(s) au calque « {target} »");
    }

    public static LayerPlan Assign(IReadOnlyList<Entity> all, IReadOnlyList<EntityId> ids, string name)
    {
        ArgumentNullException.ThrowIfNull(all);
        ArgumentNullException.ThrowIfNull(ids);
        if (LayerTable.CheckName(name) is { } bad) return Refuse(bad);
        if (ids.Count > ClipboardCodec.MaxItems) return Refuse($"plus de {ClipboardCodec.MaxItems} entités");
        var t = LayerTable.Build(all);
        var target = t.Contains(name) ? t.Get(name).Name : name;
        var byId = all.OfType<FolioEntity>().ToDictionary(e => e.Id);
        var changes = new List<LayerChange>();
        var skipped = 0;
        foreach (var id in ids.Distinct())
        {
            if (!byId.TryGetValue(id, out var e)) { skipped++; continue; }
            if (GeneratedContent.IsGenerated(e)) return Refuse("le contenu généré ne s'affecte pas à un calque");
            if (Same(e.Layer, target)) continue;
            changes.Add(new LayerChange(e.Id, e, Relayer(e, target)));
        }
        return Ok(changes, skipped > 0 ? new[] { $"{skipped} identifiant(s) ignoré(s) (pas une entité de folio)" } : Array.Empty<string>());
    }

    public static LayerPlan SetCurrent(IReadOnlyList<Entity> all, string name)
    {
        ArgumentNullException.ThrowIfNull(all);
        var t = LayerTable.Build(all);
        if (name == null || !t.Contains(name)) return Refuse($"calque inconnu : « {name} »");
        var target = t.Get(name).Name;
        if (LayerTable.IsReserved(target)) return Refuse($"« {target} » est un calque réservé (système ou contenu généré) : il ne peut pas être le calque courant");
        if (t.Current == target) return Ok(new List<LayerChange>());
        if (CurrentChange(all, target) is not { } ch) return Refuse("le document ne contient pas de ProjectInfo");
        return Ok(new List<LayerChange> { ch });
    }

    /// <summary>Mise à jour de <c>layers.current</c> (« 0 » = clé retirée : octets d'un projet par défaut inchangés). Nul si pas de ProjectInfo ou rien à changer.</summary>
    private static LayerChange? CurrentChange(IReadOnlyList<Entity> all, string current)
    {
        var info = all.OfType<ProjectInfo>().FirstOrDefault();
        if (info == null) return null;
        var settings = current == LayerTable.Default ? info.Settings.Without(LayerTable.CurrentKey) : info.Settings.With(LayerTable.CurrentKey, current);
        var after = info with { Settings = settings };
        return after == info ? null : new LayerChange(info.Id, info, after);
    }

    private static FolioEntity Relayer(FolioEntity e, string layer) => e with { Layer = layer };
}
