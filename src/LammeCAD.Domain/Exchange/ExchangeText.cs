using System.Globalization;
using System.Text;

namespace LammeCAD.Domain.Exchange;

/// <summary>Pliage et normalisation de textes d'échange (en-têtes, énumérations, booléens). Fonctions pures.</summary>
public static class ExchangeText
{
    /// <summary>
    /// Pliage d'en-tête : décomposition Unicode, accents retirés, minuscules invariantes, espaces et <c>_ - . :</c> retirés
    /// (règle de <c>TabularData.Fold</c> P5, déplacée dans le Domaine). Jamais d'exception (substituts isolés remplacés).
    /// </summary>
    public static string Fold(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var d = Articles.CatalogText.WellFormed(s).Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(d.Length);
        foreach (var ch in d)
        {
            var cat = CharUnicodeInfo.GetUnicodeCategory(ch);
            if (cat is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark or UnicodeCategory.Format) continue;
            if (char.IsWhiteSpace(ch) || ch is '_' or '-' or '.' or ':') continue;
            sb.Append(char.ToLowerInvariant(ch));
        }
        return sb.ToString();
    }

    /// <summary>Texte en forme NFC (substituts isolés remplacés par U+FFFD).</summary>
    public static string Nfc(string s) => Articles.CatalogText.WellFormed(s).Normalize(NormalizationForm.FormC);
}
