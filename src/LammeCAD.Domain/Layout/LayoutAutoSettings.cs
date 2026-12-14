using LammeCAD.Domain.Entities;

namespace LammeCAD.Domain.Layout;

/// <summary>
/// Réglages choisis par « Générer l'implantation » d'après le matériel à placer : rail DIN TH35-7,5, écart, section des goulottes selon le nombre
/// d'appareils, goulottes latérales, ordre par fonction. Plusieurs réglages sont essayés, du plus confortable au plus serré, et le premier qui place
/// tout est retenu (sinon celui qui place le plus). Fonction pure et déterministe. Disposition indicative, jamais présentée comme conforme.
/// </summary>
public static class LayoutAutoSettings
{
    /// <summary>Rail DIN symétrique TH35-7,5 (IEC 60715) : 35 mm de haut, 7,5 mm de profondeur.</summary>
    public const double RailHeight = 35, RailDepth = 7.5;

    /// <summary>Écart entre appareils et entre rangées (mm).</summary>
    public const double Gap = 10;

    /// <summary>Origine du tableau <see cref="DuctSections"/>.</summary>
    public const string DuctSource = "sections de goulotte courantes en armoire (usage, non normatif)";

    /// <summary>
    /// Section de goulotte (largeur × profondeur, mm) selon le nombre d'appareils de la plaque, du plus petit au plus grand.
    /// // À VALIDER par un électricien/BE avant usage réel : la section dépend en réalité du nombre et de la section des fils.
    /// </summary>
    public static readonly IReadOnlyList<(int MaxDevices, double Width, double Depth)> DuctSections = new[]
    {
        (8, 40.0, 40.0), (20, 60.0, 60.0), (40, 80.0, 80.0), (int.MaxValue, 100.0, 80.0),
    };

    /// <summary>Indice dans <see cref="DuctSections"/> de la section (largeur × profondeur) ; -1 si elle n'y figure pas.</summary>
    public static int SectionIndex(double width, double depth) =>
        DuctSections.Select((s, i) => (s, i)).FirstOrDefault(x => x.s.Width == width && x.s.Depth == depth, (default, -1)).Item2;

    /// <summary>Section proposée pour <paramref name="devices"/> appareils.</summary>
    public static (double Width, double Depth) DuctFor(int devices)
    {
        var s = DuctSections.First(x => devices <= x.MaxDevices);
        return (s.Width, s.Depth);
    }

    /// <summary>
    /// Meilleure disposition de la plaque <paramref name="sheet"/> : section proposée avec goulottes latérales, puis sections plus petites, puis sans
    /// goulotte latérale. <paramref name="only"/> : objets à placer (reste d'une plaque précédente) ; nul : la liste « À placer ». Rend les réglages
    /// retenus et leur plan (rien n'est écrit). <paramref name="minSection"/> : indice de la plus petite section admise dans <see cref="DuctSections"/>
    /// (goulottes trop remplies par les fils : la génération relance la plaque avec la section suivante).
    /// </summary>
    public static (ArrangeOptions Options, ArrangePlan Plan) Plate(LayoutContext ctx, EntityId enclosure, int sheet = 1, string railLabel = "Rail", string ductLabel = "Goulotte",
        IReadOnlySet<EntityId>? only = null, int minSection = 0)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var probe = new ArrangeOptions { Gap = Gap, RailHeight = RailHeight, RailDepth = RailDepth, Order = ArrangeOrder.Function, Sheet = sheet, RailLabel = railLabel, DuctLabel = ductLabel, Only = only };
        var bare = LayoutArranger.Plan(ctx, enclosure, probe);
        int count = bare.Devices.Count + bare.NotPlaced.Count(n => n.Reason == ArrangeReason.NoRoom);
        minSection = Math.Clamp(minSection, 0, DuctSections.Count - 1);
        int start = Math.Max(minSection, DuctSections.Select((s, i) => (s, i)).First(x => count <= x.s.MaxDevices).i);
        var tries = new List<ArrangeOptions>();
        foreach (var side in new[] { true, false })
            for (int i = start; i >= minSection; i--)
                tries.Add(probe with { DuctHeight = DuctSections[i].Width, DuctDepth = DuctSections[i].Depth, SideDucts = side });
        tries.Add(probe);
        (ArrangeOptions, ArrangePlan)? best = null;
        foreach (var o in tries)
        {
            var plan = LayoutArranger.Plan(ctx, enclosure, o);
            if (!plan.NotPlaced.Any(n => n.Reason == ArrangeReason.NoRoom)) return (o, plan);
            if (best == null || plan.Devices.Count > best.Value.Item2.Devices.Count) best = (o, plan);
        }
        return best!.Value;
    }

    /// <summary>Réglages de la face avant (porte <paramref name="sheet"/>) : boutons, voyants et IHM en grille, à l'écart <see cref="Gap"/>.</summary>
    public static ArrangeOptions Front(int sheet = 1, IReadOnlySet<EntityId>? only = null) => new() { Gap = Gap, FrontPanel = true, Order = ArrangeOrder.Function, Sheet = sheet, Only = only };
}
