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
        (new TemplateInfo("cabinet-a3", "Dossier d'armoire type — A3",
            "Exemple de dossier complet : garde, sommaire, synoptique, unifilaire, puissance, commande, automate, équipements extérieurs (+EXT), borniers, implantation, nomenclature. Armoire localisée +A1.",
            true, "Pratique courante des dossiers électriques (IEC 61082-1, IEC 81346-1) ; recréé"),
            Cabinet()),
    };

    /// <summary>Dossier d'armoire type : un folio par type usuel, armoire « +A1 », folio des équipements extérieurs « +EXT » (identifiants fixes).</summary>
    private static IReadOnlyList<Entity> Cabinet()
    {
        var baseEntities = Make("00000000-0000-4000-8000-0000000c0001", "00000000-0000-4000-8000-0000000c0100", "IEC", 420, 297);
        var info = (ProjectInfo)baseEntities[0];
        var sheets = new (string Name, string Title, FolioKind Kind)[]
        {
            ("Page de garde", "Page de garde", FolioKind.Cover),
            ("Sommaire", "Sommaire du dossier", FolioKind.Other),
            ("Synoptique", "Synoptique de l'installation", FolioKind.Synoptic),
            ("Unifilaire", "Schéma unifilaire — arrivée et départs", FolioKind.SingleLine),
            ("Puissance", "Distribution puissance", FolioKind.Multiwire),
            ("Commande", "Circuits de commande", FolioKind.Multiwire),
            ("Automate E", "Automate — entrées TOR", FolioKind.Plc),
            ("Automate S", "Automate — sorties TOR", FolioKind.Plc),
            ("Extérieur", "Équipements extérieurs à l'armoire", FolioKind.Multiwire),
            ("Borniers", "Plan de borniers", FolioKind.Terminal),
            ("Implantation", "Implantation de l'armoire", FolioKind.Layout),
            ("Nomenclature", "Nomenclature du matériel", FolioKind.Bom),
        };
        var list = new List<Entity>();
        var settings = info.Settings.With(Tagging.TagSettings.LocationKey, "A1");
        for (int i = 0; i < sheets.Length; i++)
        {
            var id = new EntityId(Guid.Parse($"00000000-0000-4000-8000-0000000c{0x100 + i:x4}"));
            list.Add(new Folio { Id = id, Name = sheets[i].Name, Title = sheets[i].Title, Kind = sheets[i].Kind, Number = i + 1, Width = 420, Height = 297, GridSpacing = 5, Columns = 20, Rows = 8 });
            if (sheets[i].Name == "Extérieur") settings = settings.With(Tagging.TagSettings.FolioPrefix + id + ".location", "EXT");
        }
        list.Insert(0, info with { Settings = settings });
        return list;
    }

    private static IReadOnlyList<Entity> Make(string projectId, string folioId, string standard, double width, double height)
    {
        var settings = new ValueMap(new Dictionary<string, string>
        {
            ["titleblock.template"] = Drawing.TitleBlocks.Default.Id,
            [Drawing.DrawingThemes.PresetKey] = Drawing.DrawingThemes.Default.Id,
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
