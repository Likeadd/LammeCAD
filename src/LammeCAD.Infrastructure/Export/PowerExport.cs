using System.Globalization;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using LammeCAD.Application.Power;
using LammeCAD.Domain;
using LammeCAD.Domain.Calc;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Power;

namespace LammeCAD.Infrastructure.Export;

/// <summary>
/// Export du bilan de puissance et de la note de calcul (Excel et PDF). Le bandeau d'avertissement
/// (<see cref="CalcConstants.CalcDisclaimer"/>) figure sur la première feuille et en en-tête de chaque page PDF ; les hypothèses « (défaut) »
/// sont reprises telles quelles. Aucun résultat n'est présenté comme conforme à la norme. Écriture atomique ; cellules neutralisées
/// contre l'injection de formules par <see cref="TableExport.WriteExcel"/>.
/// </summary>
public static class PowerExport
{
    private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");

    public const string IndicativeNote = "Valeurs indicatives, à valider par un électricien ou un bureau d'études avant tout usage réel.";
    public const string PowerNote = "« Puissance » = puissance absorbée Pn / η ; libellé à valider par un électricien ou un bureau d'études.";

    /// <summary>
    /// Feuilles : Avertissement, Bilan des tableaux, Circuits, Anomalies, puis Note de calcul si <paramref name="calc"/> est fourni.
    /// <paramref name="entities"/> est l'instantané du document ; <paramref name="calc"/> doit en provenir (un résultat par circuit).
    /// </summary>
    public static IReadOnlyList<ExportSheet> Sheets(IReadOnlyList<Entity> entities, IReadOnlyList<CircuitCalculation>? calc = null)
    {
        ArgumentNullException.ThrowIfNull(entities);
        var report = PowerBalance.Compute(entities);
        var table = CircuitTable.Build(entities, report, calc?.Select(c => c.Summary));
        var tags = entities.OfType<Board>().ToDictionary(b => b.Id, b => b.Tag);
        string Tag(EntityId id) => tags.TryGetValue(id, out var t) ? t : entities.OfType<Circuit>().FirstOrDefault(c => c.Id == id)?.Tag ?? "";
        var provisional = report.Issues.Where(i => i.Kind == PowerIssueKind.ProvisionalCurrent).Select(i => i.Subject).ToHashSet();

        var sheets = new List<ExportSheet>
        {
            new("Avertissement", ["Avertissement"], new List<IReadOnlyList<string>>
            {
                new[] { CalcConstants.CalcDisclaimer }, new[] { IndicativeNote }, new[] { PowerNote },
            }),
            new("Bilan des tableaux", ["Tableau", "Pinst (kW)", "Pu (kW)", "Ks", "P demandée (kW)", "Q (kvar)", "S (kVA)", "cos φ", "Ib (A)", "L1 (A)", "L2 (A)", "L3 (A)",
                    "Non affecté (A)", "Déséquilibre (%)", "Remarque"],
                report.Boards.Select(b => (IReadOnlyList<string>)new[]
                {
                    Tag(b.Board), N(b.InstalledPower), N(b.UsedPower), N(b.Ks, 3), N(b.DemandPower), N(b.ReactivePower), N(b.ApparentPower), N(b.PowerFactor, 3),
                    N(b.DesignCurrent), N(b.Currents.L1), N(b.Currents.L2), N(b.Currents.L3), N(b.UnassignedCurrent), N(b.Imbalance),
                    provisional.Contains(b.Board) ? "Courant provisoire : circuits sans phase comptés sur chaque phase (majorant)" : "",
                }).ToList()),
            new("Circuits", CircuitTable.Columns.ToList(), table.Rows.Select(r => (IReadOnlyList<string>)r.Cells().ToArray()).ToList()),
            new("Anomalies", ["Type", "Sujet", "Détail"], report.Issues.Select(i => (IReadOnlyList<string>)new[] { i.Kind.ToString(), Tag(i.Subject), i.Detail }).ToList()),
        };
        if (calc != null)
        {
            var rows = new List<IReadOnlyList<string>>();
            foreach (var c in calc)
                foreach (var l in c.Lines)
                    rows.Add(new[] { c.BoardTag, c.Tag, l.Name, l.VerdictText, l.Value, string.Join(" | ", l.Reasons), string.Join(" | ", l.Assumptions) });
            sheets.Add(new ExportSheet("Note de calcul", ["Tableau", "Circuit", "Calcul", "Verdict (indicatif)", "Valeur", "Raisons", "Hypothèses"], rows));
        }
        return sheets;
    }

    /// <summary>Classeur Excel (une feuille par entrée). Écriture atomique.</summary>
    public static void WriteExcel(IReadOnlyList<Entity> entities, IReadOnlyList<CircuitCalculation>? calc, string path) =>
        TableExport.WriteExcel(Sheets(entities, calc), path);

    /// <summary>PDF A4 paysage : bandeau d'avertissement en en-tête de chaque page, un tableau par feuille. Écriture atomique.</summary>
    public static void WritePdf(IReadOnlyList<Entity> entities, IReadOnlyList<CircuitCalculation>? calc, string path, string title = "Bilan de puissance et note de calcul")
    {
        var sheets = Sheets(entities, calc);
        QuestPDF.Settings.License = LicenseType.Community;
        var doc = Document.Create(c =>
        {
            c.Page(p =>
            {
                p.Size(PageSizes.A4.Landscape());
                p.Margin(15);
                p.DefaultTextStyle(t => t.FontSize(7));
                p.Header().Column(h =>
                {
                    h.Item().Text(title).FontSize(12).Bold();
                    h.Item().Background(Colors.Yellow.Lighten3).Padding(3).Text(CalcConstants.CalcDisclaimer + " " + IndicativeNote).Bold();
                });
                p.Content().PaddingTop(6).Column(col =>
                {
                    foreach (var s in sheets.Skip(1))
                    {
                        col.Item().PaddingTop(8).Text(s.Name).FontSize(10).Bold();
                        if (s.Rows.Count == 0) { col.Item().Text("(aucune ligne)"); continue; }
                        col.Item().Table(t =>
                        {
                            t.ColumnsDefinition(cd => { foreach (var _ in s.Columns) cd.RelativeColumn(); });
                            t.Header(h => { foreach (var name in s.Columns) h.Cell().Background(Colors.Grey.Lighten2).Padding(2).Text(name).Bold(); });
                            foreach (var r in s.Rows)
                                foreach (var cell in r) t.Cell().BorderBottom(0.25f).Padding(2).Text(cell);
                        });
                    }
                    col.Item().PaddingTop(8).Text(PowerNote);
                });
                p.Footer().AlignCenter().Text(x => { x.Span(CalcConstants.CalcDisclaimer + "  Page "); x.CurrentPageNumber(); x.Span(" / "); x.TotalPages(); });
            });
        });
        TableExport.AtomicWrite(path, tmp => doc.GeneratePdf(tmp));
    }

    private static string N(double v, int decimals = 2) => v.ToString("0." + new string('#', decimals), Fr);
}
