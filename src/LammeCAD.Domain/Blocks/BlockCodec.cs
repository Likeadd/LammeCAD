using System.Globalization;
using System.Text;
using System.Text.Json;
using LammeCAD.Domain.Clipboard;

namespace LammeCAD.Domain.Blocks;

/// <summary>En-tête d'un bloc : nom (1-64), description (≤ 1 024), catégorie (≤ 64), date de création (UTC).</summary>
public sealed record BlockHeader(string Name, string Description, string Category, DateTimeOffset CreatedUtc);

/// <summary>Bloc réutilisable : en-tête et fragment ADR-0016 (entités de folio hors <c>gen.*</c> et composants référencés).</summary>
public sealed record Block(BlockHeader Header, ClipboardFragment Fragment);

/// <summary>
/// Fichier <c>.vblock</c> (spec P14 § 5) : <c>{ "format": "lammecad.block", "version": 1, "header": {…}, "fragment": &lt;enveloppe LammeCAD.Fragment.v1&gt; }</c>.
/// L'entrée est non fiable : refus intégral avec message, jamais d'exception. Le contenu du fragment est validé une seule fois,
/// par <see cref="ClipboardCodec.TryDecode"/> (aucune limite du fragment n'est dupliquée ici).
/// </summary>
public static class BlockCodec
{
    public const string EnvelopeFormat = "lammecad.block";
    public const int Version = 1, MaxBytes = ClipboardCodec.MaxBytes + 64 * 1024;
    public const int MaxDepth = ClipboardCodec.MaxDepth + 1, MaxName = 64, MaxCategory = 64, MaxDescription = 1024;

    /// <summary>Motif du refus d'un en-tête (nul si valide) : nom 1-64 non vide, catégorie ≤ 64, description ≤ 1 024, aucun caractère de contrôle.</summary>
    public static string? ValidateHeader(BlockHeader? h)
    {
        if (h?.Name == null || h.Description == null || h.Category == null) return "en-tête incomplet";
        if (h.Name.Trim().Length == 0 || h.Name.Length > MaxName) return $"nom du bloc : 1 à {MaxName} caractères, non vide";
        if (h.Category.Length > MaxCategory) return $"catégorie du bloc : {MaxCategory} caractères au plus";
        if (h.Description.Length > MaxDescription) return $"description du bloc : {MaxDescription} caractères au plus";
        if (h.Name.Any(char.IsControl) || h.Category.Any(char.IsControl) || h.Description.Any(char.IsControl))
            return "en-tête : caractère de contrôle interdit";
        return null;
    }

    /// <summary>Octets UTF-8 de l'enveloppe (déterministe). Un en-tête invalide est une erreur de programmation : <see cref="ArgumentException"/>.</summary>
    public static byte[] Encode(Block block)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(block.Fragment);
        if (ValidateHeader(block.Header) is { } bad) throw new ArgumentException(bad, nameof(block));
        var fragment = ClipboardCodec.Encode(block.Fragment);
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            w.WriteString("format", EnvelopeFormat);
            w.WriteNumber("version", Version);
            w.WritePropertyName("header");
            w.WriteStartObject();
            w.WriteString("name", block.Header.Name);
            w.WriteString("description", block.Header.Description);
            w.WriteString("category", block.Header.Category);
            w.WriteString("createdUtc", block.Header.CreatedUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
            w.WriteEndObject();
            w.WritePropertyName("fragment");
            w.WriteRawValue(fragment, skipInputValidation: true);
            w.WriteEndObject();
        }
        return ms.ToArray();
    }

    /// <summary>Décode et valide ; refus = message, rien n'est retenu.</summary>
    public static Result<Block, string> TryDecode(ReadOnlySpan<byte> data)
    {
        if (data.Length > MaxBytes) return Fail($"bloc trop volumineux ({data.Length} octets > {MaxBytes})");
        if (!System.Text.Unicode.Utf8.IsValid(data)) return Fail("texte UTF-8 invalide");
        JsonDocument doc;
        try { doc = JsonDocument.Parse(data.ToArray(), new JsonDocumentOptions { MaxDepth = MaxDepth }); }
        catch (JsonException ex) { return Fail("JSON illisible : " + ex.Message); }
        using (doc)
        {
            try { return Read(doc.RootElement); }
            catch (Exception ex) when (ex is InvalidOperationException or FormatException or ArgumentException or InvalidDataException)
            {
                return Fail("bloc illisible : " + ex.Message);
            }
        }
    }

    private static Result<Block, string> Read(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object) return Fail("enveloppe absente");
        if (!root.TryGetProperty("format", out var fmt) || fmt.ValueKind != JsonValueKind.String || fmt.GetString() != EnvelopeFormat)
            return Fail("format de bloc absent ou inconnu");
        if (!root.TryGetProperty("version", out var ver) || ver.ValueKind != JsonValueKind.Number || !ver.TryGetInt32(out int version))
            return Fail("version de bloc absente");
        if (version > Version) return Fail("bloc d'une version plus récente");
        if (version != Version) return Fail($"version de bloc non prise en charge : {version}");

        if (!root.TryGetProperty("header", out var h) || h.ValueKind != JsonValueKind.Object) return Fail("en-tête absent");
        if (Text(h, "name") is not { } name) return Fail("nom du bloc absent ou invalide");
        if (Text(h, "category") is not { } category) return Fail("catégorie du bloc absente ou invalide");
        if (Text(h, "description") is not { } description) return Fail("description du bloc absente ou invalide");
        if (Text(h, "createdUtc") is not { } created
            || !DateTimeOffset.TryParse(created, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var when))
            return Fail("date de création absente ou invalide");
        var header = new BlockHeader(name, description, category, when.ToUniversalTime());
        if (ValidateHeader(header) is { } bad) return Fail(bad);

        if (!root.TryGetProperty("fragment", out var frag) || frag.ValueKind != JsonValueKind.Object) return Fail("fragment absent ou invalide");
        var r = ClipboardCodec.TryDecode(Encoding.UTF8.GetBytes(frag.GetRawText()));
        return r.IsOk ? Result<Block, string>.Ok(new Block(header, r.Value!)) : Fail("fragment : " + r.Error);
    }

    private static string? Text(JsonElement o, string name) =>
        o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static Result<Block, string> Fail(string message) => Result<Block, string>.Fail(message);
}
