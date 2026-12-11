using LammeCAD.Domain.Entities;

namespace LammeCAD.Domain.Terminals;

/// <summary>Désignation saisie d'une borne : « XALIM:1 », « -X1:5 », « X2:PE », « X3:4.2 » (niveau 2 de la borne 4).</summary>
public sealed record TerminalAddress(string Strip, string Number, string? Level)
{
    /// <summary>Forme canonique, identique à <see cref="TerminalNumbering.Designation"/> pour une borne à un niveau.</summary>
    public override string ToString() => Level == null ? $"{Strip}:{Number}" : $"{Strip}:{Number}.{Level}";
}

/// <summary>Lecture et rapprochement des désignations de bornes (pur, sans transaction).</summary>
public static class TerminalDesignation
{
    public const int MaxLength = 64;

    /// <summary>
    /// « bornier:numéro[.niveau] ». Repère et numéro non vides, sans espace ni second « : ». Le niveau suit le premier « . » du numéro.
    /// Faux pour toute autre saisie (aucune exception).
    /// </summary>
    public static bool TryParse(string? text, out TerminalAddress address)
    {
        address = null!;
        var t = text?.Trim() ?? "";
        if (t.Length is 0 or > MaxLength || t.Any(char.IsWhiteSpace)) return false;
        int colon = t.IndexOf(':');
        if (colon <= 0 || colon != t.LastIndexOf(':') || colon == t.Length - 1) return false;
        string strip = t[..colon], rest = t[(colon + 1)..];
        if (strip.Trim('-', '+', '=').Length == 0) return false;
        int dot = rest.IndexOf('.');
        string number = dot < 0 ? rest : rest[..dot];
        string? level = dot < 0 ? null : rest[(dot + 1)..];
        if (number.Length == 0 || level is { Length: 0 }) return false;
        address = new TerminalAddress(strip, number, level);
        return true;
    }

    /// <summary>Même repère de bornier : comparaison sans casse, signe « - » de tête ignoré (« -X1 » ≡ « X1 »).</summary>
    public static bool SameStrip(string a, string b) =>
        string.Equals(a.Trim().TrimStart('-'), b.Trim().TrimStart('-'), StringComparison.OrdinalIgnoreCase);

    /// <summary>Même numéro de borne : comparaison sans casse (« PE » ≡ « pe »).</summary>
    public static bool SameNumber(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Rang (<see cref="Terminal.Order"/>) d'une nouvelle borne numérotée <paramref name="number"/> : devant la première borne de numéro numérique plus
    /// grand (ordre naturel des numéros), sinon en fin de bornier. Les bornes à décaler (rang ≥ rang retenu) sont rendues avec leur nouveau rang.
    /// </summary>
    public static (int Order, IReadOnlyList<Terminal> Shifted) PlaceNew(IReadOnlyList<Terminal> ordered, string number)
    {
        int end = ordered.Count == 0 ? 1 : ordered.Max(t => t.Order) + 1;
        if (!long.TryParse(number, out long n)) return (end, Array.Empty<Terminal>());
        var next = ordered.FirstOrDefault(t => long.TryParse(t.Number.Trim(), out long m) && m > n);
        if (next == null) return (end, Array.Empty<Terminal>());
        int at = next.Order;
        var shifted = ordered.Where(t => t.Order >= at).Select(t => t with { Order = t.Order + 1 }).ToList();
        return (at, shifted);
    }

    /// <summary>
    /// Plage de bornes « de … à … » dans l'ordre du bornier (bornes incluses, dans un sens ou dans l'autre). Nul si l'une des deux bornes est absente.
    /// </summary>
    public static IReadOnlyList<Terminal>? Range(IReadOnlyList<Terminal> ordered, string from, string to)
    {
        int i = IndexOf(ordered, from), j = IndexOf(ordered, to);
        if (i < 0 || j < 0) return null;
        if (i > j) (i, j) = (j, i);
        return ordered.Skip(i).Take(j - i + 1).ToList();
    }

    private static int IndexOf(IReadOnlyList<Terminal> ordered, string number)
    {
        for (int i = 0; i < ordered.Count; i++) if (SameNumber(ordered[i].Number, number)) return i;
        return -1;
    }
}
