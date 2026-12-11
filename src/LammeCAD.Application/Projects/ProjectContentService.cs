using LammeCAD.Application.Documents;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Projects;

namespace LammeCAD.Application.Projects;

/// <summary>
/// Contenu documentaire du projet : signataires par folio, pièces jointes, glossaire de traduction et langue de sortie.
/// Chaque modification = une transaction (une étape d'annulation) ; saisie invalide : exception, rien n'est écrit.
/// </summary>
public sealed class ProjectContentService
{
    private readonly ProjectDocument _doc;

    public ProjectContentService(ProjectDocument doc) => _doc = doc ?? throw new ArgumentNullException(nameof(doc));

    // ---- signataires ----

    /// <summary>
    /// Signataires et dates (<see cref="FolioSignatures.Keys"/>) d'un folio, ou du projet si <paramref name="folio"/> est nul ;
    /// valeur blanche = retirer (le folio suit alors le projet). Renvoie faux si rien ne change.
    /// </summary>
    public bool SetSignatures(EntityId? folio, IReadOnlyDictionary<string, string> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        foreach (var (k, v) in values)
        {
            if (!FolioSignatures.Keys.Contains(k)) throw new ArgumentException($"champ de signature inconnu : {k}");
            if (FolioSignatures.Error(v) is { Length: > 0 } e) throw new ArgumentException($"{k} : {e}");
        }
        static ValueMap Apply(ValueMap m, IReadOnlyDictionary<string, string> values)
        {
            foreach (var (k, v) in values) m = (v ?? "").Trim().Length == 0 ? m.Without(k) : m.With(k, v!.Trim());
            return m;
        }
        if (folio is { } id)
        {
            var f = _doc.Get<Folio>(id) ?? throw new InvalidOperationException("folio introuvable");
            var props = Apply(f.Properties, values);
            if (props == f.Properties) return false;
            using var tx = _doc.Begin("Signataires du folio");
            tx.Update(f with { Properties = props });
            tx.Commit();
            return true;
        }
        var info = _doc.Info ?? throw new InvalidOperationException("projet sans informations");
        var settings = Apply(info.Settings, values);
        if (settings == info.Settings) return false;
        using var ptx = _doc.Begin("Signataires du projet");
        ptx.Update(info with { Settings = settings });
        ptx.Commit();
        return true;
    }

    // ---- pièces jointes ----

    public IReadOnlyList<ProjectAttachment> Attachments =>
        _doc.Entities.OfType<ProjectAttachment>().OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ThenBy(a => a.Id.Value).ToList();

    /// <summary>Joint un fichier (nom seul, sans dossier) ; un nom déjà pris reçoit un suffixe « (2) », « (3) »…</summary>
    public ProjectAttachment AddAttachment(string fileName, byte[] data, string description = "")
    {
        ArgumentNullException.ThrowIfNull(data);
        var name = Path.GetFileName(fileName ?? "").Trim();
        var taken = Attachments.Select(a => a.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var unique = name;
        for (int n = 2; taken.Contains(unique); n++)
        {
            // racine tronquée pour que le suffixe tienne dans la longueur maximale
            var suffix = $" ({n}){Path.GetExtension(name)}";
            var stem = Path.GetFileNameWithoutExtension(name);
            unique = stem[..Math.Min(stem.Length, Math.Max(1, ProjectAttachment.MaxName - suffix.Length))].TrimEnd() + suffix;
        }
        var a = new ProjectAttachment { Id = EntityId.New(), Name = unique, Description = (description ?? "").Trim(), Data = data.ToArray() };
        if (ProjectAttachment.Check(a) is { } bad) throw new ArgumentException(bad);
        using var tx = _doc.Begin("Joindre un document");
        tx.Add(a);
        tx.Commit();
        return a;
    }

    public void RemoveAttachment(EntityId id)
    {
        var a = _doc.Get<ProjectAttachment>(id) ?? throw new InvalidOperationException("pièce jointe introuvable");
        using var tx = _doc.Begin("Retirer un document joint");
        tx.Remove(a.Id);
        tx.Commit();
    }

    // ---- traduction ----

    public TextGlossary? Glossary => _doc.Entities.OfType<TextGlossary>().MinBy(g => g.Id.Value);

    /// <summary>Tableau CSV à traduire (textes du projet et traductions connues).</summary>
    public string ExportTranslations() => ProjectTranslation.ToCsv(ProjectTranslation.Texts(_doc.Entities), Glossary);

    /// <summary>
    /// Remplace le glossaire par le tableau lu ; erreurs renvoyées sans rien écrire. Renvoie le nombre d'entrées et celui des textes
    /// sources absents du projet (tableau d'un autre projet, ou textes réécrits par un tableur : à signaler).
    /// </summary>
    public (int Entries, IReadOnlyList<string> Errors, int Unknown) ImportTranslations(string csv)
    {
        var (entries, errors) = ProjectTranslation.FromCsv(csv);
        if (errors.Count > 0) return (0, errors, 0);
        var texts = ProjectTranslation.Texts(_doc.Entities).ToHashSet(StringComparer.Ordinal);
        int unknown = entries.Count(e => !texts.Contains(e.Source));
        var current = Glossary;
        if (current != null && current.Entries == entries) return (entries.Count, errors, unknown);
        using var tx = _doc.Begin("Importer les traductions");
        if (current == null) tx.Add(new TextGlossary { Id = EntityId.New(), Entries = entries });
        else tx.Update(current with { Entries = entries });
        tx.Commit();
        return (entries.Count, errors, unknown);
    }

    /// <summary>Langue de sortie (fr, en, de, es ; blanc = textes sources). Renvoie faux si rien ne change.</summary>
    public bool SetOutputLanguage(string? language)
    {
        var l = (language ?? "").Trim();
        if (l.Length > 0 && !ProjectKeys.Languages.Contains(l)) throw new ArgumentException($"langue inconnue : {l}");
        var info = _doc.Info ?? throw new InvalidOperationException("projet sans informations");
        var settings = l.Length == 0 ? info.Settings.Without(ProjectTranslation.Setting) : info.Settings.With(ProjectTranslation.Setting, l);
        if (settings == info.Settings) return false;
        using var tx = _doc.Begin("Langue de sortie");
        tx.Update(info with { Settings = settings });
        tx.Commit();
        return true;
    }
}
