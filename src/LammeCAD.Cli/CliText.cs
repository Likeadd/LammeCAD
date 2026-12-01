using System.Text;

namespace LammeCAD.Cli;

/// <summary>Nettoyage des textes issus d'un fichier non fiable avant écriture sur le terminal (pas d'injection de séquences ANSI).</summary>
internal static class CliText
{
    public const char Replacement = '�';

    /// <summary>Marques et contrôles de direction du texte (anti « Trojan Source ») et séparateurs de ligne Unicode.</summary>
    private static bool IsBidiOrSeparator(char c) =>
        c is (char)0x061C or (char)0x200E or (char)0x200F or (char)0x2028 or (char)0x2029 || (c >= (char)0x202A && c <= (char)0x202E) || (c >= (char)0x2066 && c <= (char)0x2069);

    /// <summary>
    /// Tout caractère de contrôle (U+0000–U+001F sauf tabulation, U+007F–U+009F), de direction bidirectionnelle (U+061C, U+200E/F, U+202A–202E,
    /// U+2066–2069), séparateur de ligne (U+2028/9) ou demi-codet isolé est remplacé par « � ».
    /// </summary>
    public static string Clean(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        StringBuilder? sb = null;
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            bool bad = (c < 0x20 && c != '\t') || (c >= 0x7F && c <= 0x9F) || IsBidiOrSeparator(c)
                || (char.IsHighSurrogate(c) && !(i + 1 < s.Length && char.IsLowSurrogate(s[i + 1])))
                || (char.IsLowSurrogate(c) && !(i > 0 && char.IsHighSurrogate(s[i - 1])));
            if (bad) { sb ??= new StringBuilder(s, 0, i, s.Length); sb.Append(Replacement); }
            else sb?.Append(c);
        }
        return sb?.ToString() ?? s;
    }
}
