using LammeCAD.Application.Localization;
using LammeCAD.Application.Documents;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Symbols;

namespace LammeCAD.UI.ViewModels;

/// <summary>Ligne du panneau Résultats : une anomalie du moteur de potentiels (type, sujet, folio) et l'entité vers laquelle naviguer.</summary>
public sealed record IssueRow(IssueKind Kind, string KindText, string Subject, string FolioText, string Detail, EntityId Target, EntityId FolioId)
{
    public static string KindLabel(IssueKind k) => k switch
    {
        IssueKind.UnconnectedPin => Text.Get("issuerow.009"),
        IssueKind.FloatingWire => Text.Get("issuerow.008"),
        IssueKind.ShortCircuit => Text.Get("x.shortcircuit"),
        IssueKind.OffPageUnmatched => Text.Get("issuerow.007"),
        IssueKind.WireNumberConflict => Text.Get("issuerow.006"),
        IssueKind.WireNumberDuplicate => Text.Get("issuerow.005"),
        IssueKind.UnknownSymbol => Text.Get("issuerow.004"),
        IssueKind.InvalidGeometry => Text.Get("issuerow.003"),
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
                // libellé de broche propre à l'instance (pin.label.*, P24) avant celui de la définition
                var def = catalog.Find(s.SymbolKey);
                var label = (def == null ? null : PinLabelOverrides.Apply(def, s).Pin(n.Pin))?.Label;
                return Text.Format("issuerow.002", name, (string.IsNullOrEmpty(label) ? n.Pin : label));
            case Wire w:
                return string.IsNullOrWhiteSpace(w.Number) ? Text.Get("electricalvms.002") : Text.Format("electricalvms.001", w.Number);
            default:
                return Text.Get("issuerow.001");
        }
    }
}
