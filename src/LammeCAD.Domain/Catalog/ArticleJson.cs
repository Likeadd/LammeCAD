using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LammeCAD.Domain.Articles;

/// <summary>Fichier d'articles <c>lammecad-articles/1</c> (échange / import vers un <c>.vlib</c>). <see cref="Currency"/> : devise des prix.</summary>
public sealed record ArticleFile
{
    public const string FormatName = "lammecad-articles/1";

    [JsonRequired]
    public string Format { get; init; } = FormatName;
    public string Currency { get; init; } = "";
    public ValueList<Article> Articles { get; init; }
}

/// <summary>Lecture/écriture <c>lammecad-articles/1</c>. Entrée non fiable : toute violation → <see cref="JsonException"/> nommant l'élément.</summary>
public static class ArticleJson
{
    /// <summary>Taille maximale du texte (caractères), vérifiée avant toute lecture.</summary>
    public const int MaxInputLength = 32 * 1024 * 1024;
    public const int MaxArticles = 200_000, MaxDepth = 16;

    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        MaxDepth = MaxDepth,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        NumberHandling = JsonNumberHandling.Strict,
        Converters = { new StrictEnumConverter() },
    };

    public static ArticleFile Parse(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        if (json.Length > MaxInputLength) throw new JsonException($"taille du fichier > {MaxInputLength} caractères");
        StrictJson.CheckUniqueKeys(json, MaxDepth, MaxArticles);
        var f = StrictJson.Deserialize<ArticleFile>(json, Options) ?? throw new JsonException("fichier vide");
        if (f.Format != ArticleFile.FormatName) throw new JsonException($"format inconnu : {f.Format}");
        if (f.Currency == null || f.Currency.Length > 8 || !f.Currency.All(char.IsAsciiLetterUpper))
            throw new JsonException($"devise invalide (0 à 8 lettres majuscules) : {f.Currency}");
        if (f.Articles.Count > MaxArticles) throw new JsonException($"plus de {MaxArticles} articles");
        var keys = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < f.Articles.Count; i++)
        {
            var a = f.Articles[i] ?? throw new JsonException($"article {i + 1} nul");
            if (ArticleValidator.Error(a) is { } e) throw new JsonException($"article {i + 1} ({a.Reference}) : {e}");
            if (!keys.Add(a.Key)) throw new JsonException($"article {i + 1} : référence en double « {a.Reference} » (clé pliée {a.Key})");
        }
        return f;
    }

    /// <summary>Articles triés par clé ; champs nuls omis. <c>Parse(Write(f))</c> ≡ f trié.</summary>
    public static string Write(ArticleFile file)
    {
        ArgumentNullException.ThrowIfNull(file);
        return JsonSerializer.Serialize(file with { Articles = file.Articles.OrderBy(a => a.Key, StringComparer.Ordinal).ToValueList() }, Options);
    }
}

/// <summary>Contrôles structurels d'un JSON non fiable, avant désérialisation. Seule exception levée : <see cref="JsonException"/>.</summary>
internal static class StrictJson
{
    /// <summary>
    /// Propriétés uniques (casse ignorée, comme la lecture) dans chaque objet ; profondeur ≤ <paramref name="maxDepth"/> ;
    /// tableaux directement sous la racine ≤ <paramref name="maxRootArrayItems"/> éléments (rejet dès l'élément en trop).
    /// </summary>
    public static void CheckUniqueKeys(string json, int maxDepth, int maxRootArrayItems = int.MaxValue) =>
        CheckUniqueKeys(Encoding.UTF8.GetBytes(json), maxDepth, maxRootArrayItems, ignoreCase: true);

    /// <summary>Même contrôle sur du JSON UTF-8 (sans copie en texte).</summary>
    public static void CheckUniqueKeys(byte[] utf8, int maxDepth, int maxRootArrayItems = int.MaxValue, bool ignoreCase = true)
    {
        try
        {
            var r = new Utf8JsonReader(utf8, new JsonReaderOptions
            {
                CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true, MaxDepth = maxDepth,
            });
            var stack = new List<(HashSet<string>? Keys, int Items)>();
            while (r.Read())
            {
                var t = r.TokenType;
                if (t is not (JsonTokenType.EndObject or JsonTokenType.EndArray or JsonTokenType.PropertyName) && stack.Count > 0 && stack[^1].Keys == null)
                {
                    var top = stack[^1] = (null, stack[^1].Items + 1);
                    if (stack.Count == 2 && top.Items > maxRootArrayItems) throw new JsonException($"plus de {maxRootArrayItems} éléments dans un tableau");
                }
                switch (t)
                {
                    case JsonTokenType.StartObject: stack.Add((new HashSet<string>(ignoreCase ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal), 0)); break;
                    case JsonTokenType.StartArray: stack.Add((null, 0)); break;
                    case JsonTokenType.EndObject or JsonTokenType.EndArray: stack.RemoveAt(stack.Count - 1); break;
                    case JsonTokenType.PropertyName:
                        var name = r.GetString()!;
                        if (stack[^1].Keys is { } keys && !keys.Add(name)) throw new JsonException($"propriété en double : « {name} »");
                        break;
                }
            }
        }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException or FormatException)
        {
            throw new JsonException($"texte JSON invalide : {e.Message}", e);
        }
    }

    /// <summary>Désérialisation dont toute erreur de contenu devient <see cref="JsonException"/>.</summary>
    public static T? Deserialize<T>(string json, JsonSerializerOptions options)
    {
        try { return JsonSerializer.Deserialize<T>(json, options); }
        catch (Exception e) when (e is InvalidOperationException or NotSupportedException or ArgumentException or FormatException or OverflowException)
        {
            throw new JsonException($"contenu JSON invalide : {e.Message}", e);
        }
    }
}

/// <summary>
/// Énumération lue uniquement depuis un nom exact (casse ignorée) : ni entier, ni liste « A, B » (que
/// <see cref="JsonStringEnumConverter"/> accepterait comme combinaison). Écrite par son nom.
/// </summary>
internal sealed class StrictEnumConverter : JsonConverterFactory
{
    public override bool CanConvert(Type typeToConvert) => typeToConvert.IsEnum;

    public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options) =>
        (JsonConverter)Activator.CreateInstance(typeof(Converter<>).MakeGenericType(typeToConvert))!;

    private sealed class Converter<T> : JsonConverter<T> where T : struct, Enum
    {
        public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType != JsonTokenType.String) throw new JsonException($"{typeof(T).Name} : nom attendu (texte)");
            var s = reader.GetString();
            var name = Enum.GetNames<T>().FirstOrDefault(n => string.Equals(n, s, StringComparison.OrdinalIgnoreCase));
            return name != null ? Enum.Parse<T>(name) : throw new JsonException($"{typeof(T).Name} : valeur inconnue « {s} »");
        }

        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) => writer.WriteStringValue(value.ToString());
    }
}
