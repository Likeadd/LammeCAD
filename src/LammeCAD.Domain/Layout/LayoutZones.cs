using System.Globalization;
using LammeCAD.Domain.Entities;

namespace LammeCAD.Domain.Layout;

/// <summary>
/// Appartenance des appareils à une zone d'implantation, sans changement de schéma : <b>affectée</b> par l'attribut <see cref="MembersKey"/> de la zone
/// (identités d'objets <see cref="LayoutPlaceable.DeviceId"/> séparées par « ; », y compris des objets pas encore placés) et <b>calculée</b> par la
/// géométrie (centre d'emprise d'un élément placé dans la zone, même armoire, même face, même plaque/porte). L'appartenance est l'union des deux.
/// Une zone sert de filtre à la disposition automatique (<see cref="ArrangeOptions.ZoneMembersOnly"/>).
/// </summary>
public static class LayoutZones
{
    public const string MembersKey = "zone.members";

    /// <summary>Nombre maximal d'objets affectés à une zone.</summary>
    public const int MaxAssigned = 500;

    /// <summary>Objets affectés à la zone (attribut) ; entrées illisibles ignorées.</summary>
    public static IReadOnlyList<EntityId> Assigned(LayoutItem zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        var result = new List<EntityId>();
        if (zone.Kind != LayoutItemKind.Zone || !zone.Attributes.TryGetValue(MembersKey, out var raw) || string.IsNullOrWhiteSpace(raw)) return result;
        foreach (var part in raw.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            if (Guid.TryParse(part, CultureInfo.InvariantCulture, out var g) && g != Guid.Empty && result.Count < MaxAssigned)
            {
                var id = new EntityId(g);
                if (!result.Contains(id)) result.Add(id);
            }
        return result;
    }

    /// <summary>Attributs de zone portant exactement <paramref name="ids"/> (triés, sans doublon) ; aucune identité : l'attribut est retiré.</summary>
    public static ValueMap WithAssigned(ValueMap attributes, IEnumerable<EntityId> ids)
    {
        ArgumentNullException.ThrowIfNull(ids);
        var sorted = ids.Distinct().OrderBy(i => i.Value).ToList();
        if (sorted.Count > MaxAssigned) throw new ArgumentException($"une zone ne reçoit pas plus de {MaxAssigned} objets");
        return sorted.Count == 0 ? attributes.Without(MembersKey) : attributes.With(MembersKey, string.Join(';', sorted.Select(i => i.Value.ToString("D", CultureInfo.InvariantCulture))));
    }

    /// <summary>Objets placés dont le centre d'emprise est dans la zone (appartenance calculée).</summary>
    public static IReadOnlySet<EntityId> Computed(LayoutContext ctx, LayoutItem zone)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(zone);
        var set = new HashSet<EntityId>();
        var zsize = LayoutSizes.Resolve(zone, ctx);
        if (zone.Kind != LayoutItemKind.Zone || zone.Error() != null || !zsize.IsKnown) return set;
        var rect = LayoutSizes.Footprint(zone, zsize);
        const double eps = LayoutChecker.Eps;
        foreach (var it in ctx.Items)
        {
            if (it.IsOwn || it.Error() != null || it.EnclosureId != zone.EnclosureId || it.Face != zone.Face || it.Sheet != zone.Sheet) continue;
            var info = ctx.Target(it);
            if (!info.Valid || info.DeviceId is not { } device) continue;
            var size = LayoutSizes.Resolve(it, ctx);
            if (!size.IsKnown) continue;
            var c = LayoutSizes.Footprint(it, size).Center;
            if (c.X >= rect.X - eps && c.X <= rect.Right + eps && c.Y >= rect.Y - eps && c.Y <= rect.Bottom + eps) set.Add(device);
        }
        return set;
    }

    /// <summary>Appartenance de la zone : objets affectés puis objets calculés.</summary>
    public static IReadOnlySet<EntityId> Members(LayoutContext ctx, LayoutItem zone)
    {
        var set = new HashSet<EntityId>(Computed(ctx, zone));
        foreach (var id in Assigned(zone)) set.Add(id);
        return set;
    }

    /// <summary>Zones d'une armoire (toutes faces) dont l'objet est membre, par Id.</summary>
    public static IReadOnlyList<LayoutItem> ZonesOf(LayoutContext ctx, EntityId device)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        return ctx.Items.Where(z => z.Kind == LayoutItemKind.Zone && z.Error() == null && Members(ctx, z).Contains(device)).OrderBy(z => z.Id.Value).ToList();
    }
}
