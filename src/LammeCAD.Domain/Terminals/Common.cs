using System.Security.Cryptography;
using System.Text;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Symbols;

namespace LammeCAD.Domain.Terminals;

/// <summary>Index d'un instantané d'entités (identifiant en double = violation de contrat).</summary>
internal static class Snapshot
{
    public static Dictionary<EntityId, Entity> Index(IEnumerable<Entity> entities)
    {
        ArgumentNullException.ThrowIfNull(entities);
        var all = new Dictionary<EntityId, Entity>();
        foreach (var e in entities)
        {
            if (e == null) throw new ArgumentException("entité nulle", nameof(entities));
            if (!all.TryAdd(e.Id, e)) throw new ArgumentException($"identifiant d'entité en double : {e.Id}", nameof(entities));
        }
        return all;
    }
}

/// <summary>Groupe de broches désigné par un <see cref="SymbolLink"/> (ADR-0006 § 3).</summary>
internal sealed record LinkTarget(SymbolInstance Symbol, SymbolDefinition Definition, IReadOnlyList<string> Pins);

internal static class Links
{
    /// <summary>Résout le groupe de broches, ou rend nul avec la raison.</summary>
    public static LinkTarget? Resolve(SymbolLink link, IReadOnlyDictionary<EntityId, Entity> all, ISymbolCatalog catalog, out string error)
    {
        error = "";
        if (all.GetValueOrDefault(link.Symbol) is not SymbolInstance s) { error = $"symbole absent : {link.Symbol}"; return null; }
        var def = catalog.Find(s.SymbolKey);
        if (def == null) { error = $"symbole inconnu du catalogue : {s.SymbolKey}"; return null; }
        var pins = new List<string>();
        foreach (var cp in def.ConnectionPoints)
            if (!string.IsNullOrEmpty(cp.Id) && !pins.Contains(cp.Id, StringComparer.Ordinal)) pins.Add(cp.Id);
        var pin = link.Pin ?? "";
        if (pin.Length == 0)
        {
            if (pins.Count == 0) { error = $"symbole sans broche : {s.SymbolKey}"; return null; }
            return new LinkTarget(s, def, pins);
        }
        if (!pins.Contains(pin, StringComparer.Ordinal)) { error = $"broche inconnue « {pin} » sur {s.SymbolKey}"; return null; }
        var group = def.InternalLinks.FirstOrDefault(l => l.Pins.Contains(pin, StringComparer.Ordinal));
        return group == null
            ? new LinkTarget(s, def, new[] { pin })
            : new LinkTarget(s, def, pins.Where(p => group.Pins.Contains(p, StringComparer.Ordinal)).ToList());
    }
}

/// <summary>Identifiants dérivés : GUID version 8 = SHA-256(propriétaire, clé) (ADR-0006 § 11).</summary>
internal static class DerivedId
{
    public static EntityId Of(EntityId owner, string key)
    {
        var bytes = owner.Value.ToByteArray().Concat(Encoding.UTF8.GetBytes(key)).ToArray();
        var h = SHA256.HashData(bytes).AsSpan(0, 16).ToArray();
        h[7] = (byte)((h[7] & 0x0F) | 0x80);
        h[8] = (byte)((h[8] & 0x3F) | 0x80);
        return new EntityId(new Guid(h));
    }
}
