namespace LammeCAD.Domain.Reports;

/// <summary>
/// Neutralisation des cellules texte avant export tableur/CSV (injection de formules, CWE-1236). Fonction pure, appelée par tout
/// exporteur de <see cref="ReportTable"/> (Infrastructure) pour chaque cellule, en-tête, titre, repère ou attribut écrit en texte.
/// Règle : un texte dont le premier caractère non blanc est <c>= + - @</c> (ou leur forme pleine chasse), ou qui commence par
/// une tabulation ou un retour chariot, reçoit le préfixe « ' » ; un nombre (<see cref="ReportValue.Number"/>) est écrit comme
/// nombre et n'est pas modifié. Le texte n'est jamais tronqué ni autrement altéré.
/// </summary>
public static class SpreadsheetText
{
    public const char Prefix = '\'';

    /// <summary>Vrai si <paramref name="text"/> serait interprété comme une formule par un tableur.</summary>
    public static bool IsDangerous(string? text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        if (text[0] is '\t' or '\r') return true;
        foreach (var c in text)
        {
            if (c is ' ' or ' ' or '\n') continue;
            return c is '=' or '+' or '-' or '@' or '＝' or '＋' or '－' or '＠' or '\t' or '\r';
        }
        return false;
    }

    /// <summary>
    /// Vrai si le texte doit recevoir le préfixe : dangereux, ou commençant lui-même par « ' » (sans quoi <see cref="Restore"/> ne
    /// pourrait pas distinguer « 'abc » d'un « abc » préfixé). Amendement d'ADR-0007 § 13 h (ADR-0012 § 10).
    /// </summary>
    public static bool NeedsPrefix(string? text) => IsDangerous(text) || (text is { Length: > 0 } && text[0] == Prefix);

    /// <summary>Texte sûr pour une cellule texte : préfixe « ' » si <see cref="NeedsPrefix"/>, sinon inchangé (nul → « »).</summary>
    public static string Neutralize(string? text) => NeedsPrefix(text) ? Prefix + text : text ?? "";

    /// <summary>Inverse exact de <see cref="Neutralize(string?)"/> : <c>Restore(Neutralize(x)) = x</c> pour toute chaîne.</summary>
    public static string Restore(string? text) => text is { Length: > 1 } && text[0] == Prefix && NeedsPrefix(text[1..]) ? text[1..] : text ?? "";

    /// <summary>Cellule de rapport : un nombre garde son texte (écrit comme nombre par l'exporteur) ; un texte est neutralisé.</summary>
    public static string Neutralize(ReportValue value) => value.Number != null ? value.Text : Neutralize(value.Text);
}
