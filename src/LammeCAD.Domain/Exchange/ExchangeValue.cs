using System.Globalization;
using System.Text.RegularExpressions;
using LammeCAD.Domain.Reports;

namespace LammeCAD.Domain.Exchange;

/// <summary>
/// Résultat d'analyse d'une cellule. <see cref="Blank"/> : cellule vide (champ inchangé / valeur par défaut) ; sinon la valeur est
/// valide si aucun message n'est une <see cref="ImportSeverity.Error"/> (<see cref="Ok"/>). Les messages portent la colonne
/// (en-tête canonique) ; la ligne est ajoutée par le planificateur.
/// </summary>
public readonly record struct ParseResult<T>(T? Value, bool Blank, ValueList<ImportMessage> Messages)
{
    public bool Ok => !Messages.Any(m => m.Severity == ImportSeverity.Error);
}

/// <summary>Analyse de valeurs de cellules (règles § 2.3 de la spec P10). Fonctions pures, culture invariante.</summary>
public static partial class ExchangeValue
{
    private static ValueList<ImportMessage> One(ExchangeColumn c, ImportSeverity s, string code, string text) =>
        ValueList.Of(new ImportMessage(0, c.Header, s, code, text));

    private static ParseResult<T> Fail<T>(ExchangeColumn c, string code, string text) => new(default, false, One(c, ImportSeverity.Error, code, text));

    private static bool Forbidden(char ch) =>
        char.IsControl(ch) || ch is >= '‪' and <= '‮' or >= '⁦' and <= '⁩' or >= '​' and <= '‏' or '﻿';

    /// <summary>Texte : NFC, rogné ; contrôles, bidi et largeur nulle refusés ; longueur bornée ; texte d'apparence formule signalé (stocké tel quel).</summary>
    public static ParseResult<string> Text(string? cell, ExchangeColumn c)
    {
        ArgumentNullException.ThrowIfNull(c);
        var raw = (cell ?? "").Trim();
        if (raw.Length == 0) return new("", true, ValueList<ImportMessage>.Empty);
        foreach (var ch in raw)
            if (Forbidden(ch)) return Fail<string>(c, "value.control-char", $"caractère interdit (U+{(int)ch:X4}) dans « {c.Header} »");
        var nfc = ExchangeText.Nfc(raw);
        var msgs = new List<ImportMessage>();
        if (!string.Equals(nfc, raw, StringComparison.Ordinal))
            msgs.Add(new ImportMessage(0, c.Header, ImportSeverity.Info, "value.normalized", "texte normalisé (Unicode NFC)"));
        if (c.MaxLength > 0 && nfc.Length > c.MaxLength) return Fail<string>(c, "value.too-long", $"« {c.Header} » : plus de {c.MaxLength} caractères");
        if (Reports.SpreadsheetText.IsDangerous(nfc))
            msgs.Add(new ImportMessage(0, c.Header, ImportSeverity.Warning, "value.formula-like", "importé comme texte, jamais évalué"));
        return new(nfc, false, msgs.ToValueList());
    }

    [GeneratedRegex(@"^-?[0-9]+([.,][0-9]+)?$", RegexOptions.CultureInvariant)]
    private static partial Regex NumberGrammar();

    /// <summary>Nombre : grammaire stricte, conversion exacte en <see cref="decimal"/>, arrondi à 3 décimales (sauf entier et argent), bornes de la colonne.</summary>
    public static ParseResult<decimal> Number(string? cell, ExchangeColumn c)
    {
        ArgumentNullException.ThrowIfNull(c);
        var t = (cell ?? "").Trim();
        if (t.Length == 0) return new(0m, true, ValueList<ImportMessage>.Empty);
        if (!NumberGrammar().IsMatch(t) || !decimal.TryParse(t.Replace(',', '.'), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var v))
            return Fail<decimal>(c, "value.number", $"« {c.Header} » : nombre invalide « {Shorten(t)} » (chiffres et un séparateur décimal « . » ou « , » ; ni milliers, ni exposant)");
        var msgs = new List<ImportMessage>();
        switch (c.Kind)
        {
            case ExchangeValueKind.Integer:
                if (v != decimal.Truncate(v)) return Fail<decimal>(c, "value.number", $"« {c.Header} » : entier attendu, reçu « {Shorten(t)} »");
                v = decimal.Truncate(v);
                break;
            case ExchangeValueKind.Money6:
                if (Decimals(v) > 6) return Fail<decimal>(c, "value.number", $"« {c.Header} » : 6 décimales au plus (l'argent n'est jamais arrondi)");
                v = Strip(v);
                break;
            default:
                var r = Math.Round(v, 3, MidpointRounding.AwayFromZero);
                if (r != v) msgs.Add(new ImportMessage(0, c.Header, ImportSeverity.Warning, "value.rounded", $"{Fr(v)} → {Fr(r)}"));
                v = Strip(r);
                break;
        }
        if ((c.Min is { } lo && v < StableDecimal.From(lo)) || (c.Max is { } hi && v > StableDecimal.From(hi)))
            return Fail<decimal>(c, "value.range", $"« {c.Header} » : {Fr(v)} hors de [{(c.Min is { } a ? Fr(StableDecimal.From(a)) : "-∞")} ; {(c.Max is { } b ? Fr(StableDecimal.From(b)) : "+∞")}]");
        return new(v, false, msgs.ToValueList());
    }

    /// <summary>Booléen : oui/non, vrai/faux, yes/no, true/false, 1/0, x (= oui).</summary>
    public static ParseResult<bool> Bool(string? cell)
    {
        var t = ExchangeText.Fold(cell);
        if (t.Length == 0) return new(false, true, ValueList<ImportMessage>.Empty);
        switch (t)
        {
            case "oui" or "vrai" or "yes" or "true" or "1" or "x": return new(true, false, ValueList<ImportMessage>.Empty);
            case "non" or "faux" or "no" or "false" or "0": return new(false, false, ValueList<ImportMessage>.Empty);
        }
        return new(false, false, ValueList.Of(new ImportMessage(0, "", ImportSeverity.Error, "value.bool", $"booléen invalide « {Shorten((cell ?? "").Trim())} » (oui/non, vrai/faux, 1/0, x)")));
    }

    /// <summary>Énumération : libellé français plié ou nom de la valeur (casse ignorée) ; jamais un entier.</summary>
    public static ParseResult<T> Enum<T>(string? cell) where T : struct, Enum
    {
        var t = ExchangeText.Fold(cell);
        if (t.Length == 0) return new(default, true, ValueList<ImportMessage>.Empty);
        foreach (var v in System.Enum.GetValues<T>())
            if (t == ExchangeText.Fold(v.ToString()) || t == ExchangeText.Fold(ExchangeLabels.Of(v)))
                return new(v, false, ValueList<ImportMessage>.Empty);
        return new(default, false, ValueList.Of(new ImportMessage(0, "", ImportSeverity.Error, "value.enum",
            $"valeur inconnue « {Shorten((cell ?? "").Trim())} » ({string.Join(", ", System.Enum.GetValues<T>().Select(ExchangeLabels.Of))})")));
    }

    private static string Shorten(string s) => s.Length <= 40 ? s : s[..39] + "…";

    private static int Decimals(decimal v) => (decimal.GetBits(Strip(v))[3] >> 16) & 0xFF;

    /// <summary>Retire les zéros de fin (échelle minimale).</summary>
    internal static decimal Strip(decimal v) => v == 0 ? 0m : v / 1.0000000000000000000000000000m;

    /// <summary>Nombre à la française pour les messages (« 12,346 »).</summary>
    internal static string Fr(decimal v) => Strip(v).ToString("0.######", CultureInfo.GetCultureInfo("fr-FR"));
}

/// <summary>Libellés français des énumérations d'échange (export) ; l'import accepte aussi le nom de la valeur.</summary>
public static class ExchangeLabels
{
    public static string Of<T>(T v) where T : struct, Enum => v switch
    {
        Entities.TerminalKind k => k switch
        {
            Entities.TerminalKind.Feedthrough => "traversante", Entities.TerminalKind.Protective => "protection", Entities.TerminalKind.Neutral => "neutre",
            Entities.TerminalKind.Fuse => "fusible", Entities.TerminalKind.Disconnect => "sectionnable", Entities.TerminalKind.Diode => "diode",
            Entities.TerminalKind.Sensor => "capteur", _ => "autre",
        },
        Articles.ArticleUnit u => u == Articles.ArticleUnit.Piece ? "pièce" : "mètre",
        _ => v.ToString(),
    };
}
