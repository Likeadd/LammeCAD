using System.Globalization;
using System.Text.RegularExpressions;
using VoltCAD.Domain.Clipboard;
using VoltCAD.Domain.Entities;
using VoltCAD.Domain.Geometry;

namespace VoltCAD.Domain.Macros;

/// <summary>Variable d'une macro (spec 20 § 1) : jeton <c>{{Name}}</c> remplacé à l'insertion par la valeur saisie, sinon <see cref="Default"/>.</summary>
public sealed record MacroVariable(string Name, string Label, string Default);

/// <summary>
/// En-tête d'une macro : nom (1-64), description (≤ 1 024), catégorie (≤ 64), date (UTC), point d'insertion (mm, repère du folio source),
/// règle de repérage (<see cref="RenumberTags"/> : tous les équipements reçoivent les prochains repères libres) et variables.
/// </summary>
public sealed record MacroHeader(string Name, string Description, string Category, DateTimeOffset CreatedUtc, Point2 InsertionPoint, bool RenumberTags,
    ValueList<MacroVariable> Variables);

/// <summary>Objets logiques emportés par la macro, tous rattachés au contenu dessiné (spec 20 § 1).</summary>
public sealed record MacroLogic(ValueList<TerminalStrip> Strips, ValueList<Terminal> Terminals, ValueList<Cable> Cables, ValueList<CableCore> Cores)
{
    public static MacroLogic Empty { get; } = new(ValueList<TerminalStrip>.Empty, ValueList<Terminal>.Empty, ValueList<Cable>.Empty, ValueList<CableCore>.Empty);

    public IEnumerable<Entity> All() => Strips.Cast<Entity>().Concat(Terminals).Concat(Cables).Concat(Cores);
}

/// <summary>Macro : schéma type réutilisable (fragment ADR-0016 + objets logiques + variables + point d'insertion).</summary>
public sealed record Macro(MacroHeader Header, ClipboardFragment Fragment, MacroLogic Logic);

/// <summary>Règles pures des variables et des repères de macro (spec 20 § 1 et § 4).</summary>
public static partial class MacroRules
{
    public const int MaxVariables = 16, MaxVariableName = 32, MaxVariableLabel = 64, MaxVariableValue = 128;
    public const int MaxName = 64, MaxCategory = 64, MaxDescription = 1024;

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
        return null;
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
}
