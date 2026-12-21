using System.Text.Json;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Reports;

namespace LammeCAD.Domain.Clipboard;

/// <summary>
/// Format de presse-papiers <see cref="FormatName"/> (ADR-0016 § 2-3) : JSON UTF-8 sous enveloppe
/// <c>{ "format": "lammecad.fragment", "version": 1, "token": …, "fragment": … }</c>. La lecture traite l'entrée comme non fiable :
/// tout écart aux limites est un refus <b>intégral</b> avec message, jamais une exception.
/// </summary>
public static class ClipboardCodec
{
    /// <summary>Nom du format enregistré auprès de Windows.</summary>
    public const string FormatName = "LammeCAD.Fragment.v1";
    public const string EnvelopeFormat = "lammecad.fragment";
    public const int MaxBytes = 4 * 1024 * 1024, MaxDepth = 32, MaxItems = 5000, MaxComponents = 2000, MaxString = 4096;
    public const double MaxCoordinate = 1e6;

    private static readonly JsonSerializerOptions Options = new(DomainJson.Options) { MaxDepth = MaxDepth };

    private sealed record Payload(ValueList<Entity> Items, ValueList<Entity> Components, Point2 Anchor, double SourceGridSpacing, string SourceProject);

    /// <summary>Octets UTF-8 de l'enveloppe.</summary>
    public static byte[] Encode(ClipboardFragment fragment)
    {
        ArgumentNullException.ThrowIfNull(fragment);
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            w.WriteString("format", EnvelopeFormat);
            w.WriteNumber("version", fragment.Version);
            w.WriteString("token", fragment.Token);
            w.WritePropertyName("fragment");
            var payload = new Payload(fragment.Items.Cast<Entity>().ToValueList(), fragment.Components.Cast<Entity>().ToValueList(),
                fragment.Anchor, fragment.SourceGridSpacing, fragment.SourceProject);
            JsonSerializer.Serialize(w, payload, Options);
            w.WriteEndObject();
        }
        return ms.ToArray();
    }

    /// <summary>Décode et valide (spec § 3.2) ; refus = message, rien n'est collé. Un <c>ComponentId</c> pendant est remis à nul.</summary>
    public static Result<ClipboardFragment, string> TryDecode(ReadOnlySpan<byte> data)
    {
        if (data.Length > MaxBytes) return Fail($"fragment trop volumineux ({data.Length} octets > {MaxBytes})");
        if (!System.Text.Unicode.Utf8.IsValid(data)) return Fail("texte UTF-8 invalide");
        JsonDocument doc;
        try { doc = JsonDocument.Parse(data.ToArray(), new JsonDocumentOptions { MaxDepth = MaxDepth }); }
        catch (JsonException ex) { return Fail("JSON illisible : " + ex.Message); }
        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return Fail("enveloppe absente");
            if (!root.TryGetProperty("format", out var fmt) || fmt.ValueKind != JsonValueKind.String || fmt.GetString() != EnvelopeFormat)
                return Fail("format de fragment absent ou inconnu");
            if (!root.TryGetProperty("version", out var ver) || ver.ValueKind != JsonValueKind.Number || !ver.TryGetInt32(out int version))
                return Fail("version de fragment absente");
            if (version > ClipboardFragment.CurrentVersion) return Fail("fragment d'une version plus récente");
            if (version != ClipboardFragment.CurrentVersion) return Fail($"version de fragment non prise en charge : {version}");
            string? bad;
            try { bad = Scan(root); }
            catch (InvalidOperationException ex) { bad = "JSON illisible : " + ex.Message; }
            if (bad != null) return Fail(bad);
            Guid token = Guid.Empty;
            if (root.TryGetProperty("token", out var tk) && !(tk.ValueKind == JsonValueKind.String && tk.TryGetGuid(out token)))
                return Fail("jeton invalide");
            if (!root.TryGetProperty("fragment", out var body) || body.ValueKind != JsonValueKind.Object) return Fail("contenu du fragment absent");

            Payload? p;
            try { p = body.Deserialize<Payload>(Options); }
            catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidOperationException or ArgumentException or FormatException or InvalidDataException)
            {
                return Fail("contenu du fragment invalide : " + ex.Message);
            }
            if (p == null) return Fail("contenu du fragment nul");
            return Validate(p, version, token);
        }
    }

    private static Result<ClipboardFragment, string> Fail(string message) => Result<ClipboardFragment, string>.Fail(message);

    /// <summary>Chaînes (valeurs et noms) ≤ <see cref="MaxString"/>, nombres finis.</summary>
    private static string? Scan(JsonElement e)
    {
        switch (e.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var p in e.EnumerateObject())
                {
                    if (p.Name.Length > MaxString) return $"nom de propriété de plus de {MaxString} caractères";
                    if (Scan(p.Value) is { } m) return m;
                }
                return null;
            case JsonValueKind.Array:
                foreach (var x in e.EnumerateArray()) if (Scan(x) is { } m) return m;
                return null;
            case JsonValueKind.String:
                return e.GetString()!.Length > MaxString ? $"chaîne de plus de {MaxString} caractères" : null;
            case JsonValueKind.Number:
                return e.TryGetDouble(out var d) && double.IsFinite(d) ? null : "nombre non fini";
            default:
                return null;
        }
    }

    private static Result<ClipboardFragment, string> Validate(Payload p, int version, Guid token)
    {
        if (p.Items.Count > MaxItems) return Fail($"plus de {MaxItems} entités");
        if (p.Components.Count > MaxComponents) return Fail($"plus de {MaxComponents} composants");
        if (p.SourceProject == null) return Fail("projet source nul");
        if (!Coord(p.Anchor) || !double.IsFinite(p.SourceGridSpacing)) return Fail("ancre ou pas de grille invalide");
        var ids = new HashSet<EntityId>();
        var comps = new List<Component>(p.Components.Count);
        foreach (var e in p.Components)
        {
            if (e is not Component c) return Fail($"type non autorisé parmi les composants : {e?.GetType().Name ?? "nul"}");
            if (!ids.Add(c.Id)) return Fail($"identifiant en double : {c.Id}");
            if (Fields(c) is { } f) return Fail(f);
            comps.Add(c);
        }
        var compIds = comps.Select(c => c.Id).ToHashSet();
        var items = new List<FolioEntity>(p.Items.Count);
        foreach (var e in p.Items)
        {
            if (e is not (GraphicShape or TextItem or SymbolInstance or Wire)) return Fail($"type non autorisé : {e?.GetType().Name ?? "nul"}");
            if (GeneratedContent.IsGenerated(e)) return Fail("contenu généré non autorisé");
            if (!ids.Add(e.Id)) return Fail($"identifiant en double : {e.Id}");
            if (Fields(e) is { } f) return Fail(f);
            if (Geometry((FolioEntity)e) is { } g) return Fail(g);
            var fe = (FolioEntity)e;
            if (fe is SymbolInstance { ComponentId: { } cid } s && !compIds.Contains(cid)) fe = s with { ComponentId = null };
            // calque système, de contenu généré ou nom invalide (contrôle, espaces) : jamais recopié, l'élément va sur le calque par défaut
            if (fe.Layer != Layers.LayerTable.Default && Layers.LayerTable.CheckName(fe.Layer) != null) fe = fe with { Layer = Layers.LayerTable.Default };
            items.Add(fe);
        }
        return Result<ClipboardFragment, string>.Ok(new ClipboardFragment(version, items.ToValueList(), comps.ToValueList(), p.Anchor, p.SourceGridSpacing, p.SourceProject) { Token = token });
    }

    /// <summary>Marqueur réservé aux repères provisoires du collage (U+2060) : interdit dans un repère venu du presse-papiers.</summary>
    public const char ReservedTagChar = '⁠';

    /// <summary>Champs obligatoires non nuls ; repère sans <see cref="ReservedTagChar"/>.</summary>
    private static string? Fields(Entity e)
    {
        string? missing = e switch
        {
            Component c => c.Tag == null ? "Tag" : c.FunctionCode == null ? "FunctionCode" : null,
            SymbolInstance s => s.SymbolKey == null ? "SymbolKey" : s.Tag == null ? "Tag" : null,
            TextItem t => t.Text == null ? "Text" : null,
            Wire w => w.Color == null ? "Color" : null,
            GraphicShape g => g.Stroke == null ? "Stroke" : null,
            _ => null,
        };
        if (missing == null && e is FolioEntity { Layer: null }) missing = "Layer";
        if (missing != null) return $"champ obligatoire nul : {missing} ({e.Id})";
        string? tag = e switch { Component c => c.Tag, SymbolInstance s => s.Tag, _ => null };
        return tag != null && tag.Contains(ReservedTagChar) ? $"repère contenant un caractère réservé (U+2060) : {e.Id}" : null;
    }

    /// <summary>Épaisseur de trait et hauteur de texte maximales acceptées au collage (mm).</summary>
    public const double MaxSize = 1000;

    private static bool Coord(Point2 p) => Coord(p.X) && Coord(p.Y);
    private static bool Coord(double v) => double.IsFinite(v) && Math.Abs(v) <= MaxCoordinate;

    private static string? Geometry(FolioEntity e)
    {
        bool ok = e switch
        {
            GraphicShape s => s.Points.All(Coord) && Coord(s.Radius) && double.IsFinite(s.StartAngle) && double.IsFinite(s.SweepAngle) && s.Stroke.Width is >= 0 and <= MaxSize,
            Wire w => w.Points.All(Coord),
            TextItem t => Coord(t.Position) && t.Height is > 0 and <= MaxSize && double.IsFinite(t.Angle),
            SymbolInstance i => Coord(i.Position),
            _ => false,
        };
        return ok ? null : $"coordonnée non finie ou hors ±{MaxCoordinate} mm, ou épaisseur / hauteur de texte hors 0–{MaxSize} mm : {e.Id}";
    }
}
