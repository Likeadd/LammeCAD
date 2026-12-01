using System.Text.Json;
using System.Text.Json.Serialization;
using LammeCAD.Domain.Entities;

namespace LammeCAD.Domain.Plc;

/// <summary>Modèle de carte d'E/S générique (blocs typés de voies). Aucune donnée de constructeur.</summary>
public sealed record PlcModuleTemplate
{
    public required string Key { get; init; }
    public string Name { get; init; } = "";
    public string Description { get; init; } = "";
    public ValueList<IoBlock> Blocks { get; init; }

    /// <summary>Crée la carte et ses voies (canaux numérotés par type à partir de 0, dans l'ordre des blocs).</summary>
    public (IoModule Module, IReadOnlyList<IoPoint> Points) Instantiate(EntityId plcId, int rack, int slot, Func<EntityId>? newId = null)
    {
        newId ??= EntityId.New;
        var module = new IoModule { Id = newId(), PlcId = plcId, Rack = rack, Slot = slot, TemplateKey = Key, Designation = Name, Blocks = Blocks };
        var next = new Dictionary<IoType, int>();
        var points = new List<IoPoint>();
        foreach (var b in Blocks)
            for (int i = 0; i < b.Count; i++)
            {
                int ch = next.GetValueOrDefault(b.Type);
                next[b.Type] = ch + 1;
                points.Add(new IoPoint { Id = newId(), ModuleId = module.Id, Type = b.Type, Channel = ch });
            }
        return (module, points.AsReadOnly());
    }
}

/// <summary>Fichier de modèles d'automate <c>lammecad-plc/1</c> (spec phase 5 § Format de fichier).</summary>
public sealed record PlcTemplateFile
{
    public const string FormatName = "lammecad-plc/1";

    /// <summary>Requis dans le fichier (absent : <see cref="JsonException"/>) ; valeur par défaut pour les modèles construits en code.</summary>
    [JsonRequired]
    public string Format { get; init; } = FormatName;
    public string Family { get; init; } = "";
    public string Manufacturer { get; init; } = "";
    /// <summary>Nul : <see cref="PlcAddressFormat.Iec61131"/>.</summary>
    public PlcAddressFormat? Addressing { get; init; }
    public ValueList<PlcModuleTemplate> Modules { get; init; }

    public PlcModuleTemplate? Find(string key) => Modules.FirstOrDefault(m => string.Equals(m.Key, key, StringComparison.Ordinal));

    public PlcDevice CreateDevice(EntityId id, string tag) =>
        new() { Id = id, Tag = tag, Family = Family, Manufacturer = Manufacturer, Addressing = Addressing ?? PlcAddressFormat.Iec61131 };
}

/// <summary>Lecture/écriture des fichiers <c>lammecad-plc/1</c>. Entrée non fiable : toute violation → <see cref="JsonException"/>.</summary>
public static class PlcTemplateJson
{
    public const int MaxModules = 4096, MaxBlocks = 64, MaxChannels = 4096, MaxKey = 128, MaxText = 200;
    /// <summary>Taille maximale du texte JSON (caractères), vérifiée avant désérialisation.</summary>
    public const int MaxInputLength = 2 * 1024 * 1024;

    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new StrictIoTypeConverter(), new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false) },
    };

    public static PlcTemplateFile Parse(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        if (json.Length > MaxInputLength) throw new JsonException($"taille du fichier > {MaxInputLength} caractères");
        var f = JsonSerializer.Deserialize<PlcTemplateFile>(json, Options) ?? throw new JsonException("fichier vide");
        Validate(f);
        return f;
    }

    public static string Write(PlcTemplateFile file)
    {
        Validate(file);
        return JsonSerializer.Serialize(file, Options);
    }

    private static void Validate(PlcTemplateFile f)
    {
        static JsonException Bad(string m) => new(m);
        if (f.Format != PlcTemplateFile.FormatName) throw Bad($"format inconnu : {f.Format}");
        if (f.Family is not { Length: <= MaxText }) throw Bad("famille absente ou trop longue");
        if (f.Manufacturer is not { Length: <= MaxText }) throw Bad("fabricant absent ou trop long");
        if (f.Addressing?.Error() is { } err) throw Bad($"adressage : {err}");
        if (f.Modules.Count is < 1 or > MaxModules) throw Bad($"nombre de cartes hors [1, {MaxModules}] : {f.Modules.Count}");
        var keys = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < f.Modules.Count; i++)
        {
            var m = f.Modules[i] ?? throw Bad($"carte {i} nulle");
            if (string.IsNullOrWhiteSpace(m.Key) || m.Key.Length > MaxKey) throw Bad($"carte {i} : clé vide ou trop longue");
            if (!keys.Add(m.Key)) throw Bad($"carte {i} : clé en double « {m.Key} »");
            if (m.Name is not { Length: <= MaxText } || m.Description is not { Length: <= MaxText }) throw Bad($"carte « {m.Key} » : nom ou description invalide");
            if (m.Blocks.Count is < 1 or > MaxBlocks) throw Bad($"carte « {m.Key} » : nombre de blocs hors [1, {MaxBlocks}]");
            foreach (var b in m.Blocks)
                if (b == null || !Enum.IsDefined(b.Type) || b.Count is < 1 or > MaxChannels) throw Bad($"carte « {m.Key} » : bloc invalide {b}");
            if (m.Blocks.Sum(b => (long)b.Count) > MaxChannels) throw Bad($"carte « {m.Key} » : plus de {MaxChannels} voies au total");
        }
    }

    /// <summary>Type d'E/S : un seul nom (DI, DO, AI, AO, casse indifférente) ; liste « AI, DO » et entier refusés.</summary>
    private sealed class StrictIoTypeConverter : JsonConverter<IoType>
    {
        public override IoType Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o) =>
            r.TokenType == JsonTokenType.String && r.GetString() is { } s
                && Enum.GetNames<IoType>().FirstOrDefault(n => string.Equals(n, s, StringComparison.OrdinalIgnoreCase)) is { } name
                ? Enum.Parse<IoType>(name)
                : throw new JsonException($"type d'E/S invalide ({r.TokenType}) : attendu DI, DO, AI ou AO");

        public override void Write(Utf8JsonWriter w, IoType v, JsonSerializerOptions o) => w.WriteStringValue(v.ToString());
    }
}
