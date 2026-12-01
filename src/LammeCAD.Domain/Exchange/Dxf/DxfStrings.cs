using System.Globalization;
using System.Text;

namespace LammeCAD.Domain.Exchange.Dxf;

/// <summary>
/// Décodage des textes d'un DXF (entrée non fiable) : octets → chaîne sans exception (UTF-8 invalide ou octet non défini → U+FFFD), séquences <c>\U+XXXX</c>,
/// <c>%%c %%d %%p %%%</c>, mise en forme MTEXT retirée, puis nettoyage (contrôles C0/C1, bidirectionnel et largeur nulle retirés, NFC ; règles de l'import tabulaire).
/// </summary>
internal static class DxfStrings
{
    private static readonly char[] Cp1252High =
    {
        '€', '�', '‚', 'ƒ', '„', '…', '†', '‡', 'ˆ', '‰', 'Š', '‹', 'Œ', '�', 'Ž', '�',
        '�', '‘', '’', '“', '”', '•', '–', '—', '˜', '™', 'š', '›', 'œ', '�', 'ž', 'Ÿ',
    };

    /// <summary>Octets → texte. Windows-1252 écrit à la main (aucun fournisseur de pages de code, aucune exception).</summary>
    public static string Decode(ReadOnlySpan<byte> raw, bool utf8)
    {
        if (utf8) return Encoding.UTF8.GetString(raw);
        var chars = new char[raw.Length];
        for (int i = 0; i < raw.Length; i++)
        {
            byte b = raw[i];
            chars[i] = b is >= 0x80 and <= 0x9F ? Cp1252High[b - 0x80] : (char)b;
        }
        return new string(chars);
    }

    private static bool Invisible(char c) =>
        char.IsControl(c) || c is (>= '​' and <= '‏') or (>= '‪' and <= '‮') or (>= '⁠' and <= '⁤') or (>= '⁦' and <= '⁯') or '﻿' or '؜';

    /// <summary>Contrôles, bidirectionnel et largeur nulle retirés, forme NFC.</summary>
    public static string Clean(string s)
    {
        if (s.Length == 0) return s;
        var sb = new StringBuilder(s.Length);
        foreach (var c in s)
            if (!Invisible(c)) sb.Append(c);
        return ExchangeText.Nfc(sb.ToString());
    }

    /// <summary>Texte d'un TEXT / ATTRIB : <c>\\</c>, <c>\U+XXXX</c>, <c>%%x</c> ; une barre oblique inverse isolée est conservée.</summary>
    public static string Plain(string raw) => Clean(Translate(raw, false, null));

    /// <summary>Paragraphes d'un MTEXT (<c>\P</c>), mise en forme retirée ; paragraphes vides conservés (interligne).</summary>
    public static List<string> MText(string raw)
    {
        var paragraphs = new List<string>();
        Translate(raw, true, paragraphs);
        for (int i = 0; i < paragraphs.Count; i++) paragraphs[i] = Clean(paragraphs[i]);
        return paragraphs;
    }

    private static string Translate(string raw, bool mtext, List<string>? paragraphs)
    {
        var sb = new StringBuilder(raw.Length);
        int n = raw.Length;
        for (int i = 0; i < n;)
        {
            char c = raw[i];
            if (c == '%' && i + 1 < n && raw[i + 1] == '%')
            {
                if (i + 2 >= n) { sb.Append('%'); i++; continue; }
                char k = raw[i + 2];
                switch (k)
                {
                    case 'c' or 'C': sb.Append('Ø'); i += 3; continue;
                    case 'd' or 'D': sb.Append('°'); i += 3; continue;
                    case 'p' or 'P': sb.Append('±'); i += 3; continue;
                    case '%': sb.Append('%'); i += 3; continue;
                    case 'u' or 'U' or 'o' or 'O' or 'k' or 'K': i += 3; continue;
                    default: sb.Append('%'); i++; continue;
                }
            }
            if (c == '\\' && i + 1 < n)
            {
                char d = raw[i + 1];
                if (d == '\\') { sb.Append('\\'); i += 2; continue; }
                if (d == 'U' && i + 6 < n && raw[i + 2] == '+' && TryHex4(raw, i + 3, out int cp))
                {
                    sb.Append(cp is >= 0xD800 and <= 0xDFFF ? '�' : (char)cp);
                    i += 7;
                    continue;
                }
                if (!mtext) { sb.Append('\\'); i++; continue; }
                switch (d)
                {
                    case 'P': paragraphs!.Add(sb.ToString()); sb.Clear(); i += 2; continue;
                    case '{' or '}': sb.Append(d); i += 2; continue;
                    case '~': sb.Append(' '); i += 2; continue;
                    case 'L' or 'l' or 'O' or 'o' or 'K' or 'k' or 'N': i += 2; continue;
                    case 'S':
                        {
                            int end = raw.IndexOf(';', i + 2);
                            if (end < 0) { i += 2; continue; }
                            sb.Append(raw[(i + 2)..end].Replace('^', '/').Replace('#', '/'));
                            i = end + 1;
                            continue;
                        }
                    case 'f' or 'F' or 'H' or 'h' or 'C' or 'c' or 'T' or 't' or 'Q' or 'q' or 'W' or 'w' or 'A' or 'a' or 'p' or 'X' or 'x' or 'M' or 'm':
                        {
                            int end = raw.IndexOf(';', i + 2);
                            i = end < 0 ? i + 2 : end + 1;
                            continue;
                        }
                    default: sb.Append(d); i += 2; continue;
                }
            }
            if (mtext && c is '{' or '}') { i++; continue; }
            sb.Append(c);
            i++;
        }
        if (paragraphs == null) return sb.ToString();
        paragraphs.Add(sb.ToString());
        return "";
    }

    private static bool TryHex4(string s, int at, out int value)
    {
        value = 0;
        if (at + 4 > s.Length) return false;
        for (int k = 0; k < 4; k++)
        {
            char h = s[at + k];
            int v = h is >= '0' and <= '9' ? h - '0' : h is >= 'A' and <= 'F' ? h - 'A' + 10 : h is >= 'a' and <= 'f' ? h - 'a' + 10 : -1;
            if (v < 0) return false;
            value = (value * 16) + v;
        }
        return true;
    }

    /// <summary>Nom (de calque) : texte nettoyé, rogné, au plus <paramref name="max"/> unités sans couper une paire de substituts.</summary>
    public static string Name(string s, int max)
    {
        var t = Clean(s).Trim();
        if (t.Length > max) t = t[..max];
        if (t.Length > 0 && char.IsHighSurrogate(t[^1])) t = t[..^1];
        return t.Trim();
    }

    public static string Invariant(double v) => v.ToString("0.######", CultureInfo.InvariantCulture);
}
