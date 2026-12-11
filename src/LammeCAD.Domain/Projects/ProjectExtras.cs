using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;

namespace LammeCAD.Domain.Projects;

/// <summary>
/// Accessoires de bornier ajoutés automatiquement à la nomenclature (butées d'arrêt, flasques, repères) : texte de référence d'article
/// (<see cref="ArticleRefText"/>, ex. « 2*BUTEE; 1*FLASQUE ») compté une fois par bornier non vide. Défaut du projet (<see cref="Setting"/>),
/// remplacé par l'attribut <see cref="Attribute"/> du bornier ; « - » sur un bornier : aucun accessoire.
/// </summary>
public static class StripAccessories
{
    public const string Attribute = "accessories", Setting = "terminal.accessories", None = "-";

    /// <summary>Texte d'accessoires du bornier (« » : aucun).</summary>
    public static string Text(TerminalStrip strip, ProjectInfo? info)
    {
        ArgumentNullException.ThrowIfNull(strip);
        var own = strip.Attributes.TryGetValue(Attribute, out var v) ? v.Trim() : "";
        if (own == None) return "";
        if (own.Length > 0) return own;
        return info != null && info.Settings.TryGetValue(Setting, out var d) ? d.Trim() : "";
    }

    /// <summary>Erreur de saisie (« » : valide) ; « - » et blanc sont valides.</summary>
    public static string Error(string? text)
    {
        var t = text?.Trim() ?? "";
        if (t.Length == 0 || t == None) return "";
        var (entries, errors) = ArticleRefText.Parse(t);
        return errors.Count > 0 ? string.Join(" ; ", errors) : entries.Count == 0 ? "aucune référence" : "";
    }
}

/// <summary>Construction d'un câble (attribut <see cref="Attribute"/>) : blindé, paires torsadées, ou les deux. Valeur inconnue : lue comme « standard ».</summary>
public static class CableConstruction
{
    public const string Attribute = "construction", Standard = "", Shielded = "shielded", Twisted = "twisted", TwistedShielded = "twisted-shielded";

    public static IReadOnlyList<string> All { get; } = new[] { Standard, Shielded, Twisted, TwistedShielded };

    public static string Of(Cable c)
    {
        ArgumentNullException.ThrowIfNull(c);
        var v = c.Attributes.TryGetValue(Attribute, out var a) ? a.Trim() : "";
        return All.Contains(v) ? v : Standard;
    }

    /// <summary>Libellé français (rapports) ; l'interface traduit avec ses propres textes.</summary>
    public static string Label(string construction) => construction switch
    {
        Shielded => "blindé",
        Twisted => "paires torsadées",
        TwistedShielded => "paires torsadées blindé",
        _ => "",
    };
}

/// <summary>
/// Tension nommée d'un potentiel (ex. « +24VDC ») : réglage du projet <c>potential.voltage.&lt;nom&gt;</c> rattaché au nom du potentiel
/// (repère, renvoi) ; un potentiel sans nom n'en porte pas. Les potentiels étant calculés, la tension suit le nom, jamais une donnée figée.
/// </summary>
public static class PotentialVoltages
{
    public const string Prefix = "potential.voltage.";
    public const int MaxLength = 32;

    /// <summary>Tensions distinctes déclarées pour les noms donnés, triées (aucune : liste vide ; plusieurs : conflit).</summary>
    public static IReadOnlyList<string> Of(ProjectInfo? info, IEnumerable<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        if (info == null) return Array.Empty<string>();
        return names.Select(n => info.Settings.TryGetValue(Prefix + n.Trim(), out var v) ? v.Trim() : "").Where(v => v.Length > 0)
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
    }

    /// <summary>Erreur de saisie (« » : valide ; blanc = retirer).</summary>
    public static string Error(string? voltage)
    {
        var v = voltage?.Trim() ?? "";
        return v.Length > MaxLength ? $"tension > {MaxLength} caractères" : v.Any(char.IsControl) ? "caractère de contrôle" : "";
    }
}

/// <summary>
/// Signataires et dates d'un folio (dessiné, vérifié, approuvé) : clés de <see cref="ProjectInfo.Settings"/> (valeurs du projet) que
/// <see cref="Folio.Properties"/> remplace folio par folio ; champs de cartouche du même nom.
/// </summary>
public static class FolioSignatures
{
    public const string DrawnBy = "titleblock.drawnBy", DrawnDate = "titleblock.drawnDate", CheckedBy = "titleblock.checkedBy",
        CheckedDate = "titleblock.checkedDate", ApprovedBy = "titleblock.approvedBy", ApprovedDate = "titleblock.approvedDate";
    public const int MaxLength = 64;

    public static IReadOnlyList<string> Keys { get; } = new[] { DrawnBy, DrawnDate, CheckedBy, CheckedDate, ApprovedBy, ApprovedDate };

    /// <summary>Valeur affichée : celle du folio si renseignée, sinon celle du projet.</summary>
    public static string Of(ProjectInfo? info, Folio folio, string key)
    {
        ArgumentNullException.ThrowIfNull(folio);
        if (folio.Properties.TryGetValue(key, out var own) && own.Trim().Length > 0) return own.Trim();
        return info != null && info.Settings.TryGetValue(key, out var v) ? v.Trim() : "";
    }

    /// <summary>Erreur de saisie (« » : valide ; blanc = suivre le projet).</summary>
    public static string Error(string? value)
    {
        var v = value?.Trim() ?? "";
        return v.Length > MaxLength ? $"{MaxLength} caractères au plus" : v.Any(char.IsControl) ? "caractère de contrôle" : "";
    }
}

/// <summary>
/// Langue de sortie (<see cref="Setting"/>) : les textes du projet présents dans le <see cref="TextGlossary"/> sont remplacés par leur
/// traduction à l'impression, au PDF et au DXF ; texte sans traduction : texte source. Blanc : aucune traduction.
/// </summary>
public static class ProjectTranslation
{
    public const string Setting = "output.language";

    public static string Language(ProjectInfo? info) =>
        info != null && info.Settings.TryGetValue(Setting, out var v) && ProjectKeys.Languages.Contains(v.Trim()) ? v.Trim() : "";

    /// <summary>Traducteur des sorties ; identité sans langue de sortie ni glossaire.</summary>
    public static Func<string, string> Translator(IEnumerable<Entity> entities, ProjectInfo? info)
    {
        ArgumentNullException.ThrowIfNull(entities);
        var lang = Language(info);
        var glossary = entities.OfType<TextGlossary>().MinBy(g => g.Id.Value);
        if (lang.Length == 0 || glossary == null || glossary.Entries.Count == 0) return s => s;
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var e in glossary.Entries)
            if (e.Translations.TryGetValue(lang, out var t) && t.Trim().Length > 0) map[e.Source] = t;
        return s => s != null && map.TryGetValue(s, out var t) ? t : s ?? "";
    }

    /// <summary>Textes traduisibles du projet, triés sans doublon : textes libres, titres de folio, description du projet.</summary>
    public static IReadOnlyList<string> Texts(IEnumerable<Entity> entities)
    {
        ArgumentNullException.ThrowIfNull(entities);
        var list = new List<string>();
        foreach (var e in entities)
            switch (e)
            {
                case TextItem t: list.Add(t.Text); break;
                case Folio f: list.Add(f.Title); break;
                case ProjectInfo p when p.Settings.TryGetValue(ProjectKeys.Description, out var d): list.Add(d); break;
            }
        return list.Where(s => s != null && s.Trim().Length > 0 && s.Length <= TextGlossary.MaxText && !s.Contains('\n') && !s.Contains('\r'))
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
    }

    // ---- échange CSV (UTF-8, « ; », guillemets doublés) : source;fr;en;de;es ----

    public const int MaxCsvChars = 32 * 1024 * 1024;

    /// <summary>Tableau à traduire : textes du projet, puis entrées du glossaire absentes du projet (conservées).</summary>
    public static string ToCsv(IEnumerable<string> texts, TextGlossary? glossary)
    {
        ArgumentNullException.ThrowIfNull(texts);
        var known = glossary?.Entries.ToDictionary(e => e.Source, StringComparer.Ordinal) ?? new Dictionary<string, GlossaryEntry>(StringComparer.Ordinal);
        var sources = texts.ToList();
        var inProject = new HashSet<string>(sources, StringComparer.Ordinal);
        sources.AddRange(known.Keys.Where(k => !inProject.Contains(k)).Order(StringComparer.Ordinal));
        var sb = new System.Text.StringBuilder();
        sb.Append("source;").Append(string.Join(';', ProjectKeys.Languages)).Append("\r\n");
        foreach (var s in sources)
        {
            sb.Append(Quote(s));
            foreach (var lang in ProjectKeys.Languages)
                sb.Append(';').Append(Quote(known.TryGetValue(s, out var e) && e.Translations.TryGetValue(lang, out var t) ? t : ""));
            sb.Append("\r\n");
        }
        return sb.ToString();
    }

    /// <summary>
    /// Lecture d'un tableau CSV (entrée non fiable) : première ligne = en-tête « source » puis des langues connues ; lignes sans
    /// aucune traduction ignorées. Erreurs : ligne et motif ; en cas d'erreur, aucune entrée.
    /// </summary>
    public static (ValueList<GlossaryEntry> Entries, IReadOnlyList<string> Errors) FromCsv(string csv)
    {
        var errors = new List<string>();
        if (csv == null || csv.Length > MaxCsvChars) return (ValueList<GlossaryEntry>.Empty, new[] { "tableau absent ou trop volumineux" });
        var rows = ParseCsv(csv.TrimStart('﻿'), errors);
        if (errors.Count > 0) return (ValueList<GlossaryEntry>.Empty, errors);
        if (rows.Count == 0 || rows[0].Cells.Count == 0 || rows[0].Cells[0].Trim() != "source") return (ValueList<GlossaryEntry>.Empty, new[] { "ligne 1 : en-tête « source;fr;en;… » attendu" });
        // colonnes d'en-tête vides en fin de ligne (« ; » final d'Excel) ignorées
        var langs = rows[0].Cells.Skip(1).Select(h => h.Trim()).Reverse().SkipWhile(h => h.Length == 0).Reverse().ToList();
        if (langs.Count > ProjectKeys.Languages.Count) return (ValueList<GlossaryEntry>.Empty, new[] { $"ligne 1 : {langs.Count} colonnes de langue (maximum {ProjectKeys.Languages.Count})" });
        foreach (var l in langs.Where(l => !ProjectKeys.Languages.Contains(l))) errors.Add($"ligne 1 : langue inconnue « {l} »");
        if (langs.Distinct().Count() != langs.Count) errors.Add("ligne 1 : langue en double");
        var entries = new List<GlossaryEntry>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 1; i < rows.Count && errors.Count < 20; i++)
        {
            var (line, r) = rows[i];
            if (r.All(c => c.Length == 0)) continue;
            if (r.Skip(langs.Count + 1).Any(c => c.Trim().Length > 0)) { errors.Add($"ligne {line} : trop de colonnes"); continue; }
            var source = Unprotect(r[0]);
            if (source.Trim().Length == 0) { errors.Add($"ligne {line} : texte source vide"); continue; }
            if (source.Length > TextGlossary.MaxText || r.Any(c => c.Length > TextGlossary.MaxText)) { errors.Add($"ligne {line} : texte de plus de {TextGlossary.MaxText} caractères"); continue; }
            if (!seen.Add(source)) { errors.Add($"ligne {line} : texte source en double"); continue; }
            var map = ValueMap.Empty;
            for (int c = 1; c < Math.Min(r.Count, langs.Count + 1); c++) if (r[c].Trim().Length > 0) map = map.With(langs[c - 1], Unprotect(r[c]));
            if (map.Count > 0) entries.Add(new GlossaryEntry(source, map));
        }
        if (entries.Count > TextGlossary.MaxEntries) errors.Add($"{entries.Count} entrées (maximum {TextGlossary.MaxEntries})");
        if (errors.Count == 0 && TextGlossary.Check(new TextGlossary { Id = EntityId.New(), Entries = entries.ToValueList() }) is { } bad) errors.Add(bad);
        return errors.Count > 0 ? (ValueList<GlossaryEntry>.Empty, errors) : (entries.ToValueList(), errors);
    }

    /// <summary>
    /// Cellule exportée : protégée contre l'interprétation en formule par un tableur (« = + - @ » en tête : préfixe « ' », retiré à l'import),
    /// entre guillemets si nécessaire.
    /// </summary>
    private static string Quote(string s)
    {
        if (s.Length > 0 && "=+-@".Contains(s[0])) s = "'" + s;
        return s.IndexOfAny(new[] { ';', '"', '\r', '\n' }) >= 0 || s != s.Trim() ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
    }

    private static string Unprotect(string s) => s.Length > 1 && s[0] == '\'' && "=+-@".Contains(s[1]) ? s[1..] : s;

    private static List<(int Line, List<string> Cells)> ParseCsv(string text, List<string> errors)
    {
        var rows = new List<(int Line, List<string> Cells)>();
        int start = 1;
        var row = new List<string>();
        var cell = new System.Text.StringBuilder();
        bool quoted = false, wasQuoted = false;
        int line = 1;
        for (int i = 0; i < text.Length; i++)
        {
            char ch = text[i];
            if (quoted)
            {
                if (ch == '"' && i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; }
                else if (ch == '"') quoted = false;
                else { if (ch == '\n') line++; cell.Append(ch); }
                continue;
            }
            switch (ch)
            {
                case '"' when cell.Length == 0 && !wasQuoted: quoted = wasQuoted = true; break;
                case '"': errors.Add($"ligne {line} : guillemet inattendu"); return rows;
                case ';': row.Add(cell.ToString()); cell.Clear(); wasQuoted = false; break;
                case '\r' when i + 1 < text.Length && text[i + 1] == '\n': break;
                case '\r' or '\n': row.Add(cell.ToString()); cell.Clear(); wasQuoted = false; rows.Add((start, row)); row = new List<string>(); line++; start = line; break;
                default:
                    if (wasQuoted) { errors.Add($"ligne {line} : texte après un guillemet fermant"); return rows; }
                    cell.Append(ch); break;
            }
        }
        if (quoted) { errors.Add($"ligne {line} : guillemet non fermé"); return rows; }
        if (cell.Length > 0 || row.Count > 0) { row.Add(cell.ToString()); rows.Add((start, row)); }
        return rows;
    }
}
