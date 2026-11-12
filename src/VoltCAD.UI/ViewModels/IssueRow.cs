using VoltCAD.Application.Documents;
using VoltCAD.Domain.Entities;
using VoltCAD.Domain.Potentials;
using VoltCAD.Domain.Symbols;

namespace VoltCAD.UI.ViewModels;

/// <summary>Ligne du panneau Résultats : une anomalie du moteur de potentiels (type, sujet, folio) et l'entité vers laquelle naviguer.</summary>
public sealed record IssueRow(IssueKind Kind, string KindText, string Subject, string FolioText, string Detail, EntityId Target, EntityId FolioId)
{
    public static string KindLabel(IssueKind k) => k switch
    {
        IssueKind.UnconnectedPin => "Broche non connectée",
        IssueKind.FloatingWire => "Fil flottant",
        IssueKind.ShortCircuit => "Court-circuit",
        IssueKind.OffPageUnmatched => "Renvoi sans correspondant",
        IssueKind.WireNumberConflict => "Conflit de numéros de fil",
        IssueKind.WireNumberDuplicate => "Numéro de fil en double",
        IssueKind.UnknownSymbol => "Symbole inconnu",
        IssueKind.InvalidGeometry => "Géométrie invalide",
        _ => k.ToString(),
    };

    public static IssueRow From(Issue i, ProjectDocument doc, ISymbolCatalog catalog)
    {
        var folio = doc.Get<Folio>(i.FolioId);
        return new IssueRow(i.Kind, KindLabel(i.Kind), Describe(i.Subject, doc, catalog),
            folio == null ? "—" : $"{folio.Number} - {folio.Name}", i.Detail, i.Subject.Entity, i.FolioId);
    }

    private static string Describe(NodeRef n, ProjectDocument doc, ISymbolCatalog catalog)
    {
        switch (doc.Get(n.Entity))
        {
            case SymbolInstance s:
                var name = s.Tag.Length > 0 ? s.Tag : s.SymbolKey;
                if (n.IsWire) return name;
                var label = catalog.Find(s.SymbolKey)?.Pin(n.Pin)?.Label;
                return $"{name} / broche {(string.IsNullOrEmpty(label) ? n.Pin : label)}";
            case Wire w:
                return string.IsNullOrWhiteSpace(w.Number) ? "Fil" : $"Fil {w.Number}";
            default:
                return "(entité supprimée)";
        }
    }
}
