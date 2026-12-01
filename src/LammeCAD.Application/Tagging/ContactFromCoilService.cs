using LammeCAD.Application.Documents;
using LammeCAD.Application.Localization;
using LammeCAD.Domain;
using LammeCAD.Domain.CrossRef;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Symbols;
using LammeCAD.Domain.Tagging;

namespace LammeCAD.Application.Tagging;

/// <summary>Contact proposé pour un équipement à bobine : genre, symbole de la bibliothèque, usage et capacité déclarée.</summary>
public sealed record ContactChoice(ContactKind Kind, string SymbolKey, string SymbolName, int Used, int? Capacity, string Pins)
{
    /// <summary>Contacts encore libres ; nul si la capacité n'est pas déclarée (aucune limite connue).</summary>
    public int? Free => Capacity is { } c ? Math.Max(0, c - Used) : null;

    public string Label => Text.Format(Capacity == null ? "p23.contact.choice.nocap" : "p23.contact.choice", Text.Get("p23.contact.kind." + Kind), SymbolName, Used, Capacity ?? 0, Pins);
}

/// <summary>Contacts disponibles pour une bobine (P23) : lus dans les renvois croisés (capacité déclarée par l'article ou le symbole, contacts déjà posés).</summary>
public sealed class ContactFromCoilService
{
    private readonly ProjectDocument _doc;
    private readonly ISymbolCatalog _catalog;

    public ContactFromCoilService(ProjectDocument doc, ISymbolCatalog catalog) { _doc = doc; _catalog = catalog; }

    private static SymbolRole RoleOf(ContactKind k) => k switch
    {
        ContactKind.NormallyOpen => SymbolRole.ContactNo,
        ContactKind.NormallyClosed => SymbolRole.ContactNc,
        ContactKind.Changeover => SymbolRole.ContactCo,
        _ => SymbolRole.PowerContact,
    };

    /// <summary>Entrée de renvoi de l'équipement d'un symbole (bobine ou contact), nulle si ce n'est pas un équipement à bobine.</summary>
    public CoilEntry? CoilOf(EntityId symbol) =>
        CrossReferenceEngine.Build(_doc.Entities.ToList(), _catalog).ForSymbol(symbol);

    /// <summary>
    /// Libellés de broches du contact <paramref name="contact"/> déjà rattaché à son équipement (P24, convention usuelle de numérotation des contacts auxiliaires — À VALIDER par le BE) : le chiffre de rang
    /// (ordre du contact parmi les contacts auxiliaires de l'équipement, 1 pour le premier) précède le chiffre de fonction de la définition
    /// (13-14, 23-24, 31-32, 41-42 ; inverseur 11-12-14 puis 21-22-24…). Contact de puissance : les pôles se suivent (1-2, 3-4, 5-6…).
    /// Vide si le contact est le premier de son genre (libellés de la définition gardés) ou n'a pas de libellé numérique.
    /// </summary>
    public IReadOnlyDictionary<string, string> NextPinLabels(EntityId contact, SymbolDefinition def)
    {
        ArgumentNullException.ThrowIfNull(def);
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        if (CoilOf(contact) is not { } coil || def.Role is not (SymbolRole.ContactNo or SymbolRole.ContactNc or SymbolRole.ContactCo or SymbolRole.PowerContact)) return result;
        var others = coil.Contacts.Where(c => c.Symbol != contact).ToList();
        bool power = def.Role == SymbolRole.PowerContact;
        // Libellés effectivement portés par les autres contacts (surcharges comprises) : un rang ou un pôle déjà utilisé n'est jamais redonné.
        var usedRanks = new HashSet<int>();
        var usedNumbers = new HashSet<int>();
        foreach (var o in others)
        {
            if (_doc.Get<SymbolInstance>(o.Symbol) is not { } si || _catalog.Find(si.SymbolKey) is not { } od) continue;
            foreach (var cp in od.ConnectionPoints)
            {
                var l = PinLabelOverrides.LabelOf(od, si, cp.Id).Trim();
                if (!int.TryParse(l, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var v)) continue;
                if (o.Kind == ContactKind.Power) usedNumbers.Add(v);
                else if (l.Length >= 2) usedRanks.Add(v / 10);
            }
        }
        int rank = 1;
        while (usedRanks.Contains(rank)) rank++;
        if (!power && rank > 9) return result;   // au-delà de 9 contacts : pas de numéro à deux chiffres de rang (laissé à l'utilisateur)
        var own = def.ConnectionPoints.Select(p => int.TryParse((p.Label.Trim().Length > 0 ? p.Label : p.Id).Trim(), System.Globalization.NumberStyles.None,
            System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : -1).Where(n => n >= 0).ToList();
        int shift = 0;
        while (power && own.Count > 0 && own.Any(n => usedNumbers.Contains(n + shift))) shift += 2;
        foreach (var p in def.ConnectionPoints)
        {
            var label = p.Label.Trim().Length > 0 ? p.Label.Trim() : p.Id;
            string next;
            if (power)
            {
                if (shift == 0 || !int.TryParse(label, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n)) continue;
                next = (n + shift).ToString(System.Globalization.CultureInfo.InvariantCulture);
            }
            else
            {
                if (label.Length == 0 || !char.IsAsciiDigit(label[^1])) continue;
                next = rank.ToString(System.Globalization.CultureInfo.InvariantCulture) + label[^1];
            }
            if (next != label && next.Length <= PinLabelOverrides.MaxLabel) result[p.Id] = next;
        }
        return result;
    }

    /// <summary>
    /// Contacts posables pour l'équipement du symbole : un choix par genre (NO, NC, inverseur, puissance) ayant un symbole de la norme de la bobine
    /// et au moins un contact libre (ou une capacité non déclarée). Liste vide si le symbole n'a pas de bobine ou si tout est utilisé.
    /// </summary>
    public IReadOnlyList<ContactChoice> Available(EntityId symbol)
    {
        if (CoilOf(symbol) is not { } coil || _doc.Get<SymbolInstance>(coil.Coil) is not { } coilSym || _catalog.Find(coilSym.SymbolKey) is not { } coilDef) return Array.Empty<ContactChoice>();
        var result = new List<ContactChoice>();
        foreach (var kind in new[] { ContactKind.NormallyOpen, ContactKind.NormallyClosed, ContactKind.Changeover, ContactKind.Power })
        {
            var role = RoleOf(kind);
            var def = _catalog.All.Where(d => d.Role == role && d.Standard == coilDef.Standard).OrderBy(d => d.Key, StringComparer.Ordinal).FirstOrDefault();
            if (def == null) continue;
            int? cap = coil.Capacity is { } c ? c.Of(kind) : null;
            var choice = new ContactChoice(kind, def.Key, def.Name, coil.Used(kind), cap, string.Join("-", def.ConnectionPoints.Select(p => p.Label).Where(l => l.Length > 0)));
            if (choice.Free != 0) result.Add(choice);
        }
        return result;
    }
}
