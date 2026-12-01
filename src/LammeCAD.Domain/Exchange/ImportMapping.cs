using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using LammeCAD.Domain.Articles;

namespace LammeCAD.Domain.Exchange;

/// <summary>Profil de correspondance de colonnes (<c>lammecad.import-mapping/1</c>) : en-tête du fichier → champ du schéma d'échange.</summary>
public sealed record ImportMapping(string Name, ExchangeKind Kind, ValueMap Columns)
{
    /// <summary>
    /// Correspondance appliquée à <paramref name="table"/> : clés = en-têtes du fichier pliés (<see cref="ExchangeText.Fold"/>). Une correspondance
    /// <paramref name="manual"/> (saisie par l'utilisateur) n'est JAMAIS écrasée par le profil. Les en-têtes du profil absents du fichier sont listés.
    /// </summary>
    public MappingApplication Apply(TabularTable table, ValueMap manual = default)
    {
        ArgumentNullException.ThrowIfNull(table);
        var present = table.Header.Select(h => ExchangeText.Fold(h)).Where(h => h.Length > 0).ToHashSet(StringComparer.Ordinal);
        var result = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var kv in manual) result[kv.Key] = kv.Value;
        var missing = new List<string>();
        foreach (var (header, field) in Columns)
        {
            var key = ExchangeText.Fold(header);
            if (!present.Contains(key)) { missing.Add(header); continue; }
            result.TryAdd(key, field);
        }
        return new MappingApplication(new ValueMap(result), missing.Order(StringComparer.Ordinal).ToValueList());
    }
}

/// <summary><see cref="Overrides"/> = valeur de <see cref="ImportOptions.ColumnOverrides"/> ; <see cref="MissingHeaders"/> = en-têtes du profil absents du fichier (ignorés, à signaler).</summary>
public sealed record MappingApplication(ValueMap Overrides, ValueList<string> MissingHeaders);

/// <summary>Lecture / écriture d'un profil. Entrée non fiable : taille, profondeur, nombre d'entrées, unicité, champs validés un à un ; aucune exception hors résultat.</summary>
public static class ImportMappingCodec
{
    public const int MaxBytes = 64 * 1024, MaxDepth = 8, MaxColumns = 256, MaxName = 64, MaxHeader = 4096;
    public const string FormatName = "lammecad.import-mapping";
    public const int Version = 1;

    private static readonly string[] Reserved = ["CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"];

    /// <summary>Motif de refus d'un nom de profil (1 à 64 caractères, sans <c>&lt;&gt;:"/\|?*</c> ni contrôle, sans espace ou point en bout, pas de nom réservé Windows), nul si valide.</summary>
    public static string? CheckName(string? name)
    {
        if (string.IsNullOrEmpty(name)) return "nom de profil vide";
        if (name.Length > MaxName) return $"nom de profil de plus de {MaxName} caractères";
        if (name.Any(c => char.IsControl(c) || "<>:\"/\\|?*".Contains(c))) return "nom de profil : caractère interdit (contrôle ou <>:\"/\\|?*)";
        if (name[0] == ' ' || name[^1] is ' ' or '.') return "nom de profil : espace ou point en début/fin interdit";
        if (!ReferenceEquals(Articles.CatalogText.WellFormed(name), name)) return "nom de profil : texte Unicode invalide";
        var stem = name.Split('.')[0].Trim().ToUpperInvariant();
        if (Reserved.Contains(stem)) return $"nom de profil réservé : {name}";
        return null;
    }

    public static Result<ImportMapping, string> TryDecode(ReadOnlySpan<byte> json)
    {
        if (json.Length > MaxBytes) return Result<ImportMapping, string>.Fail($"profil de plus de {MaxBytes / 1024} Kio refusé");
        var bytes = json.ToArray();
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF) bytes = bytes[3..];
        try
        {
            StrictJson.CheckUniqueKeys(bytes, MaxDepth, ignoreCase: false);
            using var doc = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = MaxDepth, CommentHandling = JsonCommentHandling.Disallow, AllowTrailingCommas = false });
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return Fail("le profil doit être un objet JSON");
            if (!root.TryGetProperty("format", out var f) || f.ValueKind != JsonValueKind.String || f.GetString() != FormatName) return Fail($"format inconnu (« {FormatName} » attendu)");
            if (!root.TryGetProperty("version", out var v) || v.ValueKind != JsonValueKind.Number || !v.TryGetInt32(out var ver)) return Fail("version absente ou illisible");
            if (ver > Version) return Fail($"profil de version {ver} : version plus récente que celle prise en charge ({Version}), mettez l'application à jour");
            if (ver < 1) return Fail($"version {ver} invalide");
            if (!root.TryGetProperty("name", out var n) || n.ValueKind != JsonValueKind.String) return Fail("nom absent");
            var name = n.GetString()!;
            if (CheckName(name) is { } ne) return Fail(ne);
            if (!root.TryGetProperty("kind", out var k) || k.ValueKind != JsonValueKind.String) return Fail("nature absente");
            if (KindOf(k.GetString()) is not { } kind) return Fail($"nature inconnue « {Cut(k.GetString())} »");
            if (!root.TryGetProperty("columns", out var cols) || cols.ValueKind != JsonValueKind.Object) return Fail("« columns » absent ou n'est pas un objet");
            var fields = ExchangeSchema.Columns(kind).Select(c => c.Field).ToHashSet(StringComparer.Ordinal);
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            var folded = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var p in cols.EnumerateObject())
            {
                if (map.Count >= MaxColumns) return Fail($"plus de {MaxColumns} colonnes");
                var header = p.Name;
                if (header.Length > MaxHeader) return Fail($"en-tête de plus de {MaxHeader} caractères");
                if (header.Any(char.IsControl)) return Fail("en-tête : caractère de contrôle");
                if (!ReferenceEquals(Articles.CatalogText.WellFormed(header), header)) return Fail("en-tête : texte Unicode invalide");
                var fold = ExchangeText.Fold(header);
                if (fold.Length == 0) return Fail("en-tête vide");
                if (p.Value.ValueKind != JsonValueKind.String) return Fail($"colonne « {Cut(header)} » : le champ doit être un texte");
                var field = p.Value.GetString()!;
                if (!fields.Contains(field)) return Fail($"colonne « {Cut(header)} » : champ inconnu « {Cut(field)} »");
                if (folded.TryGetValue(fold, out var other) && other != header) return Fail($"en-têtes « {Cut(other)} » et « {Cut(header)} » identiques après pliage");
                folded[fold] = header;
                map[header] = field;
            }
            return Result<ImportMapping, string>.Ok(new ImportMapping(name, kind, new ValueMap(map)));
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or ArgumentException or FormatException)
        {
            return Fail("profil illisible : " + e.Message);
        }

        static Result<ImportMapping, string> Fail(string m) => Result<ImportMapping, string>.Fail(m);
    }

    public static byte[] Encode(ImportMapping m)
    {
        ArgumentNullException.ThrowIfNull(m);
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            w.WriteStartObject();
            w.WriteString("format", FormatName);
            w.WriteNumber("version", Version);
            w.WriteString("name", m.Name);
            w.WriteString("kind", m.Kind.ToString().ToLowerInvariant());
            w.WriteStartObject("columns");
            foreach (var (h, f) in m.Columns) w.WriteString(h, f);
            w.WriteEndObject();
            w.WriteEndObject();
        }
        return ms.ToArray();
    }

    private static ExchangeKind? KindOf(string? s) => s?.ToLowerInvariant() switch
    {
        "components" => ExchangeKind.Components, "terminals" => ExchangeKind.Terminals, "cables" => ExchangeKind.Cables, "articles" => ExchangeKind.Articles, _ => null,
    };

    private static string Cut(string? s) => s == null ? "" : s.Length > 40 ? s[..40] + "…" : s;
}
