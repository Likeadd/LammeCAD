using System.Globalization;
using System.Text;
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
