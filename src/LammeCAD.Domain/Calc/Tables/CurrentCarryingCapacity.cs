namespace LammeCAD.Domain.Calc.Tables;

/// <summary>
/// Courants admissibles (A) par méthode de référence, à température de référence (air 30 °C, sol 20 °C, sol 2,5 K·m/W),
/// un seul circuit, conducteurs chargés 2 ou 3.
/// // À VALIDER par un électricien/BE avant usage réel
/// </summary>
/// <remarks>
/// Valeurs reproduites de mémoire d'IEC 60364-5-52:2009 annexe B ; elles sont cohérentes avec le tableau simplifié
/// (annexe C d'IEC 60364-5-52 selon le relecteur, numéro à confirmer ; B.52.1 est le tableau des méthodes de référence)
/// repris par le Schneider Electric « Electrical Installation Guide » (chapitre G), mais n'ont pas été confrontées ligne à ligne
/// au texte de la norme. NF C 15-100 (partie 5-52, § 523) présente les mêmes données sous une autre forme (lettres de sélection,
/// tableaux 52C à 52O selon l'édition) : la correspondance n'est pas vérifiée. Confiance : cuivre A1-C élevée ; aluminium moyenne ;
/// colonne D faible (valeurs de l'ancienne colonne D, l'édition 2009 l'a remplacée par D1 avec d'autres valeurs).
/// </remarks>
public static class CurrentCarryingCapacity
{
    public const string Source =
        "IEC 60364-5-52:2009 annexe B, tableaux B.52.2 (PVC, 2 chargés), B.52.3 (PRC, 2 chargés), B.52.4 (PVC, 3 chargés), B.52.5 (PRC, 3 chargés) ; colonnes A1, A2, B1, B2, C. " +
        "Colonne D : ancienne colonne D (édition antérieure à 2009, câbles en conduits enterrés), PAS les colonnes D1/D2 de l'édition 2009.";

    public const string Confidence =
        "Cuivre A1 à C : élevée ; aluminium : moyenne ; colonne D (enterré) : faible — à confronter au texte de la norme.";

    /// <summary>Sections des lignes (mm²), dans l'ordre.</summary>
    public static readonly ValueList<double> Sections = ValueList.Of(1.5, 2.5, 4.0, 6.0, 10.0, 16.0, 25.0, 35.0, 50.0, 70.0, 95.0, 120.0, 150.0, 185.0, 240.0, 300.0);

    // Colonnes : A1, A2, B1, B2, C, D. Ligne à 0 = absente de la norme (aluminium 1,5 mm²).
    // À VALIDER par un électricien/BE avant usage réel
    private static readonly double[,] CuPvc2 =
    {
        { 14.5, 14, 17.5, 16.5, 19.5, 22 }, { 19.5, 18.5, 24, 23, 27, 29 }, { 26, 25, 32, 30, 36, 38 }, { 34, 32, 41, 38, 46, 47 },
        { 46, 43, 57, 52, 63, 63 }, { 61, 57, 76, 69, 85, 81 }, { 80, 75, 101, 90, 112, 104 }, { 99, 92, 125, 111, 138, 125 },
        { 119, 110, 151, 133, 168, 148 }, { 151, 139, 192, 168, 213, 183 }, { 182, 167, 232, 201, 258, 216 }, { 210, 192, 269, 232, 299, 246 },
        { 240, 219, 300, 258, 344, 278 }, { 273, 248, 341, 294, 392, 312 }, { 321, 291, 400, 344, 461, 361 }, { 367, 334, 458, 394, 530, 408 },
    };

    // À VALIDER par un électricien/BE avant usage réel
    private static readonly double[,] CuPvc3 =
    {
        { 13.5, 13, 15.5, 15, 17.5, 18 }, { 18, 17.5, 21, 20, 24, 24 }, { 24, 23, 28, 27, 32, 31 }, { 31, 29, 36, 34, 41, 39 },
        { 42, 39, 50, 46, 57, 52 }, { 56, 52, 68, 62, 76, 67 }, { 73, 68, 89, 80, 96, 86 }, { 89, 83, 110, 99, 119, 103 },
        { 108, 99, 134, 118, 144, 122 }, { 136, 125, 171, 149, 184, 151 }, { 164, 150, 207, 179, 223, 179 }, { 188, 172, 239, 206, 259, 203 },
        { 216, 196, 262, 225, 299, 230 }, { 245, 223, 296, 255, 341, 258 }, { 286, 261, 346, 297, 403, 297 }, { 328, 298, 394, 339, 464, 336 },
    };

    // À VALIDER par un électricien/BE avant usage réel
    private static readonly double[,] CuXlpe2 =
    {
        { 19, 18.5, 23, 22, 24, 26 }, { 26, 25, 31, 30, 33, 34 }, { 35, 33, 42, 40, 45, 44 }, { 45, 42, 54, 51, 58, 56 },
        { 61, 57, 75, 69, 80, 73 }, { 81, 76, 100, 91, 107, 95 }, { 106, 99, 133, 119, 138, 121 }, { 131, 121, 164, 146, 171, 146 },
        { 158, 145, 198, 175, 209, 173 }, { 200, 183, 253, 221, 269, 213 }, { 241, 220, 306, 265, 328, 252 }, { 278, 253, 354, 305, 382, 287 },
        { 318, 290, 393, 334, 441, 324 }, { 362, 329, 449, 384, 506, 363 }, { 424, 386, 528, 459, 599, 419 }, { 486, 442, 603, 532, 693, 474 },
    };

    // À VALIDER par un électricien/BE avant usage réel
    private static readonly double[,] CuXlpe3 =
    {
        { 17, 16.5, 20, 19.5, 22, 22 }, { 23, 22, 28, 26, 30, 29 }, { 31, 30, 37, 35, 40, 37 }, { 40, 38, 48, 44, 52, 46 },
        { 54, 51, 66, 60, 71, 61 }, { 73, 68, 88, 80, 96, 79 }, { 95, 89, 117, 105, 119, 101 }, { 117, 109, 144, 128, 147, 122 },
        { 141, 130, 175, 154, 179, 144 }, { 179, 164, 222, 194, 229, 178 }, { 216, 197, 269, 233, 278, 211 }, { 249, 227, 312, 268, 322, 240 },
        { 285, 259, 342, 300, 371, 271 }, { 324, 295, 384, 340, 424, 304 }, { 380, 346, 450, 398, 500, 351 }, { 435, 396, 514, 455, 576, 396 },
    };

    // À VALIDER par un électricien/BE avant usage réel (confiance moyenne)
    private static readonly double[,] AlPvc2 =
    {
        { 0, 0, 0, 0, 0, 0 }, { 15, 14.5, 18.5, 17.5, 21, 22 }, { 20, 19.5, 25, 24, 28, 29 }, { 26, 25, 32, 30, 36, 36 },
        { 36, 33, 44, 41, 49, 48 }, { 48, 44, 60, 54, 66, 62 }, { 63, 58, 79, 71, 83, 80 }, { 77, 71, 97, 86, 103, 96 },
        { 93, 86, 118, 104, 125, 113 }, { 118, 108, 150, 131, 160, 140 }, { 142, 130, 181, 157, 195, 166 }, { 164, 150, 210, 181, 226, 189 },
        { 189, 172, 234, 201, 261, 213 }, { 215, 195, 266, 230, 298, 240 }, { 252, 229, 312, 269, 352, 277 }, { 289, 263, 358, 308, 406, 313 },
    };

    // À VALIDER par un électricien/BE avant usage réel (confiance moyenne)
    private static readonly double[,] AlPvc3 =
    {
        { 0, 0, 0, 0, 0, 0 }, { 14, 13.5, 16.5, 15.5, 18.5, 18.5 }, { 18.5, 17.5, 22, 21, 25, 24 }, { 24, 23, 28, 27, 32, 30 },
        { 32, 31, 39, 36, 44, 40 }, { 43, 41, 53, 48, 59, 52 }, { 57, 53, 70, 62, 73, 66 }, { 70, 65, 86, 77, 90, 80 },
        { 84, 78, 104, 92, 110, 94 }, { 107, 98, 133, 116, 140, 117 }, { 129, 118, 161, 139, 170, 138 }, { 149, 135, 186, 160, 197, 157 },
        { 170, 155, 204, 176, 227, 178 }, { 194, 176, 230, 199, 259, 200 }, { 227, 207, 269, 232, 305, 230 }, { 261, 237, 306, 265, 351, 260 },
    };

    // À VALIDER par un électricien/BE avant usage réel (confiance moyenne)
    private static readonly double[,] AlXlpe2 =
    {
        { 0, 0, 0, 0, 0, 0 }, { 20, 19.5, 25, 23, 26, 26 }, { 27, 26, 33, 31, 35, 34 }, { 35, 33, 43, 40, 45, 42 },
        { 48, 45, 59, 54, 62, 56 }, { 64, 60, 79, 72, 84, 73 }, { 84, 78, 105, 94, 101, 93 }, { 103, 96, 130, 115, 126, 112 },
        { 125, 115, 157, 138, 154, 132 }, { 158, 145, 200, 175, 198, 163 }, { 191, 175, 242, 210, 241, 193 }, { 220, 201, 281, 242, 280, 220 },
        { 253, 230, 307, 261, 324, 249 }, { 288, 262, 351, 300, 371, 279 }, { 338, 307, 412, 358, 439, 322 }, { 387, 352, 471, 415, 508, 364 },
    };

    // À VALIDER par un électricien/BE avant usage réel (confiance moyenne)
    private static readonly double[,] AlXlpe3 =
    {
        { 0, 0, 0, 0, 0, 0 }, { 19, 18, 22, 21, 24, 22 }, { 25, 24, 29, 28, 32, 29 }, { 32, 31, 38, 35, 41, 36 },
        { 44, 41, 52, 48, 57, 47 }, { 58, 55, 71, 64, 76, 61 }, { 76, 71, 93, 84, 90, 78 }, { 94, 87, 116, 103, 112, 94 },
        { 113, 104, 140, 124, 136, 112 }, { 142, 131, 179, 156, 174, 138 }, { 171, 157, 217, 188, 211, 164 }, { 197, 180, 251, 216, 245, 186 },
        { 226, 206, 267, 240, 283, 210 }, { 256, 233, 300, 272, 323, 236 }, { 300, 273, 351, 318, 382, 272 }, { 344, 313, 402, 364, 440, 308 },
    };

    /// <summary>Courant admissible tabulé (A), ou nul si la combinaison n'existe pas dans la table (section non tabulée, aluminium 1,5 mm²).</summary>
    public static double? Get(Conductor conductor, Insulation insulation, InstallationMethod method, LoadedConductors loaded, double section)
    {
        int row = -1;
        for (int i = 0; i < Sections.Count; i++) if (Sections[i] == section) row = i;
        if (row < 0) return null;
        var table = (conductor, insulation, loaded) switch
        {
            (Conductor.Copper, Insulation.Pvc, LoadedConductors.Two) => CuPvc2,
            (Conductor.Copper, Insulation.Pvc, LoadedConductors.Three) => CuPvc3,
            (Conductor.Copper, Insulation.Xlpe, LoadedConductors.Two) => CuXlpe2,
            (Conductor.Copper, Insulation.Xlpe, LoadedConductors.Three) => CuXlpe3,
            (Conductor.Aluminium, Insulation.Pvc, LoadedConductors.Two) => AlPvc2,
            (Conductor.Aluminium, Insulation.Pvc, LoadedConductors.Three) => AlPvc3,
            (Conductor.Aluminium, Insulation.Xlpe, LoadedConductors.Two) => AlXlpe2,
            (Conductor.Aluminium, Insulation.Xlpe, LoadedConductors.Three) => AlXlpe3,
            _ => throw new ArgumentOutOfRangeException(nameof(conductor), "Combinaison âme/isolant/conducteurs chargés inconnue."),
        };
        var v = table[row, (int)method];
        return v > 0 ? v : null;
    }
}
