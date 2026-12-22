using System.Globalization;
using LammeCAD.Application.Exchange;
using LammeCAD.Application.Exchange.Adapters;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Exchange;
using LammeCAD.Domain.Exchange.Dxf;
using LammeCAD.Domain.Exchange.Neutral;

namespace LammeCAD.Infrastructure.Import.Adapters;

/// <summary>
/// Dessin DXF ASCII ou DWG par <see cref="DxfImportService"/> (géométrie seulement, I20). Éléments du rapport : formes, textes et calques
/// produits (blocs développés), blocs décomposés, avertissements de conversion, occurrences ignorées. La connectivité électrique est toujours perdue.
/// </summary>
public sealed class DxfDwgAdapter : IProjectAdapter
{
    private readonly IDxfFileSource _source;

    public DxfDwgAdapter(IDxfFileSource source) => _source = source ?? throw new ArgumentNullException(nameof(source));

    public string Id => "dxf";
    public ValueList<string> Extensions => ValueList.Of(".dxf", ".dwg");
    public long MaxBytes => DxfLimits.MaxFileBytes;

    public ProbeResult Probe(string fileName) => Path.GetExtension(fileName).ToLowerInvariant() switch
    {
        ".dxf" => new ProbeResult(ProbeStatus.Supported, "DXF ASCII", null, "exchange.probe.dxf", default),
        ".dwg" => new ProbeResult(ProbeStatus.Supported, "DWG", null, "exchange.probe.dwg", default),
        _ => ProbeResult.Unknown,
    };

    public Result<AdapterPreview, ConversionReport> Preview(SourceSnapshot source, AdapterOptions options, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(options);
        if (Probe(source.FileName).Status != ProbeStatus.Supported) return Fail("format refusé : enregistrer le dessin en DXF ASCII");
        var format = Probe(source.FileName).Format;
        try
        {
            cancel.ThrowIfCancellationRequested();
            var svc = new DxfImportService(options.Document, _source);
            // cible « nouveau projet » : le dessin va dans un nouveau folio, jamais dans un folio du projet courant
            var dxf = options.Dxf ?? new DxfImportOptions(null);
            if (options.Target == ImportTarget.NewProject) dxf = dxf with { TargetFolio = null };
            var p = svc.Preview(source.Path, dxf);
            cancel.ThrowIfCancellationRequested();
            if (p.Plan.IsRefused)
                return Result<AdapterPreview, ConversionReport>.Fail(ConversionReport.Of(Id, format, p.Model.Version,
                    p.Plan.Refusals.Select(r => new ConversionItem(ItemOutcome.Error, "file", source.FileName, r))));
            if (p.Plan.Added.Count == 0) return Fail("aucune entité à importer");
            var report = ConversionReport.Of(Id, format, p.Model.Version, Items(p),
                new[] { new LostRelation("connectivité électrique", source.FileName, "un dessin DXF ne porte aucune connexion : fils, broches et potentiels ne sont pas reconstitués") });
            return Result<AdapterPreview, ConversionReport>.Ok(AdapterPreview.ForDocument(report, options.Target, options.Document, () => svc.Apply(p)));
        }
        catch (Exception ex) when (ex is ImportException or IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            return Fail(ex.Message);
        }

        Result<AdapterPreview, ConversionReport> Fail(string m) => Result<AdapterPreview, ConversionReport>.Fail(ConversionReport.Refused(Id, Probe(source.FileName).Format, "", source.FileName, m));
    }

    private static IEnumerable<ConversionItem> Items(DxfImportPreview p)
    {
        int n = 0;
        foreach (var e in p.Plan.Added)
        {
            var id = (++n).ToString(CultureInfo.InvariantCulture);
            if (e is GraphicShape s) yield return new ConversionItem(ItemOutcome.Imported, "shape", id, s.Kind.ToString());
            else if (e is TextItem) yield return new ConversionItem(ItemOutcome.Imported, "text", id, "");
            else if (e is LayerDefinition l) yield return new ConversionItem(ItemOutcome.Imported, "layer", l.Name, "");
        }
        foreach (var b in p.Model.Blocks.Keys.Order(StringComparer.OrdinalIgnoreCase)) yield return new ConversionItem(ItemOutcome.Converted, "block", b, "bloc décomposé en géométrie");
        foreach (var w in p.Plan.Warnings) yield return new ConversionItem(ItemOutcome.Converted, "notice", p.FileName, w);
        // une ligne par nature ignorée, avec son nombre : un DXF de centaines de milliers d'entités inconnues ne gonfle pas le rapport
        foreach (var (kind, count) in p.Plan.IgnoredCounts)
            yield return new ConversionItem(ItemOutcome.Unrecognized, kind, "× " + count, $"{count} entité(s) non prise(s) en charge");
    }
}
