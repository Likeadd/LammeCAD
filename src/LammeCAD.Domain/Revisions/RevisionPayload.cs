using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;

namespace LammeCAD.Domain.Revisions;

/// <summary>
/// Charge utile canonique <c>lammecad-revision/1</c> : UTF-8 sans BOM de <c>{"format":"lammecad-revision/1","entities":[ … ]}</c>, entités
/// sérialisées par <see cref="DomainJson"/> et triées par Id. L'empreinte (SHA-256, hex minuscules) porte sur ces octets.
/// </summary>
public static class RevisionPayload
{
    public const string FormatName = "lammecad-revision/1";
    public const int MaxDepth = 64;

    private static readonly UTF8Encoding Utf8 = new(false);
    private static readonly Lazy<HashSet<string>> KnownKinds = new(() =>
        typeof(Entity).GetCustomAttributes<JsonDerivedTypeAttribute>().Select(a => a.TypeDiscriminator as string).Where(k => k != null).Select(k => k!).ToHashSet(StringComparer.Ordinal));

    public static byte[] Canonical(IEnumerable<Entity> entities)
    {
        ArgumentNullException.ThrowIfNull(entities);
        var list = new List<Entity>();
        var seen = new HashSet<EntityId>();
        foreach (var e in entities)
        {
            if (e == null) throw new ArgumentException("entité nulle", nameof(entities));
            if (!seen.Add(e.Id)) throw new ArgumentException($"identifiant d'entité en double : {e.Id}", nameof(entities));
            list.Add(e);
        }
        list.Sort((a, b) => a.Id.Value.CompareTo(b.Id.Value));
        var sb = new StringBuilder("{\"format\":\"").Append(FormatName).Append("\",\"entities\":[");
        for (int i = 0; i < list.Count; i++)
        {
            if (i > 0) sb.Append(',');
            sb.Append(DomainJson.Serialize(list[i]));
        }
        return Utf8.GetBytes(sb.Append("]}").ToString());
    }

    public static string Sha256Hex(byte[] payload) => Convert.ToHexString(SHA256.HashData(payload)).ToLowerInvariant();

    /// <summary>Empreinte canonique d'un ensemble d'entités (indépendante de l'ordre et du fichier SQLite).</summary>
    public static string Hash(IEnumerable<Entity> entities) => Sha256Hex(Canonical(entities));

    /// <summary>
    /// Lecture d'une charge utile non fiable : JSON strict (clés uniques, profondeur ≤ <see cref="MaxDepth"/>), format exact, chaque entité
    /// ≤ <paramref name="maxEntityBytes"/>. Toute violation : <see cref="InvalidDataException"/> (message français). Ne valide pas
    /// l'intégrité du document : voir la validation complète de <c>ProjectDocument</c>.
    /// </summary>
    public static List<Entity> Parse(byte[] payload, int maxEntityBytes)
    {
        ArgumentNullException.ThrowIfNull(payload);
        try
        {
            StrictJson.CheckUniqueKeys(payload, MaxDepth, ignoreCase: false);   // attributs : « a » et « A » sont deux clés
            using var doc = JsonDocument.Parse(payload, new JsonDocumentOptions { MaxDepth = MaxDepth });
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) throw new InvalidDataException("charge utile : objet attendu");
            foreach (var prop in root.EnumerateObject())
                if (prop.Name != "format" && prop.Name != "entities") throw new InvalidDataException("charge utile : propriété racine inconnue");
            if (!root.TryGetProperty("format", out var f) || f.ValueKind != JsonValueKind.String || f.GetString() != FormatName)
                throw new InvalidDataException($"format de révision inconnu (attendu {FormatName})");
            if (!root.TryGetProperty("entities", out var arr) || arr.ValueKind != JsonValueKind.Array) throw new InvalidDataException("charge utile : tableau « entities » absent");
            var list = new List<Entity>(arr.GetArrayLength());
            foreach (var el in arr.EnumerateArray())
            {
                if (el.ValueKind != JsonValueKind.Object) throw new InvalidDataException("entité : objet attendu");
                var raw = el.GetRawText();
                if (Utf8.GetByteCount(raw) > maxEntityBytes) throw new InvalidDataException("entité : JSON trop volumineux");
                var kind = el.TryGetProperty("$kind", out var k) && k.ValueKind == JsonValueKind.String ? k.GetString() : null;
                if (kind == null || !KnownKinds.Value.Contains(kind)) throw new InvalidDataException("type d'entité inconnu");
                list.Add(DomainJson.Deserialize(raw));
            }
            return list;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or ArgumentException or FormatException)
        {
            throw new InvalidDataException($"charge utile illisible : {e.Message}", e);
        }
    }
}
