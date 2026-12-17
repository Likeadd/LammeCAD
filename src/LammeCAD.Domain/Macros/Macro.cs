using System.Globalization;
using System.Text.RegularExpressions;
using LammeCAD.Domain.Clipboard;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Tagging;

namespace LammeCAD.Domain.Macros;

/// <summary>Variable d'une macro (spec 20 § 1) : jeton <c>{{Name}}</c> remplacé à l'insertion par la valeur saisie, sinon <see cref="Default"/>.</summary>
public sealed record MacroVariable(string Name, string Label, string Default);

/// <summary>
/// En-tête d'une macro : nom (1-64), description (≤ 1 024), catégorie (≤ 64), date (UTC), point d'insertion (mm, repère du folio source),
/// règle de repérage (<see cref="RenumberTags"/> : tous les équipements reçoivent les prochains repères libres) et variables.
/// </summary>
public sealed record MacroHeader(string Name, string Description, string Category, DateTimeOffset CreatedUtc, Point2 InsertionPoint, bool RenumberTags,
    ValueList<MacroVariable> Variables)
{
    /// <summary>Famille de variantes (V6) : les macros d'une même famille s'échangent sur une occurrence posée ; vide = aucune.</summary>
    public string Family { get; init; } = "";

    /// <summary>Filtres (V6, par exemple « puissance ») : seules les macros portant le filtre choisi sont proposées ; jamais dans l'empreinte.</summary>
    public ValueList<string> Filters { get; init; } = ValueList<string>.Empty;
}

/// <summary>
/// Point d'option d'une macro (V6) : emplacement nommé (mm, repère de la macro) où une sous-macro peut être posée après la macro principale ;
/// <see cref="Filter"/> restreint les sous-macros proposées (vide = toutes).
/// </summary>
public sealed record MacroOptionPoint(string Name, Point2 Position, string Filter = "");

/// <summary>Objets logiques emportés par la macro, tous rattachés au contenu dessiné (spec 20 § 1).</summary>
public sealed record MacroLogic(ValueList<TerminalStrip> Strips, ValueList<Terminal> Terminals, ValueList<Cable> Cables, ValueList<CableCore> Cores)
{
    public static MacroLogic Empty { get; } = new(ValueList<TerminalStrip>.Empty, ValueList<Terminal>.Empty, ValueList<Cable>.Empty, ValueList<CableCore>.Empty);

    public IEnumerable<Entity> All() => Strips.Cast<Entity>().Concat(Terminals).Concat(Cables).Concat(Cores);
}

/// <summary>
/// Page d'une macro multi-folios (P24) : folio source (les entités du fragment dont <c>FolioId</c> est ce folio forment la page), nom et titre
/// du folio créé à l'insertion. La première page est posée sur le folio choisi, les suivantes sur des folios créés à la suite.
/// </summary>
public sealed record MacroPage(EntityId Folio, string Name, string Title);

/// <summary>
/// Macro : schéma type réutilisable (fragment ADR-0016 + objets logiques + variables + point d'insertion).
/// <see cref="Pages"/> : vide = un seul folio (cas historique, octets inchangés) ; deux pages ou plus = macro multi-folios (P24).
/// </summary>
public sealed record Macro(MacroHeader Header, ClipboardFragment Fragment, MacroLogic Logic)
{
    public ValueList<MacroPage> Pages { get; init; } = ValueList<MacroPage>.Empty;

    /// <summary>Vrai pour une macro répartie sur plusieurs folios.</summary>
    public bool IsMultiFolio => Pages.Count > 1;

    /// <summary>Points d'option (V6) : vide pour une macro classique (octets et empreinte inchangés).</summary>
    public ValueList<MacroOptionPoint> Options { get; init; } = ValueList<MacroOptionPoint>.Empty;
}

/// <summary>Règles pures des variables et des repères de macro (spec 20 § 1 et § 4).</summary>
public static partial class MacroRules
{
    public const int MaxVariables = 16, MaxVariableName = 32, MaxVariableLabel = 64, MaxVariableValue = 128;
    public const int MaxName = 64, MaxCategory = 64, MaxDescription = 1024;
    public const int MaxPages = 32, MaxPageName = 64, MaxPageTitle = 256;
    public const int MaxFamily = 64, MaxFilters = 16, MaxFilter = 32, MaxOptions = 16, MaxOptionName = 32;

    /// <summary>
    /// Empreinte (32 hexadécimaux) de ce que la macro pose : contenu dessiné, partie logique, pages, variables (et défauts), point d'insertion, règle de repérage.
    /// Nom, catégorie, description et date n'y entrent pas : renommer ou décrire une macro ne rend pas ses occurrences obsolètes. Lie une occurrence à sa version.
    /// </summary>
    public static string Fingerprint(Macro macro)
    {
        ArgumentNullException.ThrowIfNull(macro);
        var neutral = macro with { Header = macro.Header with { Name = "-", Description = "", Category = "", CreatedUtc = DateTimeOffset.UnixEpoch, Family = "", Filters = ValueList<string>.Empty }, Options = ValueList<MacroOptionPoint>.Empty };
        var hash = System.Security.Cryptography.SHA256.HashData(WithoutV6Defaults(MacroCodec.Encode(neutral)));
        return Convert.ToHexString(hash, 0, 16).ToLowerInvariant();
    }

    /// <summary>
    /// Champs ajoutés aux bornes et borniers par la V6 (ADR-0023), retirés des octets hachés quand ils valent leur défaut : une macro antérieure
    /// garde exactement son empreinte et ses occurrences ne deviennent pas « à mettre à jour » (revue lots 2-4 M1). Retrait textuel sur la
    /// sortie compacte de l'encodeur (jamais de réécriture du JSON, qui changerait l'échappement) ; un tel motif ne peut pas figurer dans une
    /// chaîne, où les guillemets sont échappés.
    /// </summary>
    private static readonly string[] V6Defaults =
    {
        ",\"FirstLevel\":\"\"", ",\"LevelOrder\":\"PerTerminal\"", ",\"BridgeRanksLeft\":1", ",\"BridgeRanksRight\":1",
        ",\"MaxWiresPerSide\":0", ",\"ExtraBridges\":{}",
    };

    private static byte[] WithoutV6Defaults(byte[] encoded)
    {
        var text = System.Text.Encoding.UTF8.GetString(encoded);
        var stripped = text;
        foreach (var d in V6Defaults)
            stripped = System.Text.RegularExpressions.Regex.Replace(stripped, System.Text.RegularExpressions.Regex.Escape(d) + "(?=[,}])", "");
        return ReferenceEquals(stripped, text) || stripped == text ? encoded : System.Text.Encoding.UTF8.GetBytes(stripped);
    }

    /// <summary>Motif du refus des pages d'une macro (nul si valides ou si la macro n'a qu'un folio) : bornes, caractères, unicité, entités rattachées à une page.</summary>
    public static string? ValidatePages(ClipboardFragment fragment, ValueList<MacroPage> pages)
    {
        ArgumentNullException.ThrowIfNull(fragment);
        if (pages.Count == 0) return null;
        if (pages.Count > MaxPages) return $"plus de {MaxPages} folios dans la macro";
        var ids = new HashSet<EntityId>();
        foreach (var p in pages)
        {
            if (p?.Name == null || p.Title == null) return "page de macro incomplète";
            if (p.Name.Length > MaxPageName || p.Title.Length > MaxPageTitle) return "nom ou titre de page trop long";
            if (!Clean(p.Name) || !Clean(p.Title)) return "page de macro : caractère de contrôle interdit";
            if (!ids.Add(p.Folio)) return "page de macro en double";
        }
        return fragment.Items.Any(i => !ids.Contains(i.FolioId)) ? "entité rattachée à un folio absent des pages" : null;
    }

    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9_]{0,31}$", RegexOptions.CultureInvariant)]
    private static partial Regex NameRegex();

    [GeneratedRegex(@"\{\{([A-Za-z][A-Za-z0-9_]{0,31})\}\}", RegexOptions.CultureInvariant)]
    private static partial Regex TokenRegex();

    /// <summary>Caractère interdit : contrôle ou format (U+2060 compris, réservé aux repères provisoires).</summary>
    public static bool IsForbidden(char c) => char.IsControl(c) || CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.Format;

    private static bool Clean(string s) => !s.Any(IsForbidden);

    /// <summary>Motif du refus d'une valeur de variable (nul si valide).</summary>
    public static string? ValidateValue(string? value) =>
        value == null ? "valeur nulle"
        : value.Length > MaxVariableValue ? $"valeur de variable : {MaxVariableValue} caractères au plus"
        : !Clean(value) ? "valeur de variable : caractère de contrôle interdit" : null;

    /// <summary>Motif du refus d'un en-tête (nul si valide).</summary>
    public static string? ValidateHeader(MacroHeader? h)
    {
        if (h?.Name == null || h.Description == null || h.Category == null) return "en-tête incomplet";
        if (h.Name.Trim().Length == 0 || h.Name.Length > MaxName) return $"nom de la macro : 1 à {MaxName} caractères, non vide";
        if (h.Category.Length > MaxCategory) return $"catégorie de la macro : {MaxCategory} caractères au plus";
        if (h.Description.Length > MaxDescription) return $"description de la macro : {MaxDescription} caractères au plus";
        if (!Clean(h.Name) || !Clean(h.Category) || !Clean(h.Description)) return "en-tête : caractère de contrôle interdit";
        if (!(double.IsFinite(h.InsertionPoint.X) && double.IsFinite(h.InsertionPoint.Y)
              && Math.Abs(h.InsertionPoint.X) <= ClipboardCodec.MaxCoordinate && Math.Abs(h.InsertionPoint.Y) <= ClipboardCodec.MaxCoordinate))
            return "point d'insertion non fini ou hors limites";
        var vars = h.Variables;
        if (vars.Count > MaxVariables) return $"plus de {MaxVariables} variables";
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var v in vars)
        {
            if (v?.Name == null || v.Label == null || v.Default == null) return "variable incomplète";
            if (!NameRegex().IsMatch(v.Name)) return $"nom de variable invalide : « {Short(v.Name)} »";
            if (!names.Add(v.Name)) return $"variable en double : {v.Name}";
            if (v.Label.Length > MaxVariableLabel || !Clean(v.Label)) return $"libellé de variable invalide : {v.Name}";
            if (ValidateValue(v.Default) is { } bad) return $"{v.Name} : {bad}";
        }
        if (h.Family == null || h.Family.Length > MaxFamily || !Clean(h.Family) || h.Family != h.Family.Trim()) return $"famille de variantes : {MaxFamily} caractères au plus, sans espace en bordure";
        if (h.Filters.Count > MaxFilters) return $"plus de {MaxFilters} filtres";
        var filters = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in h.Filters)
        {
            if (FilterError(f) is { } bf) return bf;
            if (!filters.Add(f)) return $"filtre en double : {f}";
        }
        return null;
    }

    /// <summary>Motif du refus d'un filtre (nul si valide) : 1 à <see cref="MaxFilter"/> caractères, sans « , » ni « ; » ni espace en bordure.</summary>
    public static string? FilterError(string? f) =>
        f == null || f.Trim().Length == 0 || f.Length > MaxFilter || f != f.Trim() || !Clean(f) || f.IndexOfAny(new[] { ',', ';' }) >= 0
            ? $"filtre invalide : « {Short(f ?? "")} » (1 à {MaxFilter} caractères, sans « , » ni « ; »)" : null;

    /// <summary>Vrai si la macro porte le filtre (insensible à la casse) ; un filtre vide accepte toutes les macros.</summary>
    public static bool HasFilter(MacroHeader h, string? filter) =>
        string.IsNullOrWhiteSpace(filter) || h.Filters.Any(f => string.Equals(f, filter.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>Motif du refus des points d'option (nul si valides) : nombre, noms uniques, positions finies et bornées, filtres.</summary>
    public static string? ValidateOptions(ValueList<MacroOptionPoint> options)
    {
        if (options.Count > MaxOptions) return $"plus de {MaxOptions} points d'option";
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var o in options)
        {
            if (o?.Name == null || o.Filter == null) return "point d'option incomplet";
            if (o.Name.Trim().Length == 0 || o.Name.Length > MaxOptionName || o.Name != o.Name.Trim() || !Clean(o.Name) || o.Name.IndexOfAny(new[] { ',', ';', '@', ':' }) >= 0)
                return $"nom de point d'option invalide : « {Short(o.Name)} »";
            if (!names.Add(o.Name)) return $"point d'option en double : {o.Name}";
            if (!(double.IsFinite(o.Position.X) && double.IsFinite(o.Position.Y)
                  && Math.Abs(o.Position.X) <= ClipboardCodec.MaxCoordinate && Math.Abs(o.Position.Y) <= ClipboardCodec.MaxCoordinate))
                return $"point d'option {o.Name} : position non finie ou hors limites";
            if (o.Filter.Length > 0 && FilterError(o.Filter) is { } bf) return $"point d'option {o.Name} : {bf}";
        }
        return null;
    }

    /// <summary>
    /// Position sur le folio d'un point d'option d'une occurrence : mêmes miroir (autour de l'abscisse du point d'insertion), quarts de tour
    /// (autour du point d'insertion) et translation que la pose du contenu.
    /// </summary>
    public static Point2 OptionPosition(Macro macro, MacroOptionPoint option, Vector2 offset, int quarterTurns, bool mirror)
    {
        ArgumentNullException.ThrowIfNull(macro);
        ArgumentNullException.ThrowIfNull(option);
        var c = macro.Header.InsertionPoint;
        double dx = option.Position.X - c.X, dy = option.Position.Y - c.Y;
        if (mirror) dx = -dx;
        for (int k = 0, q = ((quarterTurns % 4) + 4) % 4; k < q; k++) (dx, dy) = (-dy, dx);
        return new Point2(c.X + dx + offset.X, c.Y + dy + offset.Y);
    }

    /// <summary>Texte d'édition des points d'option : « nom@x,y:filtre » séparés par « ; » (invariant, mm).</summary>
    public static string FormatOptions(ValueList<MacroOptionPoint> options) =>
        string.Join("; ", options.Select(o => FormattableString.Invariant($"{o.Name}@{o.Position.X},{o.Position.Y}") + (o.Filter.Length > 0 ? ":" + o.Filter : "")));

    /// <summary>Lit <see cref="FormatOptions"/> ; <see cref="FormatException"/> au premier défaut (validation comprise).</summary>
    public static ValueList<MacroOptionPoint> ParseOptions(string? text)
    {
        var list = new List<MacroOptionPoint>();
        foreach (var raw in (text ?? "").Split(';'))
        {
            var part = raw.Trim();
            if (part.Length == 0) continue;
            int at = part.IndexOf('@');
            if (at <= 0) throw new FormatException($"point d'option sans « nom@x,y » : « {Short(part)} »");
            var rest = part[(at + 1)..];
            int colon = rest.IndexOf(':');
            var filter = colon >= 0 ? rest[(colon + 1)..].Trim() : "";
            var xy = (colon >= 0 ? rest[..colon] : rest).Split(',');
            if (xy.Length != 2 || !double.TryParse(xy[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var x)
                || !double.TryParse(xy[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var y))
                throw new FormatException($"position invalide pour le point d'option « {Short(part[..at])} » (x,y en mm, point décimal)");
            list.Add(new MacroOptionPoint(part[..at].Trim(), new Point2(x, y), filter));
        }
        var options = list.ToValueList();
        if (ValidateOptions(options) is { } bad) throw new FormatException(bad);
        return options;
    }

    private static string Short(string s) => s.Length > 32 ? s[..32] + "…" : s;

    /// <summary>Noms des jetons <c>{{NOM}}</c> du contenu (texte, repères, attributs, articles), dans l'ordre d'apparition, sans doublon.</summary>
    public static IReadOnlyList<string> FindTokens(ClipboardFragment fragment, MacroLogic logic)
    {
        ArgumentNullException.ThrowIfNull(fragment);
        ArgumentNullException.ThrowIfNull(logic);
        var found = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string Visit(string s)
        {
            foreach (Match m in TokenRegex().Matches(s))
                if (seen.Add(m.Groups[1].Value)) found.Add(m.Groups[1].Value);
            return s;
        }
        foreach (var e in fragment.Components.Cast<Entity>().Concat(fragment.Items).Concat(logic.All())) Rewrite(e, Visit);
        return found;
    }

    /// <summary>
    /// Remplace les jetons <c>{{NOM}}</c> (nom insensible à la casse ; jeton inconnu laissé tel quel) ; la valeur vient de
    /// <paramref name="values"/>, sinon du défaut de la variable. Refus (message) : valeur invalide ou chaîne résultante &gt; <see cref="ClipboardCodec.MaxString"/>.
    /// </summary>
    public static Result<Macro, string> ApplyVariables(Macro macro, IReadOnlyDictionary<string, string>? values)
    {
        ArgumentNullException.ThrowIfNull(macro);
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var v in macro.Header.Variables) map[v.Name] = v.Default;
        if (values != null)
            foreach (var (k, v) in values)
            {
                if (k == null || !map.ContainsKey(k)) continue;
                if (ValidateValue(v) is { } bad) return Result<Macro, string>.Fail($"{k} : {bad}");
                map[k] = v;
            }
        if (map.Count == 0) return Result<Macro, string>.Ok(macro);
        string? error = null;
        string Sub(string s)
        {
            if (s.Length == 0 || !s.Contains("{{", StringComparison.Ordinal)) return s;
            var r = TokenRegex().Replace(s, m => map.TryGetValue(m.Groups[1].Value, out var val) ? val : m.Value);
            if (r.Length > ClipboardCodec.MaxString) error ??= $"texte de plus de {ClipboardCodec.MaxString} caractères après remplacement des variables";
            return r;
        }
        var f = macro.Fragment;
        var fragment = f with
        {
            Items = f.Items.Select(e => (FolioEntity)Rewrite(e, Sub)).ToValueList(),
            Components = f.Components.Select(e => (Component)Rewrite(e, Sub)).ToValueList(),
        };
        var l = macro.Logic;
        var logic = new MacroLogic(
            l.Strips.Select(e => (TerminalStrip)Rewrite(e, Sub)).ToValueList(),
            l.Terminals.Select(e => (Terminal)Rewrite(e, Sub)).ToValueList(),
            l.Cables.Select(e => (Cable)Rewrite(e, Sub)).ToValueList(),
            l.Cores);
        return error != null ? Result<Macro, string>.Fail(error) : Result<Macro, string>.Ok(macro with { Fragment = fragment, Logic = logic });
    }

    private static ValueMap Map(ValueMap m, Func<string, string> f) =>
        m.Count == 0 ? m : new ValueMap(m.Select(kv => new KeyValuePair<string, string>(kv.Key, f(kv.Value ?? ""))));

    /// <summary>Chaînes réécrites d'une entité (liste du § 4.1 de la spec) ; les autres champs sont inchangés.</summary>
    private static Entity Rewrite(Entity e, Func<string, string> f) => e switch
    {
        TextItem t => t with { Text = f(t.Text ?? "") },
        SymbolInstance s => s with { Tag = f(s.Tag ?? ""), Attributes = Map(s.Attributes, f) },
        Component c => c with { Tag = f(c.Tag ?? ""), FunctionCode = f(c.FunctionCode ?? ""), ArticleRef = c.ArticleRef == null ? null : f(c.ArticleRef), Attributes = Map(c.Attributes, f) },
        Cable k => k with { Tag = f(k.Tag ?? ""), Reference = f(k.Reference ?? ""), Type = f(k.Type ?? ""), Attributes = Map(k.Attributes, f) },
        TerminalStrip s => s with { Tag = f(s.Tag ?? ""), Location = f(s.Location ?? ""), Description = f(s.Description ?? ""), Attributes = Map(s.Attributes, f) },
        Terminal t => t with { Number = f(t.Number ?? ""), ArticleRef = t.ArticleRef == null ? null : f(t.ArticleRef), Attributes = Map(t.Attributes, f) },
        _ => e,
    };

    /// <summary>Repère « à attribuer » : contient <c>?</c> (ex. « -Q? », « -KM? »).</summary>
    public static bool IsPlaceholderTag(string? tag) => tag != null && tag.Contains('?', StringComparison.Ordinal);

    /// <summary>
    /// Prochain repère libre d'objet logique : préfixe (repère sans « ? » ni chiffres finaux, ex. « -X » pour « -X? » ou « -X1 ») + plus petit
    /// entier ≥ 1 absent de <paramref name="used"/> (comparaison ordinale, <c>Trim</c>).
    /// </summary>
    public static string NextFreeTag(string tag, ISet<string> used)
    {
        ArgumentNullException.ThrowIfNull(used);
        var prefix = (tag ?? "").Replace("?", "", StringComparison.Ordinal).Trim();
        int i = prefix.Length;
        while (i > 0 && char.IsAsciiDigit(prefix[i - 1])) i--;
        prefix = prefix[..i];
        for (int n = 1; ; n++)
        {
            var candidate = prefix + n.ToString(CultureInfo.InvariantCulture);
            if (!used.Contains(candidate)) return candidate;
        }
    }

    /// <summary>
    /// Attribut d'un câble de macro portant sa section (mm², souvent une variable <c>{{SECTION}}</c>) : à l'insertion, la valeur est convertie
    /// (virgule ou point, &gt; 0, ≤ 1 000) et écrite dans <see cref="Cable.CrossSection"/>, puis l'attribut est retiré ; valeur invalide = refus.
    /// </summary>
    public const string CrossSectionAttribute = "macro.crossSection";

    /// <summary>Section maximale acceptée (mm², même borne que la saisie des propriétés du câble).</summary>
    public const double MaxCrossSection = 1000;

    /// <summary>Section lue (« 2,5 », « 16 », « 1.5 ») ou nul si invalide.</summary>
    public static double? ParseCrossSection(string? text)
    {
        var t = (text ?? "").Trim().Replace(',', '.');
        return double.TryParse(t, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v) && v > 0 && v <= MaxCrossSection ? v : null;
    }

    /// <summary>
    /// Lettre et numéro d'un repère écrit dans une macro (« -X1 » → X, 1 ; « -KM? » → KM, nul ; « =A1+B-W2 » → W, 2). Nul si aucune lettre ou si la
    /// fin n'est ni un nombre, ni « ? », ni vide.
    /// </summary>
    public static (string Letter, int? Number)? ParseTag(string? tag)
    {
        var t = (tag ?? "").Trim();
        int dash = t.LastIndexOf('-');
        if (dash >= 0) t = t[(dash + 1)..];
        int i = 0;
        while (i < t.Length && char.IsAsciiLetter(t[i])) i++;
        if (i == 0) return null;
        var letter = t[..i];
        var rest = t[i..];
        if (rest.Length == 0 || rest == "?") return (letter, null);
        return rest.All(char.IsAsciiDigit) && rest.Length <= 6 && int.TryParse(rest, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n > 0
            ? (letter, n) : null;
    }

    /// <summary>
    /// Repère d'un objet logique (bornier, câble) selon les règles du projet, même convention que les équipements : gabarit effectif, lettre traduite par
    /// <see cref="TagSettings.MapLetter"/>, champs d'emplacement vides (un bornier n'a pas d'emplacement), préfixe « - » en IEC 81346.
    /// </summary>
    public static string LogicalTag(TagSettings settings, string letter, int number)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var template = TagTemplate.Parse(settings.EffectiveTemplate, TagSettings.Fields);
        var mapped = settings.MapLetter(letter);
        var body = template.Render(f => f == "L" ? mapped : "", number);
        if (!template.HasCounter) body += number == 1 ? "" : "." + number.ToString(CultureInfo.InvariantCulture);
        return (settings.Scheme == TagScheme.Iec81346 ? "-" : "") + body;
    }

    /// <summary>Prochain repère logique libre (numéro ≥ 1 le plus petit dont le rendu est absent de <paramref name="used"/>).</summary>
    public static string NextLogicalTag(TagSettings settings, string letter, ISet<string> used)
    {
        ArgumentNullException.ThrowIfNull(used);
        for (int n = 1; ; n++)
        {
            var c = LogicalTag(settings, letter, n);
            if (!used.Contains(c)) return c;
        }
    }

    [GeneratedRegex(@"\{\{@CABLE([1-9][0-9]?)?\}\}", RegexOptions.CultureInvariant)]
    private static partial Regex CableTokenRegex();

    /// <summary>Libellé d'un câble généré depuis l'entité : repère, type, désignation et section (« -W1 H07RN-F 4G2,5 mm² »), parties vides omises.</summary>
    public static string CableLabel(Cable c)
    {
        ArgumentNullException.ThrowIfNull(c);
        var designation = Cables.CableCheck.Designation(c) + (c.CrossSection > 0 ? " mm²" : "");
        return string.Join(" ", new[] { c.Tag.Trim(), c.Type.Trim(), designation }.Where(x => x.Length > 0));
    }

    /// <summary>Remplace <c>{{@CABLE}}</c> (1er câble) et <c>{{@CABLEn}}</c> (n-ième câble de la macro) par <see cref="CableLabel"/> ; jeton sans câble laissé tel quel.</summary>
    public static string ApplyCableLabels(string text, IReadOnlyList<Cable> cables)
    {
        ArgumentNullException.ThrowIfNull(cables);
        if (string.IsNullOrEmpty(text) || !text.Contains("{{@CABLE", StringComparison.Ordinal)) return text ?? "";
        return CableTokenRegex().Replace(text, m =>
        {
            int i = m.Groups[1].Success ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : 1;
            return i <= cables.Count ? CableLabel(cables[i - 1]) : m.Value;
        });
    }
}
