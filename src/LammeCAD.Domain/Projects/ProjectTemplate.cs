using LammeCAD.Domain.Entities;

namespace LammeCAD.Domain.Projects;

/// <summary>Description d'un modèle de projet ; <see cref="Source"/> : référence de la convention du modèle intégré (À VALIDER).</summary>
public sealed record TemplateInfo(string Id, string Name, string Description, bool BuiltIn, string Source);

/// <summary>Modèles de projet (spec P14 L4-a) : modèles intégrés écrits en code, instanciation et nettoyage.</summary>
public static class ProjectTemplates
{
    public const int MaxNameLength = 64;

    // Types conservés quand le contenu des folios est retiré ; par nom de type (les entités de L4-b/L4-e peuvent ne pas exister).
    private static readonly HashSet<string> KeptTypeNames = new(StringComparer.Ordinal) { nameof(ProjectInfo), nameof(Folio), "TitleBlockDefinition", "LayerDefinition" };

    // À VALIDER par un électricien/BE avant usage réel : formats de papier et conventions des modèles intégrés.
    private static IReadOnlyList<(TemplateInfo, IReadOnlyList<Entity>)> Build() => new (TemplateInfo, IReadOnlyList<Entity>)[]
    {
        (new TemplateInfo("iec-a3", "IEC — A3 paysage", "Folio A3 (420 × 297 mm), grille 5 mm, 20 colonnes × 8 rangées, cartouche standard.", true, "ISO 216 (A3)"),
            Make("00000000-0000-4000-8000-0000000a3001", "00000000-0000-4000-8000-0000000a3002", "IEC", 420, 297)),
        (new TemplateInfo("ansi-b", "ANSI — taille B", "Folio ANSI B (431,8 × 279,4 mm), grille 5 mm, 20 colonnes × 8 rangées, cartouche standard.", true, "ASME Y14.1 (taille B)"),
            Make("00000000-0000-4000-8000-0000000b0001", "00000000-0000-4000-8000-0000000b0002", "ANSI", 431.8, 279.4)),
    };

    private static IReadOnlyList<Entity> Make(string projectId, string folioId, string standard, double width, double height)
    {
        var settings = new ValueMap(new Dictionary<string, string>
        {
            ["titleblock.template"] = "standard",
            [ProjectKeys.FolioWidth] = width.ToString(System.Globalization.CultureInfo.InvariantCulture),
            [ProjectKeys.FolioHeight] = height.ToString(System.Globalization.CultureInfo.InvariantCulture),
            [ProjectKeys.FolioGrid] = "5", [ProjectKeys.FolioColumns] = "20", [ProjectKeys.FolioRows] = "8",
        });
        return new Entity[]
        {
            new ProjectInfo { Id = new EntityId(Guid.Parse(projectId)), Name = "Nouveau projet", Standard = standard, Settings = settings },
            new Folio { Id = new EntityId(Guid.Parse(folioId)), Name = "Folio 1", Number = 1, Width = width, Height = height, GridSpacing = 5, Columns = 20, Rows = 8 },
        };
    }

    public static IReadOnlyList<(TemplateInfo Info, IReadOnlyList<Entity> Entities)> BuiltIn { get; } = Build();

    /// <summary>
    /// Contenu d'un nouveau projet : entités du modèle telles quelles, sauf <c>ProjectInfo.Id</c> (nouvel identifiant) et
    /// <see cref="ProjectInfo.Name"/>. Un modèle sans (ou avec plusieurs) <see cref="ProjectInfo"/> est refusé. Le résultat doit encore
    /// passer la validation du document (<c>ProjectDocument.Load</c>).
    /// </summary>
    public static IReadOnlyList<Entity> Instantiate(IReadOnlyList<Entity> template, string projectName, EntityId newProjectId)
    {
        ArgumentNullException.ThrowIfNull(template);
        var name = (projectName ?? "").Trim();
        if (name.Length is < 1 or > ProjectPropertiesRules.MaxName || name.Any(char.IsControl))
            throw new ArgumentException($"nom du projet invalide : 1 à {ProjectPropertiesRules.MaxName} caractères, sans caractère de contrôle", nameof(projectName));
        if (template.Count(e => e is ProjectInfo) != 1) throw new ArgumentException("le modèle doit contenir un seul ProjectInfo", nameof(template));
        return template.Select(e => e is ProjectInfo p ? p with { Id = newProjectId, Name = name } : e).ToList();
    }

    /// <summary>
    /// Contenu d'un modèle : l'historique n'est jamais copié (il n'est pas dans les entités). Sans <paramref name="keepFolioContent"/>, ne
    /// restent que le projet, les folios et les définitions de cartouche/calque (par nom de type). Le document source n'est pas modifié.
    /// </summary>
    public static IReadOnlyList<Entity> Strip(IReadOnlyList<Entity> doc, bool keepFolioContent)
    {
        ArgumentNullException.ThrowIfNull(doc);
        return keepFolioContent ? doc.ToList() : doc.Where(e => KeptTypeNames.Contains(e.GetType().Name)).ToList();
    }
}
