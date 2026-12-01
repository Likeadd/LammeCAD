using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace LammeCAD.Application.Appearance;

/// <summary>
/// Codec du format <c>lammecad-theme/1</c> (spec 17 § 5, A8) [CRITIQUE]. Le fichier est une entrée <b>non fiable</b> : taille bornée avant tout
/// décodage, profondeur bornée, clés dupliquées refusées (détectées par <see cref="Utf8JsonReader"/>, <c>System.Text.Json</c> garderait la dernière),
/// propriétés inconnues refusées, couleurs <c>#RRGGBB</c> opaques seulement, énumérations en casse exacte, nombres finis et bornés, contraste A5.
/// Refus intégral : un thème partiel n'existe jamais. Rien n'est interprété comme chemin, URI ou XAML.
/// </summary>
public static class ThemeFileCodec
{
    public const int MaxBytes = 64 * 1024;
    public const int MaxDepth = 4;
    public const int MaxNameLength = 64;

    private static readonly string[] RoleIds = Enum.GetValues<FolioRole>().Select(r => r.ToString().ToLowerInvariant()).ToArray();

    private static readonly string[] Reserved =
        new[] { "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$" }
            .Concat(Enumerable.Range(0, 10).SelectMany(i => new[] { "COM" + i, "LPT" + i }))
            .Concat(new[] { "COM¹", "COM²", "COM³", "LPT¹", "LPT²", "LPT³" })
            .ToArray();

    private static readonly JsonWriterOptions WriterOptions = new() { Indented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    // ---------- noms ----------

    /// <summary>
    /// Règle unique du nom de thème (fichier et magasin) : 1 à 64 caractères, sans espace en bordure, sans caractère de contrôle, de format ou de
    /// chemin (<c>/ \ : * ? " &lt; &gt; |</c>), sans point final, et pas un nom réservé Windows (même suivi d'une extension). Rend <c>"name"</c> ou nul.
    /// </summary>
    public static string? ValidateName(string? name)
    {
        if (name is not { Length: >= 1 and <= MaxNameLength }) return "name";
        if (name != name.Trim() || name.EndsWith('.')) return "name";
        foreach (var c in name)
        {
            if (c is '/' or '\\' or ':' or '*' or '?' or '"' or '<' or '>' or '|') return "name";
            var cat = char.GetUnicodeCategory(c);
            if (cat is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator
                or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned or UnicodeCategory.Surrogate) return "name";
        }
        var dot = name.IndexOf('.');
        var stem = (dot < 0 ? name : name[..dot]).TrimEnd().ToUpperInvariant();
        return Reserved.Contains(stem) ? "name" : null;
    }

    // ---------- lecture ----------

    public static ThemeParseResult TryParse(ReadOnlySpan<byte> data)
    {
        try { return Parse(data); }
        catch (ThemeRefusalException ex) { return ThemeParseResult.Refuse(ex.Rule, ex.Detail); }
        // Filet de sécurité : toute autre erreur du lecteur JSON est un refus, jamais une exception qui remonte.
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException or ArgumentException or OverflowException or DecoderFallbackException)
        { return ThemeParseResult.Refuse("syntax"); }
    }

    private sealed class ThemeRefusalException : Exception
    {
        public ThemeRefusalException(string rule, string detail = "") : base(rule) { Rule = rule; Detail = detail; }
        public string Rule { get; }
        public string Detail { get; }
    }

    private sealed class JsonNull { public static readonly JsonNull Value = new(); }

    private static ThemeParseResult Parse(ReadOnlySpan<byte> data)
    {
        if (data.Length > MaxBytes) throw new ThemeRefusalException("size");
        if (data.Length >= 2 && ((data[0] == 0xFF && data[1] == 0xFE) || (data[0] == 0xFE && data[1] == 0xFF))) throw new ThemeRefusalException("encoding");
        if (data.Length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF) data = data[3..];
        try { _ = new UTF8Encoding(false, true).GetCharCount(data); }
        catch (DecoderFallbackException) { throw new ThemeRefusalException("encoding"); }

        var reader = new Utf8JsonReader(data, new JsonReaderOptions { CommentHandling = JsonCommentHandling.Disallow, AllowTrailingCommas = false, MaxDepth = 64 });
        if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject) throw new ThemeRefusalException("syntax");
        var root = ReadObject(ref reader, 1, "");
        if (reader.Read()) throw new ThemeRefusalException("syntax");
        return Build(root);
    }

    private static Dictionary<string, object> ReadObject(ref Utf8JsonReader reader, int depth, string path)
    {
        if (depth > MaxDepth) throw new ThemeRefusalException("depth", path);
        var map = new Dictionary<string, object>(StringComparer.Ordinal);
        while (true)
        {
            if (!reader.Read()) throw new ThemeRefusalException("syntax");
            if (reader.TokenType == JsonTokenType.EndObject) return map;
            if (reader.TokenType != JsonTokenType.PropertyName) throw new ThemeRefusalException("syntax");
            var key = reader.GetString() ?? throw new ThemeRefusalException("syntax");
            var here = path.Length == 0 ? key : path + "." + key;
            if (map.ContainsKey(key)) throw new ThemeRefusalException("duplicate", here);
            if (!reader.Read()) throw new ThemeRefusalException("syntax");
            map[key] = reader.TokenType switch
            {
                JsonTokenType.StartObject => ReadObject(ref reader, depth + 1, here),
                JsonTokenType.String => reader.GetString() ?? throw new ThemeRefusalException("syntax"),
                JsonTokenType.Number => reader.TryGetDouble(out var d) && double.IsFinite(d) ? d : throw new ThemeRefusalException("number", here),
                JsonTokenType.True => true,
                JsonTokenType.False => false,
                JsonTokenType.Null => JsonNull.Value,
                _ => throw new ThemeRefusalException("type", here),   // tableaux : absents du format
            };
        }
    }

    // ---------- validation sémantique (ordre fixe : format, name, interface, folio, puis propriétés inconnues) ----------

    private static ThemeParseResult Build(Dictionary<string, object> root)
    {
        if (!root.TryGetValue("format", out var fmt)) throw new ThemeRefusalException("missing", "format");
        if (fmt is not string format) throw new ThemeRefusalException("type", "format");
        if (format != ThemeFile.FormatId)
        {
            const string prefix = "lammecad-theme/";
            if (format.StartsWith(prefix, StringComparison.Ordinal) && format.Length is > 15 and <= 24
                && format[prefix.Length..].All(char.IsAsciiDigit) && format[prefix.Length] != '0'
                && long.Parse(format[prefix.Length..], CultureInfo.InvariantCulture) > 1)
                throw new ThemeRefusalException("newer", format);
            throw new ThemeRefusalException("format", format.Length > 40 ? format[..40] : format);
        }

        if (!root.TryGetValue("name", out var nm)) throw new ThemeRefusalException("missing", "name");
        if (nm is not string name) throw new ThemeRefusalException("type", "name");
        if (ValidateName(name) != null) throw new ThemeRefusalException("name", "name");

        var iface = root.TryGetValue("interface", out var i) ? ReadInterface(i) : new InterfaceAppearance();
        var folio = root.TryGetValue("folio", out var f) ? ReadFolio(f) : new FolioAppearance();
        foreach (var k in root.Keys) if (k is not ("format" or "name" or "interface" or "folio")) throw new ThemeRefusalException("unknown", k);

        var theme = new ThemeFile(name, iface, folio);
        var warnings = CheckContrast(theme);
        return new ThemeParseResult(theme, null, warnings);
    }

    private static T ReadEnum<T>(object v, string path) where T : struct, Enum
    {
        if (v is not string s) throw new ThemeRefusalException("type", path);
        return Enum.GetNames<T>().Contains(s, StringComparer.Ordinal) ? Enum.Parse<T>(s) : throw new ThemeRefusalException("enum", path);
    }

    private static RgbColor ReadColor(object v, string path)
    {
        if (v is not string s) throw new ThemeRefusalException("type", path);
        return RgbColor.TryParse(s, out var c) ? c : throw new ThemeRefusalException("color", path);
    }

    private static double ReadNumber(object v, string path, Func<double, double> validated)
    {
        if (v is not double d) throw new ThemeRefusalException("type", path);
        return validated(d) == d ? d : throw new ThemeRefusalException("number", path);
    }

    private static InterfaceAppearance ReadInterface(object node)
    {
        if (node is not Dictionary<string, object> m) throw new ThemeRefusalException("type", "interface");
        var r = new InterfaceAppearance();
        if (m.TryGetValue("mode", out var v)) r = r with { Mode = ReadEnum<ThemeMode>(v, "interface.mode") };
        if (m.TryGetValue("accent", out v)) r = r with { Accent = ReadColor(v, "interface.accent") };
        if (m.TryGetValue("fontFamily", out v))
        {
            if (v is not string font) throw new ThemeRefusalException("type", "interface.fontFamily");
            if (new InterfaceAppearance(FontFamily: font).Validated().FontFamily != font || !font.All(IsPlainChar)) throw new ThemeRefusalException("font", "interface.fontFamily");
            r = r with { FontFamily = font };
        }
        if (m.TryGetValue("fontSize", out v)) r = r with { FontSize = ReadNumber(v, "interface.fontSize", d => new InterfaceAppearance(FontSize: d).Validated().FontSize) };
        if (m.TryGetValue("density", out v)) r = r with { Density = ReadEnum<Density>(v, "interface.density") };
        if (m.TryGetValue("scale", out v)) r = r with { Scale = ReadNumber(v, "interface.scale", d => new InterfaceAppearance(Scale: d).Validated().Scale) };
        if (m.TryGetValue("cornerRadius", out v)) r = r with { CornerRadius = ReadNumber(v, "interface.cornerRadius", d => new InterfaceAppearance(CornerRadius: d).Validated().CornerRadius) };
        if (m.TryGetValue("icons", out v)) r = r with { Icons = ReadEnum<IconStyle>(v, "interface.icons") };
        foreach (var k in m.Keys)
            if (k is not ("mode" or "accent" or "fontFamily" or "fontSize" or "density" or "scale" or "cornerRadius" or "icons")) throw new ThemeRefusalException("unknown", "interface." + k);
        return r;
    }

    private static bool IsPlainChar(char c) =>
        char.GetUnicodeCategory(c) is not (UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator
            or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned or UnicodeCategory.Surrogate);

    private static FolioAppearance ReadFolio(object node)
    {
        if (node is not Dictionary<string, object> m) throw new ThemeRefusalException("type", "folio");
        var source = FolioSource.FollowInterface;
        string? presetId = null;
        FolioOverrides? overrides = null;
        if (m.TryGetValue("source", out var v)) source = ReadEnum<FolioSource>(v, "folio.source");
        if (m.TryGetValue("presetId", out v))
        {
            if (v is not string id) throw new ThemeRefusalException("type", "folio.presetId");
            presetId = id;
        }
        if (m.TryGetValue("overrides", out v))
        {
            if (v is not Dictionary<string, object> o) throw new ThemeRefusalException("type", "folio.overrides");
            var ov = new FolioOverrides();
            foreach (var role in Enum.GetValues<FolioRole>())
                if (o.TryGetValue(role.ToString().ToLowerInvariant(), out var c)) ov = ov.With(role, ReadColor(c, "folio.overrides." + role.ToString().ToLowerInvariant()));
            foreach (var k in o.Keys) if (!RoleIds.Contains(k, StringComparer.Ordinal)) throw new ThemeRefusalException("unknown", "folio.overrides." + k);
            overrides = ov.IsEmpty ? null : ov;
        }
        foreach (var k in m.Keys) if (k is not ("source" or "presetId" or "overrides")) throw new ThemeRefusalException("unknown", "folio." + k);
        if (source == FolioSource.Preset ? FolioPresets.Find(presetId) == null : presetId != null) throw new ThemeRefusalException("preset", "folio.presetId");
        return new FolioAppearance(source, source == FolioSource.Preset ? presetId : null, overrides);
    }

    /// <summary>A5 : refus sous 1,5:1 (dessin invisible) ; entre 1,5:1 et le seuil de lisibilité, avertissement. Mode système : palettes claire et sombre.</summary>
    private static IReadOnlyList<ContrastIssue> CheckContrast(ThemeFile theme)
    {
        var appearance = theme.ToAppearance();
        var refusals = FolioContrast.RefusalsAcrossModes(appearance, theme.Interface.Mode);
        if (refusals.Count > 0) throw new ThemeRefusalException("contrast", refusals[0].Pair);
        var modes = theme.Interface.Mode == ThemeMode.System ? new[] { ThemeMode.Light, ThemeMode.Dark } : new[] { theme.Interface.Mode };
        var warnings = new List<ContrastIssue>();
        foreach (var mode in modes)
            foreach (var w in FolioContrast.Evaluate(AppearanceComposer.Folio(appearance, mode)).Warnings)
                if (!warnings.Any(x => x.Pair == w.Pair)) warnings.Add(w);
        return warnings;
    }

    // ---------- écriture canonique ----------

    /// <summary>Réécriture canonique : JSON indenté (LF), propriétés dans l'ordre du format, valeurs nulles et surcharges vides omises, UTF-8 sans BOM, LF final.</summary>
    public static byte[] Serialize(ThemeFile theme)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms, WriterOptions))
        {
            w.WriteStartObject();
            w.WriteString("format", ThemeFile.FormatId);
            w.WriteString("name", theme.Name);
            var i = theme.Interface;
            w.WriteStartObject("interface");
            w.WriteString("mode", i.Mode.ToString());
            if (i.Accent is { } accent) w.WriteString("accent", accent.ToString());
            if (i.FontFamily != null) w.WriteString("fontFamily", i.FontFamily);
            w.WriteNumber("fontSize", i.FontSize);
            w.WriteString("density", i.Density.ToString());
            w.WriteNumber("scale", i.Scale);
            w.WriteNumber("cornerRadius", i.CornerRadius);
            w.WriteString("icons", i.Icons.ToString());
            w.WriteEndObject();
            var f = theme.Folio;
            w.WriteStartObject("folio");
            w.WriteString("source", f.Source.ToString());
            if (f.PresetId != null) w.WriteString("presetId", f.PresetId);
            if (f.Overrides is { IsEmpty: false } ov)
            {
                w.WriteStartObject("overrides");
                foreach (var role in Enum.GetValues<FolioRole>())
                    if (Get(ov, role) is { } c) w.WriteString(role.ToString().ToLowerInvariant(), c.ToString());
                w.WriteEndObject();
            }
            w.WriteEndObject();
            w.WriteEndObject();
        }
        var text = Encoding.UTF8.GetString(ms.ToArray()).Replace("\r\n", "\n") + "\n";
        return new UTF8Encoding(false).GetBytes(text);
    }

    private static RgbColor? Get(FolioOverrides o, FolioRole role) => role switch
    {
        FolioRole.Background => o.Background, FolioRole.Paper => o.Paper, FolioRole.Ink => o.Ink, FolioRole.Wire => o.Wire,
        FolioRole.Grid => o.Grid, FolioRole.Accent => o.Accent, FolioRole.Pin => o.Pin, FolioRole.Muted => o.Muted,
        _ => null,
    };
}
