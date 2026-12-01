using System.Text.RegularExpressions;

namespace LammeCAD.Domain.Articles;

/// <summary>Classe du modèle ETIM importé par l'utilisateur : code « EC000000 » et libellé tels que lus dans SON fichier (jamais fournis par LammeCAD).</summary>
public sealed record EtimClassInfo(string Code, string Label);

/// <summary>
/// Modèle ETIM (classes seulement) importé depuis un fichier que l'utilisateur a téléchargé lui-même auprès d'ETIM International ; LammeCAD n'en livre
/// aucune donnée. <see cref="Source"/> = nom de fichier (sans chemin). Stocké dans la bibliothèque <c>.vlib</c>, jamais dans le projet.
/// </summary>
public sealed record EtimModel(string Source, IReadOnlyDictionary<string, EtimClassInfo> Classes)
{
    public const int MaxClasses = 50_000, MaxLabel = 500;

    private static readonly Regex ExactCode = new(@"^EC\d{6}$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    public static EtimModel Empty { get; } = new("", new Dictionary<string, EtimClassInfo>());

    public bool IsEmpty => Classes.Count == 0;

    /// <summary>Code normalisé (« ec000042 » → « EC000042 ») si <paramref name="text"/> est EXACTEMENT un code de classe (EC + 6 chiffres), sinon nul.</summary>
    public static string? NormalizeCode(string? text)
    {
        var t = text?.Trim();
        return t is { Length: 8 } && ExactCode.IsMatch(t) ? t.ToUpperInvariant() : null;
    }

    /// <summary>Motif de refus d'un libellé (vide, trop long, contrôle), nul s'il est valide.</summary>
    public static string? LabelError(string? label) =>
        string.IsNullOrWhiteSpace(label) ? "libellé vide"
        : label.Length > MaxLabel ? $"libellé > {MaxLabel} caractères"
        : label.Any(char.IsControl) ? "caractère de contrôle dans le libellé"
        : null;

    public EtimClassInfo? Find(string? code) => NormalizeCode(code) is { } c && Classes.TryGetValue(c, out var i) ? i : null;

    /// <summary>« EC000042 — libellé » si la classe est connue du modèle, sinon le code seul ; vide si <paramref name="code"/> est vide.</summary>
    public string Describe(string? code)
    {
        if (string.IsNullOrWhiteSpace(code)) return "";
        return Find(code) is { } i ? i.Code + " — " + i.Label : code.Trim();
    }
}
