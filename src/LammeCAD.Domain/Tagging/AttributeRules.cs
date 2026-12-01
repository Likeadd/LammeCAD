using LammeCAD.Domain.Entities;

namespace LammeCAD.Domain.Tagging;

/// <summary>Motif de refus d'une grille d'attributs.</summary>
public enum AttributeRefusal { EmptyKey, KeyTooLong, ControlCharacter, DuplicateKey, ValueTooLong, ReservedKey }

/// <summary>Refus d'une ligne : <see cref="Row"/> = indice (0-based) dans la grille, <see cref="Key"/> = clé saisie (rognée).</summary>
public sealed record AttributeError(int Row, AttributeRefusal Reason, string Key);

/// <summary>
/// Règles de la grille « Modifier les attributs » (spec P12 § 6, <c>component.attribute.edit</c>) : clé rognée non vide, au plus
/// <see cref="MaxKey"/> caractères, sans caractère de contrôle, unique (ordinale) ; valeur au plus <see cref="MaxValue"/> caractères ; clés
/// réservées (<see cref="Reserved"/>, casse ignorée) refusées : aspects IEC 81346 (modifiables par les propriétés du composant), verrou de
/// repère et article (commandes dédiées). Valeur blanche : l'attribut est retiré. Fonction pure.
/// </summary>
public static class AttributeRules
{
    public const int MaxKey = 64, MaxValue = 4096;

    public static IReadOnlyList<string> Reserved { get; } = new[]
    {
        TagEngine.FunctionAttribute, TagEngine.LocationAttribute, TagEngine.LockedAttribute, Articles.ProjectArticleRefs.Attribute,
    };

    public static bool IsReserved(string key) => Reserved.Contains(key.Trim(), StringComparer.OrdinalIgnoreCase);

    /// <summary>Première erreur de la grille, nulle si elle est valide.</summary>
    public static AttributeError? Validate(IReadOnlyList<KeyValuePair<string, string>> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < rows.Count; i++)
        {
            var key = rows[i].Key?.Trim() ?? "";
            var value = rows[i].Value ?? "";
            if (key.Length == 0) return new AttributeError(i, AttributeRefusal.EmptyKey, key);
            if (key.Length > MaxKey) return new AttributeError(i, AttributeRefusal.KeyTooLong, key[..MaxKey]);
            if (key.Any(char.IsControl)) return new AttributeError(i, AttributeRefusal.ControlCharacter, key);
            if (IsReserved(key)) return new AttributeError(i, AttributeRefusal.ReservedKey, key);
            if (!seen.Add(key)) return new AttributeError(i, AttributeRefusal.DuplicateKey, key);
            if (value.Length > MaxValue) return new AttributeError(i, AttributeRefusal.ValueTooLong, key);
        }
        return null;
    }

    /// <summary>
    /// Nouvelle table : attributs réservés de <paramref name="current"/> conservés tels quels, puis les lignes (valeur blanche = retirée).
    /// Grille invalide → <see cref="ArgumentException"/> (valider d'abord par <see cref="Validate"/>).
    /// </summary>
    public static ValueMap Apply(ValueMap current, IReadOnlyList<KeyValuePair<string, string>> rows)
    {
        if (Validate(rows) is { } e) throw new ArgumentException($"grille d'attributs invalide : ligne {e.Row + 1} ({e.Reason})", nameof(rows));
        var map = ValueMap.Empty;
        foreach (var kv in current)
            if (IsReserved(kv.Key)) map = map.With(kv.Key, kv.Value);
        foreach (var kv in rows)
            if (!string.IsNullOrWhiteSpace(kv.Value)) map = map.With(kv.Key.Trim(), kv.Value);
        return map;
    }

    /// <summary>Lignes éditables d'une table (attributs non réservés, ordre ordinal des clés).</summary>
    public static IReadOnlyList<KeyValuePair<string, string>> Editable(ValueMap map) =>
        map.Where(kv => !IsReserved(kv.Key)).OrderBy(kv => kv.Key, StringComparer.Ordinal).ToList().AsReadOnly();
}
