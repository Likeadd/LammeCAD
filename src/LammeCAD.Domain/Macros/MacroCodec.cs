using System.Globalization;
using System.Text;
using System.Text.Json;
using LammeCAD.Domain.Clipboard;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;

namespace LammeCAD.Domain.Macros;

/// <summary>
/// Fichier <c>.vmacro</c> (spec 20 § 2) : <c>{ "format": "lammecad.macro", "version": 1, "header": {…}, "fragment": &lt;enveloppe lammecad.fragment&gt;, "logic": {…} }</c>.
/// Entrée non fiable : refus intégral avec message, jamais d'exception. Le fragment est validé une seule fois, par <see cref="ClipboardCodec.TryDecode"/> ;
/// la partie logique (borniers, bornes, câbles, âmes) est bornée et ne peut viser que le contenu de la macro.
/// </summary>
public static class MacroCodec
{
    public const string EnvelopeFormat = "lammecad.macro";
    public const int Version = 1, MaxBytes = ClipboardCodec.MaxBytes + 256 * 1024, MaxDepth = ClipboardCodec.MaxDepth + 1;
    public const int MaxStrips = 64, MaxTerminals = 1000, MaxCables = 64, MaxCores = 1000, MaxLevels = 16;

    private static readonly JsonSerializerOptions Options = new(DomainJson.Options) { MaxDepth = ClipboardCodec.MaxDepth };

    /// <summary>Octets UTF-8 de l'enveloppe (déterministe). En-tête invalide = erreur de programmation : <see cref="ArgumentException"/>.</summary>
    public static byte[] Encode(Macro macro)
    {
        ArgumentNullException.ThrowIfNull(macro);
        ArgumentNullException.ThrowIfNull(macro.Fragment);
        ArgumentNullException.ThrowIfNull(macro.Logic);
        if (MacroRules.ValidateHeader(macro.Header) is { } bad) throw new ArgumentException(bad, nameof(macro));
        if (macro.IsMultiFolio && MacroRules.ValidatePages(macro.Fragment, macro.Pages) is { } badPages) throw new ArgumentException(badPages, nameof(macro));
        if (MacroRules.ValidateOptions(macro.Options) is { } badOptions) throw new ArgumentException(badOptions, nameof(macro));
        var h = macro.Header;
        var fragment = ClipboardCodec.Encode(macro.Fragment);
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            w.WriteString("format", EnvelopeFormat);
            w.WriteNumber("version", Version);
            w.WritePropertyName("header");
            w.WriteStartObject();
            w.WriteString("name", h.Name);
            w.WriteString("description", h.Description);
            w.WriteString("category", h.Category);
            w.WriteString("createdUtc", h.CreatedUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
            w.WritePropertyName("insertionPoint");
            w.WriteStartObject();
            w.WriteNumber("x", h.InsertionPoint.X);
            w.WriteNumber("y", h.InsertionPoint.Y);
            w.WriteEndObject();
            w.WriteBoolean("renumberTags", h.RenumberTags);
            w.WritePropertyName("variables");
            w.WriteStartArray();
            foreach (var v in h.Variables)
            {
                w.WriteStartObject();
                w.WriteString("name", v.Name);
                w.WriteString("label", v.Label);
                w.WriteString("default", v.Default);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            // V6 : écrits seulement s'ils sont renseignés (octets et empreintes des macros existantes inchangés)
            if (h.Family.Length > 0) w.WriteString("family", h.Family);
            if (h.Filters.Count > 0)
            {
                w.WritePropertyName("filters");
                w.WriteStartArray();
                foreach (var f in h.Filters) w.WriteStringValue(f);
                w.WriteEndArray();
            }
            w.WriteEndObject();
            w.WritePropertyName("fragment");
            w.WriteRawValue(fragment, skipInputValidation: true);
            w.WritePropertyName("logic");
            w.WriteStartObject();
            WriteList(w, "strips", macro.Logic.Strips);
            WriteList(w, "terminals", macro.Logic.Terminals);
            WriteList(w, "cables", macro.Logic.Cables);
            WriteList(w, "cores", macro.Logic.Cores);
            w.WriteEndObject();
            if (macro.IsMultiFolio)   // absent d'une macro à un folio : octets et empreintes des macros existantes inchangés
            {
                w.WritePropertyName("pages");
                w.WriteStartArray();
                foreach (var pg in macro.Pages)
                {
                    w.WriteStartObject();
                    w.WriteString("folio", pg.Folio.ToString());
                    w.WriteString("name", pg.Name);
                    w.WriteString("title", pg.Title);
                    w.WriteEndObject();
                }
                w.WriteEndArray();
            }
            if (macro.Options.Count > 0)
            {
                w.WritePropertyName("options");
                w.WriteStartArray();
                foreach (var o in macro.Options)
                {
                    w.WriteStartObject();
                    w.WriteString("name", o.Name);
                    w.WriteNumber("x", o.Position.X);
                    w.WriteNumber("y", o.Position.Y);
                    w.WriteString("filter", o.Filter);
                    w.WriteEndObject();
                }
                w.WriteEndArray();
            }
            w.WriteEndObject();
        }
        return ms.ToArray();
    }

    private static void WriteList<T>(Utf8JsonWriter w, string name, ValueList<T> items) where T : Entity
    {
        w.WritePropertyName(name);
        w.WriteStartArray();
        foreach (var e in items) JsonSerializer.Serialize<Entity>(w, e, Options);
        w.WriteEndArray();
    }

    /// <summary>Décode et valide ; refus = message, rien n'est retenu.</summary>
    public static Result<Macro, string> TryDecode(ReadOnlySpan<byte> data)
    {
        if (data.Length > MaxBytes) return Fail($"macro trop volumineuse ({data.Length} octets > {MaxBytes})");
        if (!System.Text.Unicode.Utf8.IsValid(data)) return Fail("texte UTF-8 invalide");
        JsonDocument doc;
        try { doc = JsonDocument.Parse(data.ToArray(), new JsonDocumentOptions { MaxDepth = MaxDepth }); }
        catch (JsonException ex) { return Fail("JSON illisible : " + ex.Message); }
        using (doc)
        {
            try { return Read(doc.RootElement); }
            catch (Exception ex) when (ex is InvalidOperationException or FormatException or ArgumentException or InvalidDataException
                                           or JsonException or NotSupportedException or OverflowException)
            {
                return Fail("macro illisible : " + ex.Message);
            }
        }
    }

    private static Result<Macro, string> Read(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object) return Fail("enveloppe absente");
        if (!root.TryGetProperty("format", out var fmt) || fmt.ValueKind != JsonValueKind.String || fmt.GetString() != EnvelopeFormat)
            return Fail("format de macro absent ou inconnu");
        if (!root.TryGetProperty("version", out var ver) || ver.ValueKind != JsonValueKind.Number || !ver.TryGetInt32(out int version))
            return Fail("version de macro absente");
        if (version > Version) return Fail("macro d'une version plus récente");
        if (version != Version) return Fail($"version de macro non prise en charge : {version}");

        if (!root.TryGetProperty("header", out var h) || h.ValueKind != JsonValueKind.Object) return Fail("en-tête absent");
        var header = ReadHeader(h, out var headerError);
        if (header == null) return Fail(headerError!);

        if (!root.TryGetProperty("fragment", out var frag) || frag.ValueKind != JsonValueKind.Object) return Fail("fragment absent ou invalide");
        var fr = ClipboardCodec.TryDecode(Encoding.UTF8.GetBytes(frag.GetRawText()));
        if (!fr.IsOk) return Fail("fragment : " + fr.Error);
        var fragment = fr.Value!;

        if (!root.TryGetProperty("logic", out var lg) || lg.ValueKind != JsonValueKind.Object) return Fail("partie logique absente");
        if (Scan(lg) is { } scan) return Fail("partie logique : " + scan);
        var strips = ReadList<TerminalStrip>(lg, "strips", MaxStrips, out var e1);
        if (e1 != null) return Fail(e1);
        var terms = ReadList<Terminal>(lg, "terminals", MaxTerminals, out var e2);
        if (e2 != null) return Fail(e2);
        var cables = ReadList<Cable>(lg, "cables", MaxCables, out var e3);
        if (e3 != null) return Fail(e3);
        var cores = ReadList<CableCore>(lg, "cores", MaxCores, out var e4);
        if (e4 != null) return Fail(e4);
        var logic = new MacroLogic(strips, terms, cables, cores);
        if (ValidateLogic(fragment, logic) is { } bad) return Fail("partie logique : " + bad);
        var pages = ValueList<MacroPage>.Empty;
        if (root.TryGetProperty("pages", out var pg))
        {
            pages = ReadPages(pg, out var pe);
            if (pe != null) return Fail(pe);
            if (pages.Count > 0 && pages.Count < 2) pages = ValueList<MacroPage>.Empty;   // une seule page = macro à un folio
            if (MacroRules.ValidatePages(fragment, pages) is { } badPages) return Fail("pages : " + badPages);
        }
        var options = ValueList<MacroOptionPoint>.Empty;
        if (root.TryGetProperty("options", out var op))
        {
            if (op.ValueKind != JsonValueKind.Array || op.GetArrayLength() > MacroRules.MaxOptions) return Fail($"points d'option invalides ({MacroRules.MaxOptions} au plus)");
            var list = new List<MacroOptionPoint>();
            foreach (var o in op.EnumerateArray())
            {
                if (o.ValueKind != JsonValueKind.Object || !o.TryGetProperty("name", out var on) || on.ValueKind != JsonValueKind.String
                    || !o.TryGetProperty("x", out var ox) || !ox.TryGetDouble(out var x) || !o.TryGetProperty("y", out var oy) || !oy.TryGetDouble(out var y)
                    || !o.TryGetProperty("filter", out var of) || of.ValueKind != JsonValueKind.String)
                    return Fail("point d'option incomplet");
                list.Add(new MacroOptionPoint(on.GetString()!, new Point2(x, y), of.GetString()!));
            }
            options = list.ToValueList();
            if (MacroRules.ValidateOptions(options) is { } badOptions) return Fail(badOptions);
        }
        return Result<Macro, string>.Ok(new Macro(header, fragment, logic) { Pages = pages, Options = options });
    }

    private static ValueList<MacroPage> ReadPages(JsonElement arr, out string? error)
    {
        error = null;
        if (arr.ValueKind != JsonValueKind.Array) { error = "pages invalides"; return ValueList<MacroPage>.Empty; }
        if (arr.GetArrayLength() > MacroRules.MaxPages) { error = $"plus de {MacroRules.MaxPages} folios dans la macro"; return ValueList<MacroPage>.Empty; }
        var list = new List<MacroPage>();
        foreach (var p in arr.EnumerateArray())
        {
            string? Field(string n) => p.ValueKind == JsonValueKind.Object && p.TryGetProperty(n, out var f) && f.ValueKind == JsonValueKind.String ? f.GetString() : null;
            if (Field("folio") is not { } folio || !Guid.TryParse(folio, out var g) || Field("name") is not { } name || Field("title") is not { } title)
            { error = "page de macro incomplète"; return ValueList<MacroPage>.Empty; }
            list.Add(new MacroPage(new EntityId(g), name, title));
        }
        return list.ToValueList();
    }

    private static MacroHeader? ReadHeader(JsonElement h, out string? error)
    {
        error = null;
        string? Text(string name) => h.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        if (Text("name") is not { } name) { error = "nom de la macro absent ou invalide"; return null; }
        if (Text("category") is not { } category) { error = "catégorie de la macro absente ou invalide"; return null; }
        if (Text("description") is not { } description) { error = "description de la macro absente ou invalide"; return null; }
        if (Text("createdUtc") is not { } created
            || !DateTimeOffset.TryParse(created, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var when))
        { error = "date de création absente ou invalide"; return null; }
        if (!h.TryGetProperty("insertionPoint", out var ip) || ip.ValueKind != JsonValueKind.Object
            || !ip.TryGetProperty("x", out var x) || x.ValueKind != JsonValueKind.Number || !x.TryGetDouble(out var px)
            || !ip.TryGetProperty("y", out var y) || y.ValueKind != JsonValueKind.Number || !y.TryGetDouble(out var py))
        { error = "point d'insertion absent ou invalide"; return null; }
        if (!h.TryGetProperty("renumberTags", out var rn) || rn.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
        { error = "règle de repérage absente ou invalide"; return null; }
        if (!h.TryGetProperty("variables", out var vars) || vars.ValueKind != JsonValueKind.Array) { error = "variables absentes ou invalides"; return null; }
        if (vars.GetArrayLength() > MacroRules.MaxVariables) { error = $"plus de {MacroRules.MaxVariables} variables"; return null; }
        var list = new List<MacroVariable>();
        foreach (var v in vars.EnumerateArray())
        {
            string? Field(string n) => v.ValueKind == JsonValueKind.Object && v.TryGetProperty(n, out var f) && f.ValueKind == JsonValueKind.String ? f.GetString() : null;
            if (Field("name") is not { } vn || Field("label") is not { } vl || Field("default") is not { } vd) { error = "variable incomplète"; return null; }
            list.Add(new MacroVariable(vn, vl, vd));
        }
        var family = "";
        if (h.TryGetProperty("family", out var fam))
        {
            if (fam.ValueKind != JsonValueKind.String) { error = "famille de variantes invalide"; return null; }
            family = fam.GetString()!;
        }
        var filters = new List<string>();
        if (h.TryGetProperty("filters", out var fl))
        {
            if (fl.ValueKind != JsonValueKind.Array || fl.GetArrayLength() > MacroRules.MaxFilters) { error = $"filtres invalides ({MacroRules.MaxFilters} au plus)"; return null; }
            foreach (var f in fl.EnumerateArray())
            {
                if (f.ValueKind != JsonValueKind.String) { error = "filtre invalide"; return null; }
                filters.Add(f.GetString()!);
            }
        }
        var header = new MacroHeader(name, description, category, when.ToUniversalTime(), new Point2(px, py), rn.GetBoolean(), list.ToValueList())
        { Family = family, Filters = filters.ToValueList() };
        error = MacroRules.ValidateHeader(header);
        return error == null ? header : null;
    }

    private static ValueList<T> ReadList<T>(JsonElement logic, string name, int max, out string? error) where T : Entity
    {
        error = null;
        if (!logic.TryGetProperty(name, out var arr) || arr.ValueKind != JsonValueKind.Array) { error = $"liste « {name} » absente"; return ValueList<T>.Empty; }
        if (arr.GetArrayLength() > max) { error = $"plus de {max} éléments dans « {name} »"; return ValueList<T>.Empty; }
        var list = new List<T>();
        foreach (var item in arr.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) { error = $"élément invalide dans « {name} »"; return ValueList<T>.Empty; }
            var e = item.Deserialize<Entity>(Options);
            if (e is not T t || e.GetType() != typeof(T)) { error = $"type non autorisé dans « {name} » : {e?.GetType().Name ?? "nul"}"; return ValueList<T>.Empty; }
            list.Add(t);
        }
        return list.ToValueList();
    }

    /// <summary>Chaînes (valeurs et noms) ≤ <see cref="ClipboardCodec.MaxString"/>, nombres finis.</summary>
    private static string? Scan(JsonElement e)
    {
        switch (e.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var p in e.EnumerateObject())
                {
                    if (p.Name.Length > ClipboardCodec.MaxString) return $"nom de propriété de plus de {ClipboardCodec.MaxString} caractères";
                    if (Scan(p.Value) is { } m) return m;
                }
                return null;
            case JsonValueKind.Array:
                foreach (var x in e.EnumerateArray()) if (Scan(x) is { } m) return m;
                return null;
            case JsonValueKind.String:
                return e.GetString()!.Length > ClipboardCodec.MaxString ? $"chaîne de plus de {ClipboardCodec.MaxString} caractères" : null;
            case JsonValueKind.Number:
                return e.TryGetDouble(out var d) && double.IsFinite(d) ? null : "nombre non fini";
            default:
                return null;
        }
    }

    /// <summary>
    /// Règles de la partie logique (spec 20 § 2) : identifiants uniques (avec le fragment), champs non nuls, 1-16 niveaux, valeurs
    /// finies et positives, références internes seulement. Motif du refus, nul si valide. Aussi appliquée par la création.
    /// </summary>
    public static string? ValidateLogic(ClipboardFragment fragment, MacroLogic logic)
    {
        ArgumentNullException.ThrowIfNull(fragment);
        ArgumentNullException.ThrowIfNull(logic);
        if (logic.Strips.Count > MaxStrips || logic.Terminals.Count > MaxTerminals || logic.Cables.Count > MaxCables || logic.Cores.Count > MaxCores)
            return "trop d'objets logiques";
        var ids = fragment.Items.Select(i => i.Id).Concat(fragment.Components.Select(c => c.Id)).ToHashSet();
        foreach (var e in logic.All())
        {
            if (e == null) return "objet nul";
            if (!ids.Add(e.Id)) return $"identifiant en double : {e.Id}";
        }
        var symbols = fragment.Items.OfType<SymbolInstance>().Select(s => s.Id).ToHashSet();
        var wires = fragment.Items.OfType<Wire>().Select(w => w.Id).ToHashSet();
        var comps = fragment.Components.Select(c => c.Id).ToHashSet();
        var strips = logic.Strips.Select(s => s.Id).ToHashSet();
        var cables = logic.Cables.Select(c => c.Id).ToHashSet();
        bool LinkOk(SymbolLink? l) => l == null || (l.Pin != null && symbols.Contains(l.Symbol));
        // textes de la partie logique : aucun caractère de contrôle ni de format (U+2060 réservé aux repères provisoires), repères bornés (I3)
        static bool Clean(string? v) => v == null || !v.Any(MacroRules.IsForbidden);
        static bool CleanMap(ValueMap m) => m.All(kv => Clean(kv.Key) && Clean(kv.Value));
        static bool TagOk(string tag) => Clean(tag) && tag.Length <= Tagging.ManualWireNumber.MaxLength;
        foreach (var s in logic.Strips)
        {
            if (s.Tag == null || s.Location == null || s.Description == null || s.FirstNumber == null) return $"bornier incomplet : {s.Id}";
            if (s.MateId is { } m && !strips.Contains(m)) return $"connecteur apparié hors macro : {s.Id}";
            if (!Enum.IsDefined(s.Kind) || !Enum.IsDefined(s.Gender)) return $"bornier : genre inconnu : {s.Id}";
            if (!TagOk(s.Tag) || !Clean(s.Location) || !Clean(s.Description) || !Clean(s.FirstNumber) || !CleanMap(s.Attributes))
                return $"bornier : caractère interdit ou repère trop long : {s.Id}";
            if (s.FirstLevel == null || !TagOk(s.FirstLevel) || !Enum.IsDefined(s.LevelOrder)) return $"bornier : étages invalides : {s.Id}";
        }
        foreach (var t in logic.Terminals)
        {
            if (t.Number == null || t.Levels.Count is < 1 or > MaxLevels) return $"borne invalide : {t.Id}";
            if (!strips.Contains(t.StripId)) return $"borne d'un bornier hors macro : {t.Id}";
            if (!Enum.IsDefined(t.Kind)) return $"borne : type inconnu : {t.Id}";
            if (!TagOk(t.Number) || !Clean(t.ArticleRef) || !CleanMap(t.Attributes)) return $"borne : caractère interdit ou numéro trop long : {t.Id}";
            if (t.BridgeRanksLeft is < 1 or > BridgeSlots.MaxRank || t.BridgeRanksRight is < 1 or > BridgeSlots.MaxRank || t.MaxWiresPerSide is < 0 or > Terminal.MaxWiresLimit)
                return $"borne : rangs de pont ou fils par côté hors bornes : {t.Id}";
            foreach (var lv in t.Levels)
            {
                if (lv?.Name == null || lv.Bridge == null || lv.Jumper == null) return $"niveau de borne incomplet : {t.Id}";
                if (!LinkOk(lv.Symbol)) return $"niveau de borne lié hors macro : {t.Id}";
                if (!Clean(lv.Name) || !Clean(lv.Bridge) || !Clean(lv.Jumper) || !Clean(lv.Symbol?.Pin)) return $"niveau de borne : caractère interdit : {t.Id}";
                if (!CleanMap(lv.ExtraBridges) || lv.ExtraBridges.Keys.Any(k => k == BridgeSlots.Default || !BridgeSlots.TryParse(k, out _, out _)))
                    return $"niveau de borne : emplacement de pont invalide : {t.Id}";
            }
        }
        foreach (var c in logic.Cables)
        {
            if (c.Tag == null || c.Reference == null || c.Type == null) return $"câble incomplet : {c.Id}";
            if (c.CoreCount is < 1 or > MaxCores || c.CrossSection < 0 || c.Length < 0) return $"câble invalide : {c.Id}";
            if (c.From is { } f && !strips.Contains(f) && !comps.Contains(f)) return $"extrémité de câble hors macro : {c.Id}";
            if (c.To is { } to && !strips.Contains(to) && !comps.Contains(to)) return $"extrémité de câble hors macro : {c.Id}";
            if (!TagOk(c.Tag) || !Clean(c.Reference) || !Clean(c.Type) || !CleanMap(c.Attributes)) return $"câble : caractère interdit ou repère trop long : {c.Id}";
        }
        var coreCount = logic.Cables.ToDictionary(c => c.Id, c => c.CoreCount);
        var indices = new HashSet<(EntityId, int)>();
        foreach (var k in logic.Cores)
        {
            if (coreCount.TryGetValue(k.CableId, out var cc) && (k.Index > cc || !indices.Add((k.CableId, k.Index)))) return $"âme d'indice invalide ou en double : {k.Id}";
            if (k.Color == null || k.Marking == null || k.CrossSection < 0 || k.Index < 1) return $"âme invalide : {k.Id}";
            if (!cables.Contains(k.CableId)) return $"âme d'un câble hors macro : {k.Id}";
            if (k.Wire is { } w && !wires.Contains(w)) return $"âme reliée à un fil hors macro : {k.Id}";
            if (!LinkOk(k.From) || !LinkOk(k.To)) return $"âme raccordée hors macro : {k.Id}";
            if (!Clean(k.Color) || !Clean(k.Marking) || !Clean(k.From?.Pin) || !Clean(k.To?.Pin)) return $"âme : caractère interdit : {k.Id}";
        }
        return null;
    }

    private static Result<Macro, string> Fail(string message) => Result<Macro, string>.Fail(message);
}
