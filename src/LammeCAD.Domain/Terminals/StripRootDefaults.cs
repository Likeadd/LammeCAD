using System.Globalization;
using LammeCAD.Domain.Entities;

namespace LammeCAD.Domain.Terminals;

/// <summary>
/// Réglages par défaut associés à une racine de repère de bornier (« méthode », ADR-0023 § 6) : rangés dans les réglages du projet
/// sous <c>strip.root.&lt;RACINE&gt;</c>, texte <c>clé=valeur;…</c>. Valeurs bornées ; une clé inconnue est refusée à la lecture.
/// </summary>
public sealed record StripRootDefaults
{
    public const string Prefix = "strip.root.";
    public const int MaxRoot = 16;

    public required string Root { get; init; }
    public string FirstNumber { get; init; } = "1";
    public int Levels { get; init; } = 1;
    public string FirstLevel { get; init; } = "1";
    public LevelOrder LevelOrder { get; init; }
    public int BridgeRanksLeft { get; init; } = 1;
    public int BridgeRanksRight { get; init; } = 1;
    public int MaxWiresPerSide { get; init; }
    /// <summary>Référence article par défaut des bornes (vide = aucune).</summary>
    public string Article { get; init; } = "";

    /// <summary>Motif du refus (nul si valide).</summary>
    public string? Error()
    {
        if (RootError(Root) is { } r) return r;
        if (Levels is < 1 or > 16) return $"nombre d'étages hors [1, 16] : {Levels}";
        if (BridgeRanksLeft is < 1 or > BridgeSlots.MaxRank || BridgeRanksRight is < 1 or > BridgeSlots.MaxRank) return $"rangs de pont hors [1, {BridgeSlots.MaxRank}]";
        if (MaxWiresPerSide is < 0 or > Terminal.MaxWiresLimit) return $"fils par côté hors [0, {Terminal.MaxWiresLimit}] : {MaxWiresPerSide}";
        if (!Enum.IsDefined(LevelOrder)) return $"enchaînement d'étages inconnu : {(int)LevelOrder}";
        foreach (var (name, v) in new[] { ("premier numéro", FirstNumber), ("premier étage", FirstLevel), ("article", Article) })
            if (v == null || v.Length > 64 || v.Any(char.IsControl) || v.Contains(';') || v.Contains('=')) return $"{name} invalide : 64 caractères au plus, sans « ; » ni « = »";
        if (FirstNumber.Trim().Length == 0 || FirstLevel.Trim().Length == 0) return "premier numéro et premier étage obligatoires";
        return null;
    }

    public static string? RootError(string? root) =>
        root is null || root.Length is 0 or > MaxRoot || !root.All(char.IsAsciiLetterUpper) ? $"racine invalide : 1 à {MaxRoot} lettres majuscules" : null;

    public string Format() => string.Join(";",
        $"first={FirstNumber.Trim()}", $"levels={Levels}", $"levelFirst={FirstLevel.Trim()}", $"levelOrder={LevelOrder}",
        $"left={BridgeRanksLeft}", $"right={BridgeRanksRight}", $"maxWires={MaxWiresPerSide}", $"article={Article.Trim()}");

    /// <summary>Lit un réglage ; texte invalide : <see cref="FormatException"/>.</summary>
    public static StripRootDefaults Parse(string root, string text)
    {
        var d = new StripRootDefaults { Root = root };
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var part in (text ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = part.IndexOf('=');
            if (eq <= 0) throw new FormatException($"réglage de racine illisible : « {part} »");
            var (k, v) = (part[..eq].Trim(), part[(eq + 1)..].Trim());
            if (!seen.Add(k)) throw new FormatException($"réglage de racine en double : {k}");
            int Int() => int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : throw new FormatException($"{k} : entier attendu");
            d = k switch
            {
                "first" => d with { FirstNumber = v },
                "levels" => d with { Levels = Int() },
                "levelFirst" => d with { FirstLevel = v },
                "levelOrder" => v.Length > 0 && char.IsAsciiLetter(v[0]) && Enum.TryParse<LevelOrder>(v, out var o) && Enum.IsDefined(o) ? d with { LevelOrder = o } : throw new FormatException($"enchaînement inconnu : {v}"),
                "left" => d with { BridgeRanksLeft = Int() },
                "right" => d with { BridgeRanksRight = Int() },
                "maxWires" => d with { MaxWiresPerSide = Int() },
                "article" => d with { Article = v },
                _ => throw new FormatException($"réglage de racine inconnu : {k}"),
            };
        }
        if (d.Error() is { } e) throw new FormatException(e);
        return d;
    }

    /// <summary>Réglages de racine valides du projet (les illisibles sont ignorés), par racine.</summary>
    public static IReadOnlyList<StripRootDefaults> All(ValueMap settings)
    {
        var res = new List<StripRootDefaults>();
        foreach (var (k, v) in settings.Where(kv => kv.Key.StartsWith(Prefix, StringComparison.Ordinal)).OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            var root = k[Prefix.Length..];
            if (RootError(root) != null) continue;
            try { res.Add(Parse(root, v)); }
            catch (FormatException) { }
        }
        return res;
    }

    /// <summary>Racine du repère : lettres initiales après un « - » facultatif (« -XP12 » → « XP »).</summary>
    public static string RootOf(string? tag)
    {
        var s = (tag ?? "").Trim().TrimStart('-');
        int i = 0;
        while (i < s.Length && char.IsAsciiLetter(s[i])) i++;
        return s[..i].ToUpperInvariant();
    }

    /// <summary>Réglage dont la racine est exactement celle du repère, sinon nul.</summary>
    public static StripRootDefaults? For(ValueMap settings, string? tag)
    {
        var root = RootOf(tag);
        return root.Length == 0 ? null : All(settings).FirstOrDefault(d => d.Root == root);
    }

    /// <summary>Bornier avec les réglages de la racine (numérotation et étages).</summary>
    public TerminalStrip ApplyTo(TerminalStrip s) => s with { FirstNumber = FirstNumber.Trim(), FirstLevel = FirstLevel.Trim(), LevelOrder = LevelOrder };

    /// <summary>Borne avec les capacités de la racine (rangs de pont, fils par côté, article si la borne n'en a pas).</summary>
    public Terminal ApplyTo(Terminal t) => t with
    {
        BridgeRanksLeft = Math.Max(BridgeRanksLeft, UsedRank(t, BridgeSide.Left)),
        BridgeRanksRight = Math.Max(BridgeRanksRight, UsedRank(t, BridgeSide.Right)),
        MaxWiresPerSide = MaxWiresPerSide,
        ArticleRef = string.IsNullOrWhiteSpace(t.ArticleRef) && Article.Trim().Length > 0 ? Article.Trim() : t.ArticleRef,
    };

    /// <summary>Rang le plus haut occupé par un pont de ce côté (la capacité n'est jamais réduite sous un pont posé).</summary>
    private static int UsedRank(Terminal t, BridgeSide side) =>
        t.Levels.SelectMany(l => l.Bridges()).Select(b => BridgeSlots.TryParse(b.Slot, out var s, out var r) && s == side ? r : 0).DefaultIfEmpty(0).Max();
}
