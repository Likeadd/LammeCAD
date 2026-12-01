using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Reports;

namespace LammeCAD.Domain.Dossier;

/// <summary>
/// Sections d'un dossier : page de garde, sommaire, schémas, borniers, câbles, implantation, nomenclature. La section d'un folio est, dans
/// l'ordre, sa propriété <see cref="FolioProps.Section"/>, le groupe d'un folio de fin de dossier généré, puis son type. Une section libre
/// (« Puissance », « Commande »…) se range parmi les schémas, dans l'ordre de première apparition.
/// </summary>
public static class FolioSections
{
    public const string Cover = "cover", Summary = "summary", Schematic = "schematic", Terminal = "terminal", Cable = "cable", Layout = "layout", Bom = "bom";

    /// <summary>Sections intégrées dans l'ordre d'un dossier.</summary>
    public static readonly IReadOnlyList<string> BuiltIn = new[] { Cover, Summary, Schematic, Terminal, Cable, Layout, Bom };

    public static bool IsBuiltIn(string key) => BuiltIn.Contains(key);

    /// <summary>Section d'un folio (clé intégrée ou nom libre).</summary>
    public static string Of(Folio f)
    {
        ArgumentNullException.ThrowIfNull(f);
        if (f.Properties.TryGetValue(FolioProps.Section, out var s) && s.Trim().Length > 0) return Canonical(s);
        if (EndFolioMarks.GroupOf(f) is { } g)
            return EndFolioMarks.KindOf(g) switch
            {
                EndFolioKind.Cover => Cover, EndFolioKind.Summary => Summary, EndFolioKind.TerminalPlan => Terminal,
                EndFolioKind.Bom => Bom, _ => Cable,
            };
        return f.Kind switch
        {
            FolioKind.Cover => Cover, FolioKind.Terminal => Terminal, FolioKind.Layout => Layout, FolioKind.Bom => Bom, _ => Schematic,
        };
    }

    /// <summary>Clé intégrée reconnue sans tenir compte de la casse, sinon le nom libre nettoyé.</summary>
    public static string Canonical(string text)
    {
        var t = text.Trim();
        return BuiltIn.FirstOrDefault(k => string.Equals(k, t, StringComparison.OrdinalIgnoreCase)) ?? t;
    }

    /// <summary>Motif d'un refus d'un nom de section, nul si valide (vide = section par défaut du type).</summary>
    public static string? Check(string text) =>
        text.Length > 64 || text.Any(char.IsControl) ? "section invalide : 64 caractères au plus, sans caractère de contrôle" : null;

    /// <summary>
    /// Ordre des sections d'une liste de folios : intégrées dans l'ordre du dossier, les sections libres à la place des schémas
    /// (ordre de première apparition dans <paramref name="folios"/>).
    /// </summary>
    public static IReadOnlyList<string> Order(IEnumerable<Folio> folios)
    {
        var present = folios.Select(Of).Distinct(StringComparer.Ordinal).ToList();
        var custom = present.Where(k => !IsBuiltIn(k)).ToList();
        var result = new List<string>();
        foreach (var k in BuiltIn)
        {
            if (k == Schematic)
            {
                if (present.Contains(Schematic)) result.Add(Schematic);
                result.AddRange(custom);
            }
            else if (present.Contains(k)) result.Add(k);
        }
        return result;
    }

    /// <summary>Folios classés par section (ordre du dossier) puis par ordre actuel ; fonction stable.</summary>
    public static IReadOnlyList<Folio> Sorted(IReadOnlyList<Folio> inOrder)
    {
        var rank = Order(inOrder).Select((k, i) => (k, i)).ToDictionary(x => x.k, x => x.i, StringComparer.Ordinal);
        return inOrder.Select((f, i) => (f, i)).OrderBy(x => rank[Of(x.f)]).ThenBy(x => x.i).Select(x => x.f).ToList();
    }
}
