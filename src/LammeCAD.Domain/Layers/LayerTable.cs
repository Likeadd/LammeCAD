using LammeCAD.Domain.Entities;

namespace LammeCAD.Domain.Layers;

/// <summary>État effectif d'un calque ; <see cref="Definition"/> nul = calque implicite (utilisé sans définition, ou « 0 » non défini).</summary>
public sealed record LayerState(string Name, bool Visible, bool Locked, uint? Color, EntityId? Definition, int Count);

/// <summary>
/// Table des calques (spec P14 L4-e, ADR-0018 § 7) : calques définis ∪ noms utilisés ∪ « 0 ». Correspondance ordinale insensible à la casse.
/// Lecture seule : aucun effet électrique (I15) — ce type n'est consulté que par le dessin, le pointage et la sélection.
/// </summary>
public sealed class LayerTable
{
    public const string Default = "0", ReservedPrefix = "VC_", CurrentKey = "layers.current";
    public const int MaxName = 64, MaxLayers = 1000;

    private readonly Dictionary<string, LayerState> _byName;
    private readonly List<LayerState> _all;

    private LayerTable(Dictionary<string, LayerState> byName, string current)
    {
        _byName = byName;
        _all = byName.Values.OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ThenBy(s => s.Name, StringComparer.Ordinal).ToList();
        Current = current;
    }

    public static LayerTable Build(IEnumerable<Entity> all)
    {
        ArgumentNullException.ThrowIfNull(all);
        var defs = new Dictionary<string, LayerDefinition>(StringComparer.OrdinalIgnoreCase);
        var used = new Dictionary<string, (string Name, int Count)>(StringComparer.OrdinalIgnoreCase);
        string? current = null;
        foreach (var e in all)
        {
            switch (e)
            {
                case LayerDefinition d:
                    var key = d.Name ?? "";
                    // doublon toléré (fichier ancien ou externe) : la définition de plus petit Id l'emporte, de façon déterministe
                    if (!defs.TryGetValue(key, out var prev) || d.Id.Value.CompareTo(prev.Id.Value) < 0) defs[key] = d;
                    break;
                case FolioEntity f:
                    var l = f.Layer ?? Default;
                    used[l] = used.TryGetValue(l, out var u)
                        ? (string.CompareOrdinal(l, u.Name) < 0 ? l : u.Name, u.Count + 1)
                        : (l, 1);
                    break;
                case ProjectInfo p when p.Settings.TryGetValue(CurrentKey, out var c):
                    current = c;
                    break;
            }
        }
        var map = new Dictionary<string, LayerState>(StringComparer.OrdinalIgnoreCase);
        foreach (var d in defs.Values)
            map[d.Name ?? ""] = new LayerState(d.Name ?? "", d.Visible, d.Locked, d.Color, d.Id, used.TryGetValue(d.Name ?? "", out var n) ? n.Count : 0);
        foreach (var (k, v) in used)
            if (!map.ContainsKey(k)) map[k] = new LayerState(v.Name, true, false, null, null, v.Count);
        if (!map.ContainsKey(Default)) map[Default] = new LayerState(Default, true, false, null, null, 0);
        return new LayerTable(map, string.IsNullOrEmpty(current) ? Default : current);
    }

    /// <summary>Tous les calques, triés (ordinal insensible à la casse).</summary>
    public IReadOnlyList<LayerState> All => _all;

    /// <summary>Calque courant (<c>ProjectInfo.Settings["layers.current"]</c>, défaut « 0 »).</summary>
    public string Current { get; }

    public bool Contains(string name) => name != null && _byName.ContainsKey(name);

    /// <summary>État du calque ; un nom inconnu est un calque implicite (visible, déverrouillé, sans couleur).</summary>
    public LayerState Get(string name) =>
        name != null && _byName.TryGetValue(name, out var s) ? s : new LayerState(name ?? Default, true, false, null, null, 0);

    public bool IsVisible(FolioEntity e) => Get(e.Layer).Visible;

    /// <summary>Pointable et sélectionnable : visible et déverrouillé.</summary>
    public bool IsPickable(FolioEntity e) { var s = Get(e.Layer); return s.Visible && !s.Locked; }

    /// <summary>Couleur de calque de l'entité (nul si aucune).</summary>
    public uint? ColorOf(FolioEntity e) => Get(e.Layer).Color;

    /// <summary>Vrai si au moins un calque est masqué, verrouillé ou coloré (sinon le rendu et le pointage restent strictement identiques à P13).</summary>
    public bool HasEffect => _all.Any(s => !s.Visible || s.Locked || s.Color != null);

    /// <summary>Calque système (<c>VC_*</c>, insensible à la casse) ou de contenu généré (<c>gen.*</c>) : aucun contenu utilisateur ne doit y être placé.</summary>
    public static bool IsReserved(string? name) =>
        name != null && (name.StartsWith(ReservedPrefix, StringComparison.OrdinalIgnoreCase)
            || name.StartsWith(LammeCAD.Domain.Reports.GeneratedContent.LayerPrefix, StringComparison.OrdinalIgnoreCase));

    /// <summary>Motif de refus d'un nom de calque (saisie), ou nul s'il est valide.</summary>
    public static string? CheckName(string name)
    {
        if (string.IsNullOrEmpty(name)) return "le nom du calque est vide";
        if (name.Length > MaxName) return $"le nom du calque dépasse {MaxName} caractères";
        if (name.Any(char.IsControl)) return "le nom du calque contient un caractère de contrôle";
        if (name != name.Trim()) return "le nom du calque ne peut pas commencer ni finir par une espace";
        if (name.StartsWith(ReservedPrefix, StringComparison.OrdinalIgnoreCase)) return $"le préfixe « {ReservedPrefix} » est réservé aux calques système";
        if (name.StartsWith(LammeCAD.Domain.Reports.GeneratedContent.LayerPrefix, StringComparison.OrdinalIgnoreCase)) return $"le préfixe « {LammeCAD.Domain.Reports.GeneratedContent.LayerPrefix} » est réservé au contenu généré";
        return null;
    }
}
