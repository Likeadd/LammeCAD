using System.Text.Json;
using System.Text.RegularExpressions;

namespace LammeCAD.Domain.Articles;

/// <summary>
/// Table de correspondance classe ETIM (« EC000000 ») → famille LammeCAD, fichier <c>lammecad-etim-mapping/1</c>.
/// <see cref="Status"/> vaut « À VALIDER » tant qu'un électricien/BE ne l'a pas relue ; les classes ne sont jamais devinées
/// (classe absente de la table = famille non déterminée).
/// </summary>
public sealed record EtimMapping(string Status, string Source, IReadOnlyDictionary<string, string> Classes)
{
    public const string FormatName = "lammecad-etim-mapping/1";
    public const int MaxInputLength = 4 * 1024 * 1024, MaxClasses = 20_000;

    private static readonly Regex ClassCode = new(@"EC\d{6}", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    public static EtimMapping Empty { get; } = new(ArticleKeys.ToValidate, "", new Dictionary<string, string>());

    /// <summary>Code de classe ETIM contenu dans <paramref name="text"/> (« EC000042 », majuscules), sinon nul.</summary>
    public static string? ExtractClass(string? text)
    {
        if (string.IsNullOrEmpty(text) || text.Length > 200) return null;
        var m = ClassCode.Match(text);
        return m.Success ? m.Value.ToUpperInvariant() : null;
    }

    /// <summary>Famille LammeCAD de la classe, nul si la classe est absente de la table.</summary>
    public string? FamilyOf(string? etimClass) =>
        ExtractClass(etimClass) is { } c && Classes.TryGetValue(c, out var f) ? f : null;

    /// <summary>Lit une table. Entrée non fiable : toute violation → <see cref="JsonException"/> nommant l'élément.</summary>
    public static EtimMapping Parse(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        if (json.Length > MaxInputLength) throw new JsonException($"taille du fichier > {MaxInputLength} caractères");
        StrictJson.CheckUniqueKeys(json, 4, MaxClasses + 8);
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 4, CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) throw new JsonException("objet attendu à la racine");
            string Str(string name, bool required)
            {
                if (!root.TryGetProperty(name, out var v))
                    return required ? throw new JsonException($"propriété « {name} » absente") : "";
                if (v.ValueKind != JsonValueKind.String) throw new JsonException($"« {name} » : texte attendu");
                return v.GetString()!;
            }
            var format = Str("format", true);
            if (format != FormatName) throw new JsonException($"format inconnu : {format}");
            var status = Str("status", true);
            var source = Str("source", false);
            if (source.Length > 500 || CatalogText.HasControl(source)) throw new JsonException("« source » invalide");
            if (!root.TryGetProperty("classes", out var cls) || cls.ValueKind != JsonValueKind.Object) throw new JsonException("« classes » : objet attendu");
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var p in cls.EnumerateObject())
            {
                if (map.Count >= MaxClasses) throw new JsonException($"plus de {MaxClasses} classes");
                var m = ClassCode.Match(p.Name);
                if (!m.Success || p.Name.Length != 8) throw new JsonException($"classe ETIM invalide : « {p.Name} » (attendu EC suivi de 6 chiffres)");
                if (p.Value.ValueKind != JsonValueKind.String) throw new JsonException($"classe {p.Name} : famille attendue (texte)");
                var fam = p.Value.GetString()!.Trim();
                if (fam.Length == 0 || fam.Length > ArticleValidator.MaxText || CatalogText.HasControl(fam)) throw new JsonException($"classe {p.Name} : famille invalide");
                if (!map.TryAdd(p.Name.ToUpperInvariant(), fam)) throw new JsonException($"classe en double : {p.Name}");
            }
            return new EtimMapping(status, source, map);
        }
        catch (InvalidOperationException e)
        {
            throw new JsonException($"contenu JSON invalide : {e.Message}", e);
        }
    }
}
