using System.Globalization;
using System.Text;
using LammeCAD.Domain.Revisions;
using LammeCAD.Domain.Verification;
using LammeCAD.Infrastructure.Reports;

namespace LammeCAD.Infrastructure.Export;

/// <summary>Formats d'export tabulaire des rapports de vérification et de comparaison.</summary>
public static class ExportFormats
{
    public static readonly IReadOnlyList<string> All = new[] { "csv", "xlsx", "pdf", "json" };

    /// <summary>Format déduit de l'extension (<c>.csv</c>, <c>.xlsx</c>, <c>.pdf</c>, <c>.json</c>), nul sinon.</summary>
    public static string? FromExtension(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".csv" => "csv", ".xlsx" => "xlsx", ".pdf" => "pdf", ".json" => "json", _ => null,
    };

    public static void WriteText(string path, string text) =>
        TableExport.AtomicWrite(path, tmp => File.WriteAllText(tmp, text, new UTF8Encoding(false)));
}

/// <summary>
/// Export du rapport de vérification (Excel, CSV, PDF, JSON <c>lammecad-check/1</c>) : table neutre écrite par <see cref="ReportExport"/>
/// (anti-injection de formules, écriture atomique). Les avertissements requis (calculs et implantation indicatifs) figurent dans le
/// classeur, le CSV et l'en-tête de chaque page PDF.
/// </summary>
public static class VerificationExport
{
    public static readonly string[] Headers = { "Gravité", "Module", "Règle", "Objet", "Folio", "Message", "Détail", "Empreinte" };

    public static ExportTable Table(VerificationReport report, VerificationContext? ctx = null)
    {
        ArgumentNullException.ThrowIfNull(report);
        var rows = report.Findings.Select(f => new ExportRow(new[]
        {
            new ExportCell(VerificationReport.Label(f.Severity)), new ExportCell(f.Module), new ExportCell(f.RuleId),
            new ExportCell(f.Subject is { } s ? ctx?.Describe(s) ?? s.ToString() : ""),
            f.FolioId is { } fid && ctx?.FolioNumber(fid) is { } n ? new ExportCell(n.ToString(CultureInfo.InvariantCulture), n) : ExportCell.Blank,
            new ExportCell(f.Message), new ExportCell(f.Detail), new ExportCell(f.Fingerprint),
        }, ExportRowKind.Data, f.Severity == Severity.Error, f.Severity == Severity.Warning)).ToList();
        var banners = new List<string>(report.Disclaimers);
        foreach (var g in report.Skipped.GroupBy(sk => sk.Reason).OrderBy(g => g.Key, StringComparer.Ordinal))
            banners.Add($"Règles non évaluées ({g.Key}) : {string.Join(", ", g.Select(x => x.RuleId))}");
        banners.Add($"{report.Count(Severity.Error)} erreur(s), {report.Count(Severity.Warning)} avertissement(s), {report.Count(Severity.Info)} information(s).");
        return new ExportTable("Rapport de vérification", Headers, rows, "", banners);
    }

    /// <summary>Écrit le rapport au format demandé (csv, xlsx, pdf, json) ; format inconnu : <see cref="ArgumentException"/>.</summary>
    public static void Write(VerificationReport report, VerificationContext? ctx, string path, string format, VerificationJsonOptions? json = null)
    {
        ArgumentNullException.ThrowIfNull(path);
        switch (format)
        {
            case "csv": ReportExport.WriteCsv(Table(report, ctx), path); break;
            case "xlsx": ReportExport.WriteExcel(Table(report, ctx), path); break;
            case "pdf": ReportExport.WritePdf(Table(report, ctx), path); break;
            case "json": ExportFormats.WriteText(path, VerificationJson.Write(report, (json ?? new VerificationJsonOptions()) with { Context = ctx }) + "\n"); break;
            default: throw new ArgumentException($"format d'export inconnu : {format}", nameof(format));
        }
    }
}

/// <summary>Export de la comparaison de deux états (liste des différences) : tableur, CSV, PDF, JSON <c>lammecad-diff/1</c>.</summary>
public static class DiffExport
{
    public static readonly string[] Headers = { "Différence", "Type", "Désignation", "Folio", "Propriétés modifiées", "Généré" };

    public static ExportTable Table(ProjectDiffReport report, EntityDescriber? before = null, EntityDescriber? after = null)
    {
        ArgumentNullException.ThrowIfNull(report);
        var rows = report.Entries.Select(e =>
        {
            var state = e.Kind == DiffKind.Removed ? before : after;
            var designation = state != null && state.Contains(e.Id) ? state.Describe(e.Id) : e.Id.ToString();
            var folio = state?.FolioNumber(e.Id);
            return new ExportRow(new[]
            {
                new ExportCell(Label(e.Kind)), new ExportCell(e.EntityType), new ExportCell(designation),
                folio is { } n ? new ExportCell(n.ToString(CultureInfo.InvariantCulture), n) : ExportCell.Blank,
                new ExportCell(string.Join(", ", e.ChangedProperties)), new ExportCell(e.Generated ? "oui" : "non"),
            }, ExportRowKind.Data, e.Kind == DiffKind.Removed, e.Kind == DiffKind.Modified);
        }).ToList();
        var banner = $"{report.Count(DiffKind.Added)} ajoutée(s), {report.Count(DiffKind.Removed)} supprimée(s), {report.Count(DiffKind.Modified)} modifiée(s).";
        return new ExportTable("Comparaison de révisions", Headers, rows, "", new[] { banner });
    }

    public static string Label(DiffKind k) => k switch { DiffKind.Added => "Ajoutée", DiffKind.Removed => "Supprimée", _ => "Modifiée" };

    public static void Write(ProjectDiffReport report, DiffSide from, DiffSide to, string path, string format, DiffJsonOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(path);
        var o = options ?? new DiffJsonOptions();
        switch (format)
        {
            case "csv": ReportExport.WriteCsv(Table(report, o.BeforeState, o.AfterState), path); break;
            case "xlsx": ReportExport.WriteExcel(Table(report, o.BeforeState, o.AfterState), path); break;
            case "pdf": ReportExport.WritePdf(Table(report, o.BeforeState, o.AfterState), path); break;
            case "json": ExportFormats.WriteText(path, DiffJson.Write(report, from, to, o) + "\n"); break;
            default: throw new ArgumentException($"format d'export inconnu : {format}", nameof(format));
        }
    }
}
