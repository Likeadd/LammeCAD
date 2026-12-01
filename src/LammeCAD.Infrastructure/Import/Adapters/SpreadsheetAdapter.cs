using System.Globalization;
using LammeCAD.Application.Exchange;
using LammeCAD.Application.Exchange.Adapters;
using LammeCAD.Domain;
using LammeCAD.Domain.Exchange;
using LammeCAD.Domain.Exchange.Neutral;

namespace LammeCAD.Infrastructure.Import.Adapters;

/// <summary>Listes <c>.xlsx</c> / <c>.csv</c> par <see cref="ImportService"/> et les profils de colonnes existants ; rapport traduit du <see cref="ImportPlan"/> (une issue par ligne).</summary>
public sealed class SpreadsheetAdapter : IProjectAdapter
{
    private readonly ITabularFileReader _reader;

    public SpreadsheetAdapter(ITabularFileReader reader) => _reader = reader ?? throw new ArgumentNullException(nameof(reader));

    public string Id => "spreadsheet";
    public ValueList<string> Extensions => ValueList.Of(".xlsx", ".csv");
    public long MaxBytes => TabularReader.MaxFileBytes;

    public ProbeResult Probe(string fileName) => Path.GetExtension(fileName).ToLowerInvariant() switch
    {
        ".xlsx" => new ProbeResult(ProbeStatus.Supported, "XLSX", null, "exchange.probe.table", default),
        ".csv" => new ProbeResult(ProbeStatus.Supported, "CSV", null, "exchange.probe.table", default),
        _ => ProbeResult.Unknown,
    };

    public Result<AdapterPreview, ConversionReport> Preview(SourceSnapshot source, AdapterOptions options, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(options);
        var format = Probe(source.FileName).Format;
        var o = options.Table ?? new ImportOptions(ExchangeKind.Components);
        if (o.Kind == ExchangeKind.Articles) return Fail("les articles s'importent dans le catalogue (Importer des données), pas dans un projet");
        try
        {
            cancel.ThrowIfCancellationRequested();
            if (o.Seed == Guid.Empty) o = o with { Seed = options.Seed };
            var svc = new ImportService(options.Document, _reader, options.Symbols);
            var p = svc.Preview(source.Path, o, options.TableRead);
            cancel.ThrowIfCancellationRequested();
            if (options.Mapping is { } m)
            {
                if (m.Kind != o.Kind) return Fail($"le profil « {m.Name} » concerne une autre nature de liste");
                p = svc.Replan(p, o with { ColumnOverrides = m.Apply(p.Table, o.ColumnOverrides).Overrides });
            }
            var report = ConversionReport.Of(Id, format, "", Items(p.Plan));
            if (report.HasErrors) return Result<AdapterPreview, ConversionReport>.Fail(report);
            if (!p.Plan.CanApply) return Fail("aucun changement à importer");
            return Result<AdapterPreview, ConversionReport>.Ok(AdapterPreview.ForDocument(report, options.Target, options.Document, () => svc.Apply(p)));
        }
        catch (Exception ex) when (ex is ImportException or IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            return Fail(ex.Message);
        }

        Result<AdapterPreview, ConversionReport> Fail(string m) => Result<AdapterPreview, ConversionReport>.Fail(ConversionReport.Refused(Id, format, "", source.FileName, m));
    }

    /// <summary>Lignes de données, puis constats portant sur le fichier lui-même (ligne 0 : colonnes inconnues, erreurs d'en-tête).</summary>
    private static IEnumerable<ConversionItem> Items(ImportPlan plan)
    {
        var messages = plan.Messages.Where(m => m.Line > 0 && m.Severity != ImportSeverity.Info).ToLookup(m => m.Line, m => m.Text);
        foreach (var r in plan.Rows)
        {
            var outcome = r.Action switch
            {
                RowAction.Create or RowAction.Update or RowAction.Unchanged => messages.Contains(r.Line) ? ItemOutcome.Converted : ItemOutcome.Imported,
                RowAction.Rejected when plan.Options.Policy == ImportPolicy.AllOrNothing => ItemOutcome.Error,
                _ => ItemOutcome.Missing,
            };
            yield return new ConversionItem(outcome, "row", r.Line.ToString(CultureInfo.InvariantCulture), string.Join(" ; ", messages[r.Line].DefaultIfEmpty(r.Action == RowAction.Unchanged ? "déjà présent, inchangé" : r.Key)));
        }
        foreach (var m in plan.Messages.Where(m => m.Line == 0 && m.Severity != ImportSeverity.Info))
            yield return new ConversionItem(m.Severity == ImportSeverity.Error ? ItemOutcome.Error : m.Code == "header.unknown" ? ItemOutcome.Unrecognized : ItemOutcome.Converted, "column", m.Column, m.Text);
    }
}
