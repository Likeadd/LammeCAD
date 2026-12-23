using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using LammeCAD.Application.Appearance;
using LammeCAD.Application.Localization;
using LammeCAD.Infrastructure.Settings;

namespace LammeCAD.UI;

/// <summary>Réglages d'interface (thème…) dans <c>%APPDATA%\LammeCAD\ui.json</c>, séparés des préférences d'<see cref="AppSettings"/>.</summary>
public sealed class UiSettings
{
    // MaxDepth relevé : un objet d'apparence de version future profond ne doit pas remettre tout le fichier aux défauts (revue L6-a, m2).
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, MaxDepth = 4096 };

    /// <summary>Thème choisi (nul tant que rien n'est enregistré : l'ancien booléen <see cref="DarkTheme"/> est alors lu).</summary>
    [JsonPropertyName("Theme")]
    [JsonConverter(typeof(TolerantThemeConverter))]
    public ThemeMode? ThemeChoice { get; set; }

    /// <summary>Ancien réglage (avant P11/L3), lu mais plus écrit.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? DarkTheme { get; set; }

    /// <summary>
    /// Mode d'interface (miroir de <c>Appearance.Interface.Mode</c>). L'écriture passe par <see cref="Appearance"/> : le champ <c>Theme</c> du fichier
    /// reste écrit pour les anciennes versions.
    /// </summary>
    [JsonIgnore]
    public ThemeMode Theme
    {
        get => Appearance.Interface.Mode;
        set => Appearance = Appearance with { Interface = Appearance.Interface with { Mode = value } };
    }

    /// <summary>Langue choisie (<c>fr</c> ou <c>en</c>) ; nulle tant que l'utilisateur n'a pas choisi (défaut : culture du système).</summary>
    public string? Language { get; set; }

    /// <summary>États de vue (spec P12 § 4) : grille affichée, accrochage à la grille, règles graduées. Jamais dans le document ni l'annulation.</summary>
    public bool ShowGrid { get; set; } = true;
    public bool SnapToGrid { get; set; } = true;

    /// <summary>Accrochage à la grille du matériel (symboles) et des textes, en plus de <see cref="SnapToGrid"/> (P23) ; les broches restent accrochées.</summary>
    public bool SnapSymbolsToGrid { get; set; } = true;
    public bool SnapTextToGrid { get; set; } = true;

    /// <summary>Pose de symboles accrochée au milieu des colonnes et rangées du cadre (désactivé par défaut).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]   // absent tant qu'inactif : réglages existants réécrits à l'identique
    public bool SnapToFrame { get; set; }
    public bool ShowRulers { get; set; }
    /// <summary>Folio dessiné par la carte graphique (ADR-0024) ; désactivé par défaut.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool GpuCanvas { get; set; }

    /// <summary>Nom du dernier espace de travail chargé ou enregistré (spec 15 § 6) ; nul = disposition par défaut. Jamais dans le document.</summary>
    public string? Workspace { get; set; }

    // ---------- interface épurée (P18, spec 19) ----------

    /// <summary>Habillage : <c>epure</c> ou <c>classic</c> ; nul = premier lancement depuis P17 (devient « épuré » sans toucher aux dispositions enregistrées). Toute autre valeur est ignorée.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Interface { get; set; }

    /// <summary>Espace de travail ouvert dans le panneau volant (identifiant du rail) ; nul = panneau fermé.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RailSpace { get; set; }

    /// <summary>Nom de l'espace qui conserve la disposition de l'utilisateur avant l'interface épurée ; « Classique » la restaure.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ClassicLayout { get; set; }

    /// <summary>Commandes du dock d'outils flottant, dans l'ordre ; nul = outils par défaut. Les identifiants inconnus sont ignorés à la lecture.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? DockTools { get; set; }

    /// <summary>Macros favorites (noms, spec 20 § 3) ; nul = aucune. Jamais dans le projet.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? MacroFavorites { get; set; }

    /// <summary>Éléments flottants de l'interface épurée (nuls = valeurs par défaut : tout affiché sauf la barre d'état classique, masquée en épuré).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? ShowDock { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? ShowCard { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? ShowMiniBar { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? ShowStatusBar { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? ShowToolBar { get; set; }
    /// <summary>Unité d'affichage des longueurs (« mm » ou « in ») ; nul ou inconnu : millimètres.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? LengthUnit { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? ShowRailLabels { get; set; }

    /// <summary>Carte de propriétés épinglée : elle reste ouverte sans sélection.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? CardPinned { get; set; }

    // ---------- paramètres utilisateur (P19/c) ----------

    /// <summary>
    /// Réglages de la fenêtre « Paramètres » qui n'avaient pas de champ propre (clé → valeur JSON). Lecture tolérante clé par clé : une valeur de
    /// mauvais type est ignorée seule (voir <c>SettingsViewModel</c>) ; les réglages qui ont déjà un champ (grille, accrochage, interface, langue…) n'y sont jamais dupliqués.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, JsonElement>? Prefs { get; set; }

    /// <summary>Nombre maximal de réglages conservés dans <see cref="Prefs"/> (un fichier hostile ne peut pas l'enfler).</summary>
    public const int MaxPrefs = 200;

    /// <summary>Booléen enregistré, ou <paramref name="fallback"/> si absent ou d'un autre type.</summary>
    public bool PrefBool(string key, bool fallback) =>
        Prefs != null && Prefs.TryGetValue(key, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : fallback;

    /// <summary>Nombre fini enregistré, ou <paramref name="fallback"/>.</summary>
    public double PrefNumber(string key, double fallback) =>
        Prefs != null && Prefs.TryGetValue(key, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d) && double.IsFinite(d) ? d : fallback;

    /// <summary>Texte enregistré (sans caractère de contrôle, 260 caractères au plus), ou <paramref name="fallback"/>.</summary>
    public string PrefText(string key, string fallback) =>
        Prefs != null && Prefs.TryGetValue(key, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: <= 260 } s && !s.Any(char.IsControl) ? s : fallback;

    public bool HasPref(string key) => Prefs != null && Prefs.ContainsKey(key);

    public void SetPref(string key, JsonElement value)
    {
        Prefs ??= new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        if (!Prefs.ContainsKey(key) && Prefs.Count >= MaxPrefs) return;
        Prefs[key] = value.Clone();
    }

    public bool RemovePref(string key)
    {
        if (Prefs == null || !Prefs.Remove(key)) return false;
        if (Prefs.Count == 0) Prefs = null;
        return true;
    }

    // ---------- apparence (P16/L6-a) ----------

    private AppearanceSettings? _appearance;

    /// <summary>Version de l'objet <c>Appearance</c> (absente : fichier antérieur à P16 ; supérieure à <see cref="AppearanceSettings.Version"/> : version future conservée telle quelle).</summary>
    [JsonPropertyName("AppearanceVersion")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    [JsonConverter(typeof(TolerantVersionConverter))]
    public int? AppearanceVersion { get; set; }

    /// <summary>Objet d'apparence tel qu'il est dans le fichier (conservé sans perte tant que l'utilisateur ne change rien).</summary>
    [JsonPropertyName("Appearance")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public JsonElement? AppearanceRaw { get; set; }

    /// <summary>
    /// Apparence effective, toujours bornée : version 1 lue puis validée ; sinon migration depuis <c>Theme</c>/<c>DarkTheme</c> (comportement antérieur) ;
    /// objet illisible ou de version future : apparence par défaut dérivée de ce thème.
    /// </summary>
    [JsonIgnore]
    public AppearanceSettings Appearance
    {
        get => _appearance ??= ReadAppearance();
        set
        {
            var v = value.Validated();
            using var doc = JsonDocument.Parse(AppearanceJson.Serialize(v));
            AppearanceRaw = doc.RootElement.Clone();
            AppearanceVersion = AppearanceSettings.Version;
            ThemeChoice = LegacyMirror(v.Interface.Mode);
            DarkTheme = null;
            _appearance = v;
        }
    }

    private AppearanceSettings ReadAppearance()
    {
        var legacy = ThemeChoice ?? (DarkTheme == true ? ThemeMode.Dark : ThemeMode.Light);
        if (AppearanceVersion == AppearanceSettings.Version && AppearanceRaw is { } raw && AppearanceJson.TryRead(raw, legacy, out var read)) return read.Validated();
        return (AppearanceSettings.Default with { Interface = AppearanceSettings.Default.Interface with { Mode = legacy } }).Validated();
    }

    /// <summary>
    /// <c>Theme</c> : nom connu (casse libre, ni entier ni liste) ; toute autre valeur (mode d'une version future, mauvais type) = absent,
    /// sans remettre le reste du fichier aux défauts. Une version future n'écrit dans <c>Theme</c> qu'une valeur connue des versions antérieures (ADR-0020).
    /// </summary>
    private sealed class TolerantThemeConverter : JsonConverter<ThemeMode?>
    {
        public override ThemeMode? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType != JsonTokenType.String) { reader.Skip(); return null; }
            var text = reader.GetString();
            return text != null && text.All(char.IsAsciiLetter) && Enum.TryParse<ThemeMode>(text, ignoreCase: true, out var m) && Enum.IsDefined(m) ? m : null;
        }

        public override void Write(Utf8JsonWriter writer, ThemeMode? value, JsonSerializerOptions options)
        {
            if (value is { } m) writer.WriteStringValue(m.ToString()); else writer.WriteNullValue();
        }
    }

    /// <summary><c>AppearanceVersion</c> : entier 32 bits uniquement ; sinon absent (l'objet <c>Appearance</c> reste conservé tel quel).</summary>
    private sealed class TolerantVersionConverter : JsonConverter<int?>
    {
        public override int? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out var v)) return v;
            reader.Skip();
            return null;
        }

        public override void Write(Utf8JsonWriter writer, int? value, JsonSerializerOptions options)
        {
            if (value is { } v) writer.WriteNumberValue(v); else writer.WriteNullValue();
        }
    }

    /// <summary>Valeur de <c>Theme</c> lisible par les versions antérieures (qui ignorent le noir et blanc : elles retombent sur le clair).</summary>
    private static ThemeMode LegacyMirror(ThemeMode mode) => mode == ThemeMode.Monochrome ? ThemeMode.Light : mode;

    /// <summary>Langue effective : valeur enregistrée si fr/en, français si inconnue, culture système si absente.</summary>
    public string EffectiveLanguage(CultureInfo? system = null) =>
        Language == null ? Text.DefaultLanguage(system ?? CultureInfo.InstalledUICulture)
        : Text.Languages.Contains(Language, StringComparer.OrdinalIgnoreCase) ? Language.ToLowerInvariant() : "fr";

    public static string FilePath(string? directory = null) => Path.Combine(directory ?? AppSettings.DefaultDirectory, "ui.json");

    /// <summary>Taille maximale lue de <c>ui.json</c> (au-delà : valeurs par défaut).</summary>
    public const long MaxFileBytes = 1024 * 1024;

    /// <summary>Fichier absent, trop gros ou illisible : valeurs par défaut (un réglage corrompu ne doit pas empêcher de démarrer).</summary>
    public static UiSettings Load(string? directory = null)
    {
        try
        {
            var path = FilePath(directory);
            if (!File.Exists(path) || new FileInfo(path).Length > MaxFileBytes) return new UiSettings();
            return Parse(File.ReadAllText(path));
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or NotSupportedException or InvalidOperationException or ArgumentException)
        {
            return new UiSettings();
        }
    }

    /// <summary>
    /// Lecture tolérante : un champ de mauvais type (ou illisible) est ignoré SEUL, les autres réglages (thème, langue, apparence, interface) sont conservés ;
    /// un fichier qui n'est pas un objet JSON valide donne les valeurs par défaut.
    /// </summary>
    internal static UiSettings Parse(string text)
    {
        try { return JsonSerializer.Deserialize<UiSettings>(text, Json) ?? new UiSettings(); }
        catch (JsonException) { }
        var result = new UiSettings();
        using var doc = JsonDocument.Parse(text, new JsonDocumentOptions { MaxDepth = 4096 });
        if (doc.RootElement.ValueKind != JsonValueKind.Object) return result;
        foreach (var member in doc.RootElement.EnumerateObject())
        {
            try
            {
                var one = JsonSerializer.Deserialize<UiSettings>("{" + JsonSerializer.Serialize(member.Name) + ":" + member.Value.GetRawText() + "}", Json);
                foreach (var p in typeof(UiSettings).GetProperties())
                {
                    var jsonName = p.GetCustomAttributes(typeof(JsonPropertyNameAttribute), true).OfType<JsonPropertyNameAttribute>().FirstOrDefault()?.Name ?? p.Name;
                    if (jsonName != member.Name || p.SetMethod == null || one == null) continue;
                    if (p.GetCustomAttributes(typeof(JsonIgnoreAttribute), true).OfType<JsonIgnoreAttribute>().Any(a => a.Condition == JsonIgnoreCondition.Always)) continue;
                    p.SetValue(result, p.GetValue(one));
                }
            }
            catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidOperationException) { /* ce champ seul est ignoré */ }
        }
        return result;
    }

    /// <summary>Écriture atomique : fichier temporaire unique puis remplacement.</summary>
    public void Save(string? directory = null)
    {
        var path = FilePath(directory);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
            File.Move(tmp, path, overwrite: true);
        }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }
    }
}
