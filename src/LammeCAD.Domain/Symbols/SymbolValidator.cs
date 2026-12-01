using System.Text.RegularExpressions;

namespace LammeCAD.Domain.Symbols;

/// <summary>Contrôle de conformité d'un symbole de bibliothèque (clé, géométrie, broches, liens internes).</summary>
public static partial class SymbolValidator
{
    [GeneratedRegex("^[a-z0-9]+(\\.[a-z0-9_]+)+$")]
    private static partial Regex KeyRx();

    public const double Grid = 2.5;
    public const double MaxExtent = 60;

    public static IReadOnlyList<string> Validate(SymbolDefinition s)
    {
        var e = new List<string>();
        void Err(string m) => e.Add($"[{s.Key}] {m}");

        if (!KeyRx().IsMatch(s.Key)) Err("clé invalide (attendu ex. iec.contact.no)");
        if (string.IsNullOrWhiteSpace(s.Name)) Err("nom manquant");
        if (string.IsNullOrWhiteSpace(s.Category)) Err("catégorie manquante");
        if (s.Primitives.Count == 0) Err("aucune primitive");

        foreach (var (p, i) in s.Primitives.Select((p, i) => (p, i)))
        {
            foreach (var pt in p.Points)
                if (!double.IsFinite(pt.X) || !double.IsFinite(pt.Y)) Err($"primitive {i} : coordonnée non finie");
            int n = p.Points.Count;
            switch (p.Kind)
            {
                case PrimitiveKind.Line when n != 2: Err($"primitive {i} : line attend 2 points"); break;
                case PrimitiveKind.Rect when n != 2: Err($"primitive {i} : rect attend 2 points (coins opposés)"); break;
                case PrimitiveKind.Polyline when n < 2: Err($"primitive {i} : polyline attend ≥ 2 points"); break;
                case PrimitiveKind.Circle when n != 1 || p.Radius <= 0: Err($"primitive {i} : circle attend 1 centre et r > 0"); break;
                case PrimitiveKind.Arc when n != 1 || p.Radius <= 0 || p.Sweep == 0: Err($"primitive {i} : arc attend 1 centre, r > 0, sweep ≠ 0"); break;
                case PrimitiveKind.Text when n != 1 || string.IsNullOrEmpty(p.Text) || p.TextHeight <= 0: Err($"primitive {i} : text attend 1 point, un texte et h > 0"); break;
            }
        }

        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var c in s.ConnectionPoints)
        {
            if (string.IsNullOrWhiteSpace(c.Id)) Err("broche sans identifiant");
            else if (!ids.Add(c.Id)) Err($"broche en double : {c.Id}");
            if (!double.IsFinite(c.Position.X) || !double.IsFinite(c.Position.Y)) Err($"broche {c.Id} : position non finie");
            else if (!OnGrid(c.Position.X) || !OnGrid(c.Position.Y)) Err($"broche {c.Id} hors grille de {Grid} mm ({c.Position.X}; {c.Position.Y})");
        }

        foreach (var l in s.InternalLinks)
        {
            if (l.Pins.Count < 2) Err("lien interne : au moins 2 broches");
            foreach (var pin in l.Pins) if (!ids.Contains(pin)) Err($"lien interne : broche inconnue {pin}");
        }

        var b = s.Bounds();
        double max = s.Role is SymbolRole.PlcModule ? 120 : MaxExtent;
        if (b.Width > max || b.Height > max) Err($"symbole trop grand ({b.Width:0.#} x {b.Height:0.#} mm, max {max})");

        bool needsPins = s.Role is not (SymbolRole.Generic or SymbolRole.Earth) || s.ConnectionPoints.Count > 0;
        if (needsPins && s.ConnectionPoints.Count == 0 && s.Role != SymbolRole.Generic) Err("ce rôle exige au moins une broche");
        if (s.Role is SymbolRole.Coil && s.ConnectionPoints.Count != 2) Err("une bobine a exactement 2 broches");
        if (s.Role is SymbolRole.ContactNo or SymbolRole.ContactNc && s.ConnectionPoints.Count != 2) Err("un contact NO/NF a exactement 2 broches");
        if (s.Role is SymbolRole.ContactCo && s.ConnectionPoints.Count != 3) Err("un inverseur a exactement 3 broches");
        return e;
    }

    private static bool OnGrid(double v)
    {
        double q = v / Grid;
        return Math.Abs(q - Math.Round(q)) < 1e-6;
    }

    public static IReadOnlyList<string> ValidateLibrary(IEnumerable<SymbolDefinition> symbols)
    {
        var e = new List<string>();
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var s in symbols)
        {
            if (!keys.Add(s.Key)) e.Add($"[{s.Key}] clé en double dans la bibliothèque");
            e.AddRange(Validate(s));
        }
        return e;
    }
}
