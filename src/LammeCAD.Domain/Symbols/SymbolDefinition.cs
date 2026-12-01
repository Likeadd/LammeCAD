using System.Text.Json;
using System.Text.Json.Serialization;
using LammeCAD.Domain.Geometry;

namespace LammeCAD.Domain.Symbols;

public enum SymbolStandard { Iec, Ansi, Jic, Iso }
public enum PinType { Any, Power, Control, Signal, Earth, Bus }

/// <summary>Rôle fonctionnel : pilote le repérage, les renvois croisés et les rapports.</summary>
public enum SymbolRole
{
    Generic, Coil, ContactNo, ContactNc, ContactCo, PowerContact, Terminal, Connector, Cable,
    PlcInput, PlcOutput, PlcModule, Earth, OffPageIn, OffPageOut, Jumper, Source, Load, Sensor, Protection, Indicator, Motor, Transformer,
}

/// <summary>Point de connexion (broche) en coordonnées locales, mm, origine = point de référence du symbole.</summary>
public sealed record ConnectionPoint
{
    public required string Id { get; init; }
    public Point2 Position { get; init; }
    public PinType Type { get; init; } = PinType.Any;
    /// <summary>Libellé affiché (ex. « A1 », « 13 »).</summary>
    public string Label { get; init; } = "";
}

/// <summary>Broches électriquement équivalentes à l'intérieur du symbole (borne traversante, pont, contact fermé permanent).</summary>
public sealed record InternalLink
{
    public ValueList<string> Pins { get; init; }
}

public enum PrimitiveKind { Line, Rect, Circle, Arc, Polyline, Text }

public sealed record SymbolPrimitive
{
    public PrimitiveKind Kind { get; init; }
    [JsonPropertyName("pts")] public ValueList<Point2> Points { get; init; }
    [JsonPropertyName("r")] public double Radius { get; init; }
    public double Start { get; init; }
    public double Sweep { get; init; }
    public bool Filled { get; init; }
    public string? Text { get; init; }
    [JsonPropertyName("h")] public double TextHeight { get; init; } = 2.5;
    /// <summary>Épaisseur de trait en mm ; 0 = épaisseur standard du symbole.</summary>
    [JsonPropertyName("w")] public double StrokeWidth { get; init; }
}

/// <summary>Définition de symbole de bibliothèque (vectorielle, indépendante de toute marque).</summary>
public sealed record SymbolDefinition
{
    /// <summary>Clé unique, ex. <c>iec.contact.no</c> (minuscules, chiffres, points, soulignés).</summary>
    public required string Key { get; init; }
    public string Name { get; init; } = "";
    public SymbolStandard Standard { get; init; } = SymbolStandard.Iec;
    public string Category { get; init; } = "";
    /// <summary>Lettre de repérage de fonction (K, Q, F, S, M, T, X, A, B, H, Y, R, C…).</summary>
    public string FunctionLetter { get; init; } = "";
    public SymbolRole Role { get; init; }
    public ValueList<string> Keywords { get; init; }
    public ValueList<SymbolPrimitive> Primitives { get; init; }
    public ValueList<ConnectionPoint> ConnectionPoints { get; init; }
    public ValueList<InternalLink> InternalLinks { get; init; }
    public ValueMap Attributes { get; init; } = ValueMap.Empty;

    public ConnectionPoint? Pin(string id) => ConnectionPoints.FirstOrDefault(p => p.Id == id);

    /// <summary>Boîte englobante locale (primitives + broches).</summary>
    public Rect2 Bounds()
    {
        var pts = new List<Point2>();
        foreach (var p in Primitives)
        {
            switch (p.Kind)
            {
                case PrimitiveKind.Circle or PrimitiveKind.Arc when p.Points.Count > 0:
                    var c = p.Points[0];
                    pts.Add(new Point2(c.X - p.Radius, c.Y - p.Radius));
                    pts.Add(new Point2(c.X + p.Radius, c.Y + p.Radius));
                    break;
                case PrimitiveKind.Text when p.Points.Count > 0:
                    var t = p.Points[0];
                    pts.Add(t);
                    pts.Add(new Point2(t.X + ((p.Text?.Length ?? 0) * p.TextHeight * 0.6), t.Y - p.TextHeight));
                    break;
                default:
                    pts.AddRange(p.Points);
                    break;
            }
        }
        pts.AddRange(ConnectionPoints.Select(c => c.Position));
        return pts.Count == 0 ? new Rect2(-5, -5, 10, 10) : Rect2.Bounding(pts);
    }
}

/// <summary>Accès aux symboles de bibliothèque (le domaine ne connaît pas le stockage).</summary>
public interface ISymbolCatalog
{
    SymbolDefinition? Find(string key);
    IEnumerable<SymbolDefinition> All { get; }
}

public sealed class InMemorySymbolCatalog : ISymbolCatalog
{
    private readonly Dictionary<string, SymbolDefinition> _d = new(StringComparer.Ordinal);

    public InMemorySymbolCatalog(IEnumerable<SymbolDefinition>? symbols = null)
    {
        if (symbols != null) foreach (var s in symbols) _d[s.Key] = s;
    }

    public void Add(SymbolDefinition s) => _d[s.Key] = s;
    public SymbolDefinition? Find(string key) => _d.TryGetValue(key, out var s) ? s : null;
    public IEnumerable<SymbolDefinition> All => _d.Values;
}

/// <summary>JSON des fichiers de bibliothèque : camelCase, énumérations en texte, points en <c>[x, y]</c>.</summary>
public static class SymbolJson
{
    public static readonly JsonSerializerOptions Options = Create();

    private static JsonSerializerOptions Create()
    {
        var o = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
            WriteIndented = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
        };
        o.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
        o.Converters.Add(new PointArrayConverter());
        return o;
    }

    /// <summary>Fichier de bibliothèque : <c>{ "format": "lammecad-symbols/1", "symbols": [...] }</c>.</summary>
    public sealed record LibraryFile
    {
        public string Format { get; init; } = "lammecad-symbols/1";
        public ValueList<SymbolDefinition> Symbols { get; init; }
    }

    public static LibraryFile ParseLibrary(string json)
    {
        var f = JsonSerializer.Deserialize<LibraryFile>(json, Options) ?? throw new JsonException("fichier vide");
        if (f.Format != "lammecad-symbols/1") throw new JsonException($"format inconnu : {f.Format}");
        return f;
    }

    public static string WriteLibrary(IEnumerable<SymbolDefinition> symbols) =>
        JsonSerializer.Serialize(new LibraryFile { Symbols = new ValueList<SymbolDefinition>(symbols) }, Options);
}

internal sealed class PointArrayConverter : JsonConverter<Point2>
{
    public override Point2 Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o)
    {
        if (r.TokenType == JsonTokenType.StartArray)
        {
            r.Read(); double x = r.GetDouble();
            r.Read(); double y = r.GetDouble();
            r.Read();
            if (r.TokenType != JsonTokenType.EndArray) throw new JsonException("un point est [x, y]");
            return new Point2(x, y);
        }
        if (r.TokenType == JsonTokenType.StartObject)
        {
            double x = 0, y = 0;
            while (r.Read() && r.TokenType != JsonTokenType.EndObject)
            {
                var n = r.GetString()!.ToLowerInvariant(); r.Read();
                if (n == "x") x = r.GetDouble(); else if (n == "y") y = r.GetDouble();
            }
            return new Point2(x, y);
        }
        throw new JsonException("point invalide");
    }

    public override void Write(Utf8JsonWriter w, Point2 p, JsonSerializerOptions o)
    {
        w.WriteStartArray(); w.WriteNumberValue(p.X); w.WriteNumberValue(p.Y); w.WriteEndArray();
    }
}
