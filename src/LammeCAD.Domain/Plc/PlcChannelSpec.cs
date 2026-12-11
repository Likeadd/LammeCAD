using System.Globalization;
using System.Text.RegularExpressions;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;

namespace LammeCAD.Domain.Plc;

/// <summary>
/// Description texte des voies d'une carte : « DI16 », « DI8 DO8 », « AI4 AO2 » (types DI, DO, AI, AO, casse indifférente,
/// séparateurs libres). Sert à saisir une carte par sa référence sans modèle préalable.
/// </summary>
public static partial class PlcChannelSpec
{
    public const int MaxChannels = PlcTemplateJson.MaxChannels;

    [GeneratedRegex(@"^(DI|DO|AI|AO)\s*(\d{1,4})$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Part();

    /// <summary>Blocs décrits par le texte (vide = aucune voie, carte d'alimentation ou de communication) ; texte invalide : erreur, blocs vides.</summary>
    public static ValueList<IoBlock> Parse(string? text, out string? error)
    {
        error = null;
        var blocks = new List<IoBlock>();
        foreach (var raw in (text ?? "").Split(new[] { ' ', ',', ';', '+', '/' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var m = Part().Match(raw.Trim());
            if (!m.Success) { error = $"voies « {raw} » : attendu DI16, DO8, AI4 ou AO2"; return default; }
            int n = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
            if (n < 1) { error = $"voies « {raw} » : nombre nul"; return default; }
            blocks.Add(new IoBlock(Enum.Parse<IoType>(m.Groups[1].Value, ignoreCase: true), n));
        }
        if (blocks.Sum(b => (long)b.Count) > MaxChannels) { error = $"plus de {MaxChannels} voies"; return default; }
        return blocks.ToValueList();
    }

    public static string Format(IEnumerable<IoBlock> blocks) =>
        string.Join(" ", blocks.Select(b => string.Create(CultureInfo.InvariantCulture, $"{b.Type}{b.Count}")));

    [GeneratedRegex(@"(\d{1,4})\s*(entr[ée]es?|sorties?)\s+(tor|logiques?|num[ée]riques?|analogiques?|ana)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Designation();

    /// <summary>
    /// Voies déduites d'un article : caractéristiques « Entrées TOR », « Sorties TOR », « Entrées analogiques », « Sorties analogiques »,
    /// sinon désignation (« 16 entrées TOR »). Rien de deviné : total « 16E/S » sans répartition = inconnu (vide).
    /// </summary>
    public static ValueList<IoBlock> FromArticle(Article? article)
    {
        if (article == null) return default;
        var blocks = new List<IoBlock>();
        foreach (var (k, v) in article.Characteristics)
            if (TypeOf(CatalogText.Fold(k).ToLowerInvariant()) is { } t && int.TryParse(v.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n is > 0 and <= MaxChannels)
                blocks.Add(new IoBlock(t, n));
        if (blocks.Count == 0)
            foreach (Match m in Designation().Matches(article.Designation))
                if (TypeOf(CatalogText.Fold(m.Groups[2].Value + " " + m.Groups[3].Value).ToLowerInvariant()) is { } t && int.TryParse(m.Groups[1].Value, CultureInfo.InvariantCulture, out var n) && n is > 0 and <= MaxChannels)
                    blocks.Add(new IoBlock(t, n));
        return blocks.OrderBy(b => b.Type).ToValueList();
    }

    private static IoType? TypeOf(string folded)
    {
        bool input = folded.StartsWith("entree", StringComparison.Ordinal), output = folded.StartsWith("sortie", StringComparison.Ordinal);
        if (!input && !output) return null;
        bool analog = folded.Contains("analog", StringComparison.Ordinal) || folded.EndsWith(" ana", StringComparison.Ordinal);
        bool digital = folded.Contains("tor", StringComparison.Ordinal) || folded.Contains("logique", StringComparison.Ordinal) || folded.Contains("numerique", StringComparison.Ordinal);
        if (analog) return input ? IoType.AI : IoType.AO;
        if (digital) return input ? IoType.DI : IoType.DO;
        return null;
    }
}
