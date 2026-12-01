using System.Globalization;
using System.Text;

namespace LammeCAD.Domain.Tagging;

/// <summary>
/// Gabarit de repère : texte littéral et champs <c>{X}</c> ou <c>{X:w}</c> (w = 1..9, remplissage par des zéros à gauche,
/// champs numériques seulement). <c>{N}</c> est le compteur. Pas d'échappement : <c>{</c> et <c>}</c> sont réservés.
/// </summary>
public sealed class TagTemplate
{
    private readonly List<(string Text, string? Field, int Width)> _parts;

    private TagTemplate(string source, List<(string Text, string? Field, int Width)> parts)
    {
        Source = source;
        _parts = parts;
        HasCounter = parts.Any(p => p.Field == "N");
    }

    public string Source { get; }
    public bool HasCounter { get; }

    /// <summary>Analyse <paramref name="template"/> ; <see cref="FormatException"/> si vide, accolade isolée, champ inconnu ou largeur hors 1..9.</summary>
    public static TagTemplate Parse(string template, IReadOnlyCollection<string> fields)
    {
        if (string.IsNullOrWhiteSpace(template)) throw new FormatException("gabarit vide");
        var parts = new List<(string Text, string? Field, int Width)>();
        var lit = new StringBuilder();
        for (int i = 0; i < template.Length; i++)
        {
            char ch = template[i];
            if (ch == '}') throw new FormatException($"accolade fermante isolée dans « {template} »");
            if (ch != '{') { lit.Append(ch); continue; }
            int end = template.IndexOf('}', i);
            if (end < 0) throw new FormatException($"accolade non fermée dans « {template} »");
            var body = template.Substring(i + 1, end - i - 1);
            var colon = body.IndexOf(':');
            var name = colon < 0 ? body : body[..colon];
            int width = 0;
            if (colon >= 0 && !(body.Length == colon + 2 && body[^1] is >= '1' and <= '9'))
                throw new FormatException($"largeur invalide dans « {{{body}}} » (1 à 9)");
            if (colon >= 0) width = body[^1] - '0';
            if (!fields.Contains(name)) throw new FormatException($"champ inconnu « {{{name}}} » (permis : {string.Join(", ", fields)})");
            if (lit.Length > 0) { parts.Add((lit.ToString(), null, 0)); lit.Clear(); }
            parts.Add(("", name, width));
            i = end;
        }
        if (lit.Length > 0) parts.Add((lit.ToString(), null, 0));
        return new TagTemplate(template, parts);
    }

    /// <summary>Rendu ; <paramref name="n"/> nul = clé du compteur (<c>{N}</c> rendu vide).</summary>
    public string Render(Func<string, string> value, int? n)
    {
        var sb = new StringBuilder();
        foreach (var (text, field, width) in _parts)
        {
            if (field == null) { sb.Append(text); continue; }
            var v = field == "N" ? (n?.ToString(CultureInfo.InvariantCulture) ?? "") : value(field);
            sb.Append(width > 0 && v.Length > 0 && v.All(char.IsAsciiDigit) ? v.PadLeft(width, '0') : v);
        }
        return sb.ToString();
    }

    public override string ToString() => Source;
}

/// <summary>
/// Attribution sans collision : compteur par clé (rendu sans <c>{N}</c>) à partir de 1 ; tout candidat déjà pris est sauté.
/// Sans <c>{N}</c> : la clé pour n = 1, puis clé + « . » + n.
/// </summary>
internal sealed class NumberAllocator
{
    private readonly HashSet<string> _taken = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _next = new(StringComparer.Ordinal);

    public bool TryTake(string s) => _taken.Add(s);

    public string Allocate(string prefix, TagTemplate template, Func<string, string> value)
    {
        var key = prefix + template.Render(value, null);
        int n = _next.GetValueOrDefault(key, 1);
        while (true)
        {
            var c = template.HasCounter ? prefix + template.Render(value, n) : n == 1 ? key : key + "." + n.ToString(CultureInfo.InvariantCulture);
            n++;
            if (_taken.Add(c)) { _next[key] = n; return c; }
        }
    }
}
