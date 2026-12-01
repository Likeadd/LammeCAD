namespace LammeCAD.UI.ViewModels;

/// <summary>Choix des champs essentiels de la carte de propriétés flottante (spec 19 § 6) parmi les lignes de l'inspecteur existant.</summary>
public static class PropertyCardRows
{
    /// <summary>Nombre maximal de champs de la carte (3 à 5 quand la cible en a autant).</summary>
    public const int Max = 5;

    /// <summary>Sections lues, dans l'ordre : repérage (repère, fonction, localisation), matériel (référence article), général, électrique, raccordements.</summary>
    private static readonly string[] Sections =
    {
        InspectorSectionIds.Tagging, InspectorSectionIds.Material, InspectorSectionIds.General, InspectorSectionIds.Electrical, InspectorSectionIds.Connections,
    };

    /// <summary>Les premières lignes des sections essentielles, au plus <see cref="Max"/> ; position et attributs libres restent dans l'inspecteur complet.</summary>
    public static IReadOnlyList<PropertyRow> Pick(IEnumerable<PropertyRow> rows)
    {
        var all = rows.ToList();
        return Sections.SelectMany(s => all.Where(r => r.SectionId == s)).Take(Max).ToList();
    }
}
