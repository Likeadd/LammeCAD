namespace LammeCAD.Domain.Entities;

/// <summary>Traductions d'un texte du projet : <see cref="Translations"/> = langue (fr, en, de, es) → texte.</summary>
public sealed record GlossaryEntry(string Source, ValueMap Translations);

/// <summary>
/// Glossaire de traduction des textes du projet (au plus un par projet) : textes libres, titres de folio, description du projet.
/// Appliqué aux sorties (impression, PDF, DXF) quand une langue de sortie est choisie ; l'édition garde toujours le texte source.
/// </summary>
public sealed record TextGlossary : Entity
{
    public const int MaxEntries = 20000, MaxText = 1024;

    public ValueList<GlossaryEntry> Entries { get; init; } = ValueList<GlossaryEntry>.Empty;

    /// <summary>Anomalie (nulle : valide) : sources uniques et non vides, langues connues, textes bornés.</summary>
    public static string? Check(TextGlossary g)
    {
        ArgumentNullException.ThrowIfNull(g);
        if (g.Entries.Count > MaxEntries) return $"glossaire : {g.Entries.Count} entrées (maximum {MaxEntries})";
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var e in g.Entries)
        {
            if (e == null || e.Source == null) return "entrée de glossaire nulle";
            if (e.Source.Trim().Length == 0 || e.Source.Length > MaxText) return $"texte source du glossaire : 1 à {MaxText} caractères";
            if (!seen.Add(e.Source)) return $"texte source en double dans le glossaire : {e.Source}";
            foreach (var (lang, text) in e.Translations)
            {
                if (!Projects.ProjectKeys.Languages.Contains(lang)) return $"langue inconnue dans le glossaire : {lang}";
                if (text == null || text.Length > MaxText) return $"traduction : {MaxText} caractères au plus";
            }
        }
        return null;
    }
}
