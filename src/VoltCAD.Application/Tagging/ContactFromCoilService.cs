using VoltCAD.Application.Documents;
using VoltCAD.Application.Localization;
using VoltCAD.Domain;
using VoltCAD.Domain.CrossRef;
using VoltCAD.Domain.Entities;
using VoltCAD.Domain.Symbols;
using VoltCAD.Domain.Tagging;

namespace VoltCAD.Application.Tagging;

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
