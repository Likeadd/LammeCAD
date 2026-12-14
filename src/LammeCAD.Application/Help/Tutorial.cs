using LammeCAD.Domain.Entities;

namespace LammeCAD.Application.Help;

/// <summary>Étape du didacticiel : clé de texte (<c>tutorial.step.&lt;Key&gt;</c>) et condition remplie par le projet.</summary>
public sealed record TutorialStep(string Key, Func<IReadOnlyCollection<Entity>, bool> Done);

/// <summary>
/// Didacticiel guidé : cinq étapes vérifiées sur le contenu du projet (pas de compteur caché) ; l'étape courante est la première non faite.
/// Le projet de l'utilisateur n'est jamais modifié par le didacticiel.
/// </summary>
public static class Tutorial
{
    public static IReadOnlyList<TutorialStep> Steps { get; } = new TutorialStep[]
    {
        new("folio", es => es.OfType<Folio>().Any()),
        new("symbol", es => es.OfType<SymbolInstance>().Count() >= 2),
        new("wire", es => es.OfType<Wire>().Any()),
        new("tag", es => es.OfType<SymbolInstance>().Count(s => s.Tag.Trim().Length > 0) >= 2),
        new("strip", es => es.OfType<Terminal>().Any()),
    };

    /// <summary>Index de la première étape non faite, ou <see cref="Steps"/>.Count si tout est fait.</summary>
    public static int Current(IReadOnlyCollection<Entity> entities)
    {
        ArgumentNullException.ThrowIfNull(entities);
        for (int i = 0; i < Steps.Count; i++) if (!Steps[i].Done(entities)) return i;
        return Steps.Count;
    }
}
